using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using HarmonyLib;
using UnityEngine;
using TownOfHostL.Core.Modes;
using static TownOfHostL.Translator;

namespace TownOfHostL.Modules.Net;

/// <summary>
/// Discord の VC bot (近接 VC と試合結果) へ、ホストの手元から試合の様子を送る。
/// ホストがロビーのチャットで /vc コード を打つと、bot がそのコードで開いたセッションへ
///   ・様子 (POST /vc/state): 場面 (ロビー・タスク・会議)・マップ・全員の名前・色・本当の生死・今いる部屋。変わった時と 3 秒ごと
///   ・結果 (POST /vc/result): 勝った陣営・決め手・全員の役職・勝ち負け・死因・タスク。結果の画面が出た時に 1 回
///   ・チャット (POST /vc/chat): bot の設定で読み上げがオンの時だけ。全員に見える書き込みと、全員宛てのお知らせだけを送る (コマンド・耳打ち・仲間だけのチャットは送らない)
/// を送る。bot はそれを見て Discord の VC の間で人を動かし、ミュートし、結果をフォーラムに出す。
/// コードと送り先は TOHL_DATA/vcbot.txt に置く (次からは打ち直さなくてよい)。送るのはホストだけで、送信は別のスレッドで行う。
/// </summary>
public static class VcBotLink
{
    const string DefaultUrl = "https://amongusvc.nkzk.win";
    const float Interval = 0.25f;
    const float Heartbeat = 3f;
    static string FilePath => Path.Combine(Environment.CurrentDirectory, "TOHL_DATA", "vcbot.txt");
    static readonly HttpClient http = new() { Timeout = TimeSpan.FromSeconds(8) };
    static readonly JsonSerializerOptions json = new() { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    static bool loaded;
    static string code = "";
    static string url = DefaultUrl;
    /// <summary>別のスレッドから戻った知らせ (チャット欄へはゲームのスレッドで出す)</summary>
    static readonly ConcurrentQueue<string> notes = new();

    static volatile bool busy;
    static volatile int fails;
    static volatile bool unknownCode;
    static volatile string lastStatus = "";
    static string lastBody = "";
    static float lastSent = -99f, nextAt;
    static bool warnedUnknown;

    // 読み上げるチャット (bot が「要る」と返した時だけためる)
    static volatile bool wantChat, wantSystem;
    static readonly List<Dictionary<string, object>> chats = new();
    static volatile bool chatBusy;

    // 試合の記録 (結果に使う)
    static DateTime? startedAt;
    static string gameId = "";
    static GameOverReason? endReason;
    static readonly Dictionary<byte, int> colorOf = new();
    static readonly Dictionary<byte, string> fcOf = new();

    public static bool Active { get { Load(); return code.Length > 0; } }

    static void Load()
    {
        if (loaded) return;
        loaded = true;
        try
        {
            if (!File.Exists(FilePath)) return;
            foreach (var raw in File.ReadAllLines(FilePath))
            {
                var line = raw.Trim();
                int eq = line.IndexOf('=');
                if (eq <= 0) continue;
                var key = line[..eq].Trim().ToLowerInvariant();
                var value = line[(eq + 1)..].Trim();
                if (key == "code") code = CleanCode(value);
                else if (key == "url" && IsUrl(value) && !value.Contains("//vc.nkzk.win")) url = value.TrimEnd('/'); // 前の送り先 (vc.nkzk.win) は今の物に直す
            }
        }
        catch (Exception ex) { Logger.Warn($"vcbot.txt を読めません: {ex.Message}", nameof(VcBotLink)); }
    }

    static void Save()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(FilePath));
            File.WriteAllText(FilePath, $"# Discord の VC bot へ送る設定 (/vc で変える)\ncode={code}\nurl={(url == DefaultUrl ? "" : url)}\n");
        }
        catch (Exception ex) { Logger.Warn($"vcbot.txt に書けません: {ex.Message}", nameof(VcBotLink)); }
    }

    static string CleanCode(string s) => new string((s ?? "").ToUpperInvariant().Where(c => c is >= 'A' and <= 'Z' or >= '0' and <= '9').ToArray());
    static bool IsUrl(string s) => Uri.TryCreate(s, UriKind.Absolute, out var u) && (u.Scheme == Uri.UriSchemeHttps || (u.Scheme == Uri.UriSchemeHttp && u.IsLoopback));

    // =====================================================================
    //  /vc コード | off | url URL
    // =====================================================================
    public static void Command(ChatCommandContext c)
    {
        Load();
        static void Reply(string text) => HostNote.Post(text);
        var arg = c.Arg(1).Trim();
        switch (arg.ToLowerInvariant())
        {
            case "":
                Reply(Status());
                return;
            case "off" or "stop" or "clear":
                code = "";
                Save();
                lastBody = "";
                Reply(GetString("VcBot.Off"));
                return;
            case "url":
                var u = c.Arg(2).Trim();
                if (u.Length == 0) url = DefaultUrl;
                else if (IsUrl(u)) url = u.TrimEnd('/');
                else { Reply(GetString("VcBot.BadUrl")); return; }
                Save();
                lastBody = "";
                Reply(string.Format(GetString("VcBot.Url"), url));
                return;
        }
        var next = CleanCode(arg);
        if (next.Length is < 4 or > 12) { Reply(GetString("VcBot.BadCode")); return; }
        code = next;
        Save();
        lastBody = "";
        fails = 0;
        unknownCode = false;
        warnedUnknown = false;
        nextAt = 0;
        lastStatus = "";
        Reply(string.Format(GetString("VcBot.Set"), code)
            + (AmongUsClient.Instance != null && AmongUsClient.Instance.AmHost ? "" : "\n" + GetString("VcBot.HostOnly")));
    }

    static string Status()
    {
        if (code.Length == 0) return GetString("VcBot.NotSet");
        var s = string.Format(GetString("VcBot.Status"), code, url);
        if (unknownCode) s += "\n" + GetString("VcBot.UnknownCode");
        else if (lastStatus.Length > 0) s += "\n" + lastStatus;
        return s;
    }

    // =====================================================================
    //  様子を送る (ホストの画面の毎フレーム)
    // =====================================================================
    static void Tick()
    {
        while (notes.TryDequeue(out var note)) HostNote.Post(note);
        if (!Active) return;
        var client = AmongUsClient.Instance;
        if (client == null || !client.AmHost || GameStates.IsFreePlay || client.GameState == AmongUsClient.GameStates.NotJoined) return;

        // 試合の始まりと終わりを覚える (結果の長さと、同じ試合を 2 度出さないための印)
        if (GameStates.IsInGame && startedAt == null)
        {
            startedAt = DateTime.UtcNow;
            gameId = $"{DateTime.UtcNow:yyyyMMddHHmmss}{LobbyCode()}";
            endReason = null;
        }
        else if (GameStates.IsLobby && startedAt != null && !GameStates.IsEnded) startedAt = null;

        SendChats();
        float now = Time.realtimeSinceStartup;
        if (now < nextAt || busy) return;
        nextAt = now + Interval;

        var body = BuildState();
        if (body == lastBody && now - lastSent < Heartbeat) return;
        lastBody = body;
        lastSent = now;
        busy = true;
        Post("/vc/state", body, ok =>
        {
            busy = false;
            if (ok) { if (fails > 0) notes.Enqueue(GetString("VcBot.Back")); fails = 0; }
        });
        // 失敗が続く間は間を空ける (鯖が止まっている時に毎フレーム送らない)
        if (fails > 0) nextAt = now + Math.Min(30f, (float)Math.Pow(2, Math.Min(fails, 5)));
    }

    // =====================================================================
    //  チャットの読み上げ (bot が VC で読む)
    // =====================================================================
    /// <summary>全員に見える書き込み (コマンドは呼ぶ側で除いてある)</summary>
    public static void OnChat(PlayerControl pc, string text)
    {
        if (!wantChat || pc == null || pc.Data == null || !Active) return;
        bool lobby = Phase() is "lobby" or "menu";
        Add(new()
        {
            ["kind"] = "player",
            ["id"] = (int)pc.PlayerId,
            ["name"] = NameOf(pc),
            ["color"] = ColorIdOf(pc, lobby),
            ["fc"] = pc.Data.FriendCode ?? "",
            // 追放の画面の間は Data.IsDead が書き換わっているので、本当の生死も見る
            ["dead"] = !lobby && (pc.Data.IsDead || !pc.IsAlive()),
            ["text"] = text,
        });
    }

    /// <summary>全員宛てのお知らせ (1 人だけに送る物は役職などの秘密が入るので、呼ぶ側で除いてある)</summary>
    public static void OnSystem(string title, string text)
    {
        if (!wantSystem || !Active) return;
        Add(new() { ["kind"] = "system", ["name"] = Utils.RemoveHtmlTags(title ?? ""), ["text"] = text });
    }

    static void Add(Dictionary<string, object> chat)
    {
        var text = Utils.RemoveHtmlTags((string)chat["text"] ?? "").Trim();
        if (text.Length == 0) return;
        chat["text"] = text.Length > 300 ? text[..300] : text;
        if (chats.Count < 10) chats.Add(chat);
    }

    static void SendChats()
    {
        if (chats.Count == 0 || chatBusy) return;
        var body = JsonSerializer.Serialize(new Dictionary<string, object> { ["code"] = code, ["source"] = "tohl", ["chats"] = chats }, json);
        chats.Clear();
        chatBusy = true;
        Post("/vc/chat", body, _ => chatBusy = false, quiet: true);
    }

    static string LobbyCode()
    {
        try { return InnerNet.GameCode.IntToGameName(AmongUsClient.Instance.GameId) ?? ""; }
        catch { return ""; }
    }

    static string Phase()
    {
        if (GameStates.IsLobby) return "lobby";
        if (GameStates.IsEnded) return "ended";
        if (!GameStates.IsInGame) return "menu";
        // 追放の場面も会議と同じ (まだ全員で話している)
        return MeetingHud.Instance != null || ExileController.Instance != null ? "meeting" : "tasks";
    }

    static string NameOf(PlayerControl pc)
    {
        if (Main.AllPlayerNames != null && Main.AllPlayerNames.TryGetValue(pc.PlayerId, out var real) && !string.IsNullOrEmpty(real)) return real;
        return Utils.LobbyChatName(pc.Data.PlayerName ?? "");
    }

    static int ColorIdOf(PlayerControl pc, bool lobby)
    {
        // 試合中は、化けた見た目 (カモフラージュなど) ではなく本当の色
        if (!lobby && Camouflage.PlayerSkins.TryGetValue(pc.PlayerId, out var outfit) && outfit != null) return outfit.ColorId;
        return pc.Data.DefaultOutfit?.ColorId ?? -1;
    }

    static string RoomOf(PlayerControl pc)
    {
        try
        {
            if (ShipStatus.Instance == null) return "";
            var room = pc.GetPlainShipRoom();
            return room == null ? "" : DestroyableSingleton<TranslationController>.Instance.GetString(room.RoomId);
        }
        catch { return ""; }
    }

    static string BuildState()
    {
        var phase = Phase();
        bool lobby = phase is "lobby" or "menu";
        var players = new List<Dictionary<string, object>>();
        foreach (var pc in Main.AllPlayerControls)
        {
            if (pc == null || pc.Data == null) continue;
            var id = pc.PlayerId;
            int color = ColorIdOf(pc, lobby);
            var fc = pc.Data.FriendCode ?? "";
            colorOf[id] = color;
            fcOf[id] = fc;
            bool dead = !lobby && (PlayerState.GetByPlayerId(id)?.IsDead ?? pc.Data.IsDead);
            var pos = pc.GetTruePosition();
            players.Add(new()
            {
                ["id"] = (int)id,
                ["name"] = NameOf(pc),
                ["color"] = color,
                ["fc"] = fc,
                ["dead"] = dead,
                ["dc"] = pc.Data.Disconnected,
                ["room"] = phase == "tasks" && !dead ? RoomOf(pc) : "",
                // 位置は 1 マス単位 (細かいと歩くたびに送ることになる)
                ["x"] = Mathf.Round(pos.x),
                ["y"] = Mathf.Round(pos.y),
            });
        }
        return JsonSerializer.Serialize(new Dictionary<string, object>
        {
            ["code"] = code,
            ["source"] = "tohl",
            ["phase"] = phase,
            ["map"] = (int)GameMap.Current,
            ["lobby"] = LobbyCode(),
            ["players"] = players,
        }, json);
    }

    // =====================================================================
    //  試合の結果
    // =====================================================================
    /// <summary>試合が終わった時 (EndGamePatch) に、決め手を覚えておく</summary>
    public static void OnGameEnd(GameOverReason reason) => endReason = reason;

    /// <summary>結果の画面が出た時に呼ぶ (ホストのみ)</summary>
    public static void SendResult()
    {
        if (!Active || AmongUsClient.Instance == null || !AmongUsClient.Instance.AmHost || GameStates.IsFreePlay) return;
        try
        {
            var players = new List<Dictionary<string, object>>();
            foreach (var (id, state) in PlayerState.AllPlayerStates)
            {
                if (state == null) continue;
                var name = Main.AllPlayerNames.TryGetValue(id, out var n) ? n : "";
                if (string.IsNullOrEmpty(name)) continue;
                var pc = Utils.GetPlayerById(id);
                int color = colorOf.TryGetValue(id, out var cid) ? cid : pc?.Data?.DefaultOutfit?.ColorId ?? -1;
                var task = state.taskState;
                players.Add(new()
                {
                    ["name"] = name,
                    ["color"] = color,
                    ["fc"] = fcOf.TryGetValue(id, out var fc) ? fc : pc?.Data?.FriendCode ?? "",
                    ["role"] = Utils.RemoveHtmlTags(RoleText.GetRoleNameText(id, true)),
                    ["win"] = Main.winnerList.Contains(id),
                    ["dead"] = state.IsDead,
                    ["death"] = state.IsDead ? Utils.GetDeathReason(state.DeathReason) : "",
                    ["dc"] = state.IsDead && state.DeathReason == CustomDeathReason.Disconnected,
                    ["tasks"] = task != null && task.hasTasks ? $"{task.CompletedTasksCount}/{task.AllTasksCount}" : "",
                });
            }
            var winner = Utils.RemoveHtmlTags(SetEverythingUpPatch.LastWinsText ?? "").Replace("\r", "").Replace("\n", " ").Trim();
            var body = JsonSerializer.Serialize(new Dictionary<string, object>
            {
                ["code"] = code,
                ["source"] = "tohl",
                ["game"] = gameId.Length > 0 ? gameId : $"{DateTime.UtcNow:yyyyMMddHHmmss}{LobbyCode()}",
                ["map"] = (int)GameMap.Current,
                ["winner"] = winner,
                ["reason"] = ReasonText(),
                ["mode"] = ModeName(),
                ["seconds"] = startedAt == null ? 0 : (int)(DateTime.UtcNow - startedAt.Value).TotalSeconds,
                ["players"] = players,
            }, json);
            startedAt = null;
            gameId = "";
            Post("/vc/result", body, ok => { if (!ok) notes.Enqueue(GetString("VcBot.ResultFailed")); }, retry: true);
        }
        catch (Exception ex) { Logger.Exception(ex, nameof(VcBotLink)); }
    }

    static string ModeName()
    {
        var id = ModeCatalog.Current.Id;
        return id == CustomGameMode.VanillaHideAndSeek ? GetString("HideAndSeek") : GetString(id.ToString());
    }

    /// <summary>
    /// 決め手。本編の終わり方は、第三陣営などの勝ちでも近い物 (キルなど) を借りて終わらせているので、
    /// クルーとインポスターの勝ちの時だけ出す (bot の結果の投稿は日本語なので、ここも日本語)
    /// </summary>
    static string ReasonText()
    {
        if (endReason == null) return "";
        if (CustomWinnerHolder.WinnerTeam is not (CustomWinner.Crewmate or CustomWinner.Impostor)) return "";
        return endReason.Value switch
        {
            GameOverReason.CrewmatesByTask => "タスク完了",
            GameOverReason.CrewmatesByVote => "インポスターを全員追放",
            GameOverReason.ImpostorsByVote => "追放で人数が並んだ",
            GameOverReason.ImpostorsByKill => "キルで人数が並んだ",
            GameOverReason.ImpostorsBySabotage => "サボタージュ",
            GameOverReason.ImpostorDisconnect => "インポスターの切断",
            GameOverReason.CrewmateDisconnect => "クルーの切断",
            _ => "",
        };
    }

    // =====================================================================
    //  送信 (別のスレッド)
    // =====================================================================
    static void Post(string path, string body, Action<bool> done, bool retry = false, bool quiet = false)
    {
        var to = url + path;
        Task.Run(async () =>
        {
            bool ok = false;
            for (int attempt = 0; attempt < (retry ? 3 : 1) && !ok; attempt++)
            {
                if (attempt > 0) await Task.Delay(2000 * attempt);
                try
                {
                    using var content = new StringContent(body, Encoding.UTF8, "application/json");
                    using var res = await http.PostAsync(to, content);
                    var text = await res.Content.ReadAsStringAsync();
                    if (res.IsSuccessStatusCode)
                    {
                        ok = true;
                        if (path == "/vc/state") { wantChat = text.Contains("\"chat\":true"); wantSystem = text.Contains("\"system\":true"); }
                        unknownCode = false;
                        lastStatus = GetString("VcBot.Connected");
                        break;
                    }
                    if ((int)res.StatusCode == 404 && text.Contains("unknown_code"))
                    {
                        unknownCode = true;
                        if (!warnedUnknown) { warnedUnknown = true; notes.Enqueue(GetString("VcBot.UnknownCode")); }
                        break; // コードが違うのは何度送っても同じ
                    }
                    if (!quiet) lastStatus = string.Format(GetString("VcBot.Failed"), (int)res.StatusCode);
                }
                catch (Exception ex) { if (!quiet) lastStatus = string.Format(GetString("VcBot.Failed"), ex.Message); }
            }
            // 読み上げが 1 つ届かなくても騒がない (bot が古い時もここ)
            if (!ok && !quiet)
            {
                if (fails == 0 && !unknownCode) notes.Enqueue(lastStatus);
                fails++;
            }
            try { done?.Invoke(ok); } catch { }
        });
    }

    [PatchBundle(PatchBundles.Core)]
    [HarmonyPatch(typeof(HudManager), nameof(HudManager.Update))]
    static class HudPatch
    {
        public static void Postfix()
        {
            try { Tick(); }
            catch (Exception e) { Logger.Exception(e, nameof(VcBotLink)); }
        }
    }
}
