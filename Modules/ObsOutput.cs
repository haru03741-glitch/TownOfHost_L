using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using HarmonyLib;
using InnerNet;
using UnityEngine;

namespace TownOfHostL.Modules;

/// <summary>
/// 配信 (OBS) に出す字を、項目ごとに 1 つずつテキストファイルへ書く。OBS の「テキスト (GDI+)」の「ファイルから読み取り」で
/// 出したいファイルだけを選べば、項目ごとに別々の場所・大きさ・色で出せる。
/// ・/obs で ON と OFF を切り替える (ホストでなくても使える)。ON の間だけ TOHL_DATA/OBS があり、そこへ書く
/// ・字が変わった時だけ書く (0.5 秒ごとに見る)。出せない時 (メニューにいる・ホストでない時のタイマーなど) は空にする
/// </summary>
public static class ObsOutput
{
    private const string Tag = "ObsOutput";
    static string Dir => Path.Combine(Environment.CurrentDirectory, "TOHL_DATA", "OBS");

    /// <summary>ファイルの名前 → 中身を作る関数 (並びは まとめ.txt の行の順)</summary>
    static readonly (string file, string label, Func<string> value)[] Items =
    {
        ("部屋コード.txt", "部屋コード", RoomCode),
        ("人数.txt", "人数", Players),
        ("解散までの残り.txt", "解散まで", LobbyClose),
        ("自動開始までの残り.txt", "自動開始まで", AutoStart),
        ("準備OK.txt", "準備OK", Ready),
        ("状態.txt", "状態", State),
        ("マップ.txt", "マップ", Map),
        ("生存者.txt", "生存", Alive),
        ("試合時間.txt", "試合時間", GameTime),
        ("ホスト.txt", "ホスト", Host),
        ("サーバー.txt", "サーバー", Region),
        ("時刻.txt", "時刻", () => DateTime.Now.ToString("HH:mm")),
    };

    static bool? enabled;
    /// <summary>/obs が ON (ファイルを書く・ブラウザ用のページ http://localhost:52540/room も開く)</summary>
    public static bool Enabled
    {
        get
        {
            enabled ??= Directory.Exists(Dir);
            return enabled.Value;
        }
    }
    static readonly Dictionary<string, string> written = new();
    static float next;
    static float gameStartedAt = -1f;
    static bool warned;

    // =====================================================================
    //  項目
    // =====================================================================
    static bool InRoom => AmongUsClient.Instance && AmongUsClient.Instance.AmConnected && AmongUsClient.Instance.GameState is InnerNetClient.GameStates.Joined or InnerNetClient.GameStates.Started;
    static bool InLobby => InRoom && AmongUsClient.Instance.GameState == InnerNetClient.GameStates.Joined;
    static bool InGame => InRoom && AmongUsClient.Instance.GameState == InnerNetClient.GameStates.Started;
    static string Clock(float seconds) { int s = Mathf.Max(0, Mathf.CeilToInt(seconds)); return $"{s / 60:00}:{s % 60:00}"; }

    static string RoomCode() => InRoom && AmongUsClient.Instance.NetworkMode != NetworkModes.LocalGame ? GameCode.IntToGameName(AmongUsClient.Instance.GameId) : "";

    static string Players()
    {
        if (!InRoom) return "";
        int count = AmongUsClient.Instance.allClients.ToArray().Count(c => c?.Character != null);
        int max = GameOptionsManager.Instance?.CurrentGameOptions?.MaxPlayers ?? 15;
        return $"{count}/{max}";
    }

    static string LobbyClose() => InLobby && AmongUsClient.Instance.AmHost && AmongUsClient.Instance.NetworkMode != NetworkModes.LocalGame
        ? Clock(GameStartManagerPatch.LobbyTimer) : "";

    static string AutoStart()
    {
        if (!InLobby || !AmongUsClient.Instance.AmHost) return "";
        var left = AutoProgress.AutoStartRemaining;
        return left.HasValue ? Clock(left.Value) : "";
    }

    static string Ready()
    {
        if (!InLobby || !ReadyCheck.Active) return "";
        var all = Main.AllPlayerControls.Where(p => p != null && p.Data != null && !p.Data.Disconnected).ToList();
        return $"{all.Count(p => ReadyCheck.IsReady(p.PlayerId))}/{all.Count}";
    }

    static string State()
    {
        // 結果の画面の間は GameState が Ended になる (部屋にはまだいる)
        if (AmongUsClient.Instance && AmongUsClient.Instance.AmConnected && AmongUsClient.Instance.GameState == InnerNetClient.GameStates.Ended) return "結果";
        if (!InRoom) return "メニュー";
        if (InLobby) return "ロビー";
        if (MeetingHud.Instance) return "会議中";
        return "試合中";
    }

    static string Map()
    {
        if (!InRoom) return "";
        return GameMap.Current switch
        {
            MapNames.Skeld => "スケルド",
            MapNames.MiraHQ => "ミラHQ",
            MapNames.Polus => "ポーラス",
            MapNames.Dleks => "デレクス",
            MapNames.Airship => "エアシップ",
            MapNames.Fungle => "ファングル",
            var m => m.ToString(),
        };
    }

    static string Alive()
    {
        if (!InGame) return "";
        var all = Main.AllPlayerControls.Where(p => p != null && p.Data != null).ToList();
        return $"{all.Count(p => !p.Data.IsDead && !p.Data.Disconnected)}/{all.Count}";
    }

    static string GameTime() => InGame && gameStartedAt >= 0f ? Clock(Time.realtimeSinceStartup - gameStartedAt) : "";

    static string Host()
    {
        if (!InRoom) return "";
        // 試合中の Data.PlayerName は役職名などを足した表示になっているので、素の名前 (GetPlainName) を使う
        try
        {
            var host = AmongUsClient.Instance.GetHost();
            var name = host?.Character != null ? host.Character.GetPlainName() : null;
            // 客から見た TOHL のホストの名前は、1 行目がモードなどの行・2 行目が名前 (本編のホストは 1 行)
            var lines = DevTag.Strip(name ?? host?.PlayerName ?? "").Replace("\r", "").Split('\n');
            return (lines.Length >= 2 ? lines[1] : lines[0]).RemoveHtmlTags().Trim();
        }
        catch { return ""; }
    }

    static string Region()
    {
        if (!InRoom) return "";
        if (AmongUsClient.Instance.NetworkMode == NetworkModes.LocalGame) return "ローカル";
        return ServerManager.Instance?.CurrentRegion?.Name ?? "";
    }

    // =====================================================================
    //  書く
    // =====================================================================
    static void Tick()
    {
        // 試合の始まりを覚える (試合時間)
        if (InGame) { if (gameStartedAt < 0f) gameStartedAt = Time.realtimeSinceStartup; }
        else gameStartedAt = -1f;

        if (!Enabled || Time.realtimeSinceStartup < next) return;
        next = Time.realtimeSinceStartup + 0.5f;
        var all = new StringBuilder();
        foreach (var (file, label, value) in Items)
        {
            string text;
            try { text = value() ?? ""; } catch { text = ""; }
            Write(file, text);
            if (text.Length > 0) all.Append(label).Append(": ").Append(text).Append('\n');
        }
        Write("まとめ.txt", all.ToString().TrimEnd());
    }

    /// <summary>ブラウザ用のページ (/room) に渡す中身。項目の名前と字の組を並びのまま (メインスレッドで呼ぶ)</summary>
    public static string InfoJson()
    {
        var items = new System.Text.Json.Nodes.JsonArray();
        foreach (var (file, label, value) in Items)
        {
            string text;
            try { text = value() ?? ""; } catch { text = ""; }
            items.Add(new System.Text.Json.Nodes.JsonObject { ["k"] = label, ["f"] = Path.GetFileNameWithoutExtension(file), ["v"] = text });
        }
        return new System.Text.Json.Nodes.JsonObject { ["items"] = items }.ToJsonString();
    }

    static void Write(string file, string text)
    {
        if (written.TryGetValue(file, out var old) && old == text) return;
        try
        {
            Directory.CreateDirectory(Dir);
            File.WriteAllText(Path.Combine(Dir, file), text, new UTF8Encoding(true));
            written[file] = text;
        }
        catch (Exception e)
        {
            // OBS が読んでいる途中などで書けない時は、次の回に書き直す (記録は 1 回だけ)
            written.Remove(file);
            if (!warned) Logger.Warn($"OBS の字を書けない: {e.Message}", Tag);
            warned = true;
        }
    }

    /// <summary>/obs: ON と OFF を切り替える (打った本人の画面だけ)</summary>
    public static void Command(ChatCommandContext c)
    {
        var arg = c.Arg(1).ToLowerInvariant();
        bool want = arg == "on" ? true : arg == "off" ? false : !Enabled;
        written.Clear();
        if (want)
        {
            Directory.CreateDirectory(Dir);
            enabled = true;
            next = 0f;
            HostNote.Post($"<b>OBS</b>: ON\n{Dir}\n" + string.Join(" / ", Items.Select(i => i.file)) + " / まとめ.txt\n" +
                "OBS の「テキスト (GDI+)」→「ファイルから読み取り」で、出したいファイルを選んでください。\n" +
                $"ブラウザでも出せます: OBS の「ブラウザ」に {Streaming.ObsServer.RoomUrl} (全部) か {Streaming.ObsServer.RoomUrl}?item=部屋コード (1 つだけ)\n" +
                "/obs でもう一度押すと OFF");
        }
        else
        {
            enabled = false;
            try { if (Directory.Exists(Dir)) Directory.Delete(Dir, true); } catch { }
            HostNote.Post("<b>OBS</b>: OFF (ファイルを消しました)");
        }
    }

    [TownOfHostL.Core.Modes.PatchBundle(TownOfHostL.Core.Modes.PatchBundles.Core)]
    [HarmonyPatch(typeof(HudManager), nameof(HudManager.Update))]
    static class HudPatch
    {
        public static void Postfix()
        {
            try { Tick(); }
            catch (Exception e) { Logger.Exception(e, Tag); }
        }
    }

    [TownOfHostL.Core.Modes.PatchBundle(TownOfHostL.Core.Modes.PatchBundles.Core)]
    [HarmonyPatch(typeof(MainMenuManager), nameof(MainMenuManager.LateUpdate))]
    static class MenuPatch
    {
        public static void Postfix()
        {
            try { Tick(); }
            catch (Exception e) { Logger.Exception(e, Tag); }
        }
    }
}
