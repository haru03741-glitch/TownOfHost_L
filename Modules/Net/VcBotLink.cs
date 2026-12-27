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
    static readonly ConcurrentQueue<string> notes = new();

    static volatile bool busy;
    static volatile int fails;
    static volatile bool unknownCode;
    static volatile string lastStatus = "";
    static string lastBody = "";
    static float lastSent = -99f, nextAt;
    static bool warnedUnknown;

    static volatile bool wantChat, wantSystem, wantImage;
    static readonly List<Dictionary<string, object>> chats = new();
    static volatile bool chatBusy;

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
                else if (key == "url" && IsUrl(value) && !value.Contains("//vc.nkzk.win")) url = value.TrimEnd('/');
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

    static void Tick()
    {
        while (notes.TryDequeue(out var note)) HostNote.Post(note);
        if (!Active) return;
        var client = AmongUsClient.Instance;
        if (client == null || !client.AmHost || GameStates.IsFreePlay || client.GameState == AmongUsClient.GameStates.NotJoined) return;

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
        if (fails > 0) nextAt = now + Math.Min(30f, (float)Math.Pow(2, Math.Min(fails, 5)));
    }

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
            ["dead"] = !lobby && (pc.Data.IsDead || !pc.IsAlive()),
            ["text"] = text,
        });
    }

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
        return MeetingHud.Instance != null || ExileController.Instance != null ? "meeting" : "tasks";
    }

    static string NameOf(PlayerControl pc)
    {
        if (Main.AllPlayerNames != null && Main.AllPlayerNames.TryGetValue(pc.PlayerId, out var real) && !string.IsNullOrEmpty(real)) return real;
        return Utils.LobbyChatName(pc.Data.PlayerName ?? "");
    }

    static int ColorIdOf(PlayerControl pc, bool lobby)
    {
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

    public static void OnGameEnd(GameOverReason reason) => endReason = reason;

    public static Action<string> PrepareResult()
    {
        if (!Active || AmongUsClient.Instance == null || !AmongUsClient.Instance.AmHost || GameStates.IsFreePlay) return null;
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
            var body = new Dictionary<string, object>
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
            };
            startedAt = null;
            gameId = "";
            return image =>
            {
                if (image != null && wantImage)
                {
                    try { body["image"] = Convert.ToBase64String(System.IO.File.ReadAllBytes(image)); }
                    catch (Exception ex) { Logger.Warn($"結果の画像を読めません: {ex.Message}", nameof(VcBotLink)); }
                }
                Post("/vc/result", JsonSerializer.Serialize(body, json), ok => { if (!ok) notes.Enqueue(GetString("VcBot.ResultFailed")); }, retry: true);
            };
        }
        catch (Exception ex) { Logger.Exception(ex, nameof(VcBotLink)); return null; }
    }

    static string ModeName()
    {
        var id = ModeCatalog.Current.Id;
        return id == CustomGameMode.VanillaHideAndSeek ? GetString("HideAndSeek") : GetString(id.ToString());
    }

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
                        if (path == "/vc/state") { wantChat = text.Contains("\"chat\":true"); wantSystem = text.Contains("\"system\":true"); wantImage = text.Contains("\"image\":true"); }
                        unknownCode = false;
                        lastStatus = GetString("VcBot.Connected");
                        break;
                    }
                    if ((int)res.StatusCode == 404 && text.Contains("unknown_code"))
                    {
                        unknownCode = true;
                        if (!warnedUnknown) { warnedUnknown = true; notes.Enqueue(GetString("VcBot.UnknownCode")); }
                        break;
                    }
                    if (!quiet) lastStatus = string.Format(GetString("VcBot.Failed"), (int)res.StatusCode);
                }
                catch (Exception ex) { if (!quiet) lastStatus = string.Format(GetString("VcBot.Failed"), ex.Message); }
            }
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
