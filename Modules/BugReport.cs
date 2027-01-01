using TownOfHostL.Roles.Core;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using static TownOfHostL.Translator;

namespace TownOfHostL.Modules;

public static class BugReport
{
    const int MaxLength = 300;
    const int MaxLengthForm = 2000;
    const float Interval = 20f;
    const long MaxUpload = 9_500_000;
    static readonly Dictionary<byte, float> lastAt = new();

    static string Dir => Path.Combine(Environment.CurrentDirectory, "TOHL_DATA");
    static string FilePath => Path.Combine(Dir, "Reports.txt");
    static string AttachDir => Path.Combine(Dir, "Reports");

    public static void Host(ChatCommandContext c) => Handle(c, true);
    public static void Remote(ChatCommandContext c) => Handle(c, false);

    static void Handle(ChatCommandContext c, bool host)
    {
        var to = c.Player != null ? c.Player.PlayerId : byte.MaxValue;
        void Reply(string text)
        {
            if (host) HostNote.Post(text);
            else Utils.SendMessageAutoSplit(text, true, sendTo: to);
        }
        var text = string.Join(" ", c.Args.Skip(1)).Trim();
        if (host && text.ToLowerInvariant() is "open" or "folder")
        {
            OpenFolder();
            return;
        }
        if (host && text.Length == 0)
        {
            OpenForm();
            return;
        }
        if (text.Length == 0)
        {
            Reply(GetString("Report.HowTo"));
            return;
        }
        bool english = !host && TextLang(text) == "en";
        string Say(string key) => english ? GetString(key, SupportedLangs.English) : GetString(key);
        if (FriendCodeOf(c.Player).Length == 0)
        {
            Reply(Say("Report.NoFriendCode"));
            return;
        }
        if (text.Length > MaxLength) text = text[..MaxLength];
        var now = UnityEngine.Time.realtimeSinceStartup;
        if (!host && lastAt.TryGetValue(to, out var last) && now - last < Interval)
        {
            Reply(Say("Report.TooFast"));
            return;
        }
        lastAt[to] = now;

        bool isBug = !c.Arg(0).Equals("/req", StringComparison.OrdinalIgnoreCase) && !c.Arg(0).Equals("req", StringComparison.OrdinalIgnoreCase);
        var pack = Packs.GuessFor(c.Player, text);
        var name = Submit(c.Player, text, Array.Empty<string>(), isBug, pack: pack);
        NoticeRelayFailure(LastRelay, Reply);
        Reply(Say("Report.Thanks") + (SendsToDeveloper ? "\n" + Say("Report.DevNote") + (PackShop.ReportsToMaker(pack) ? "\n" + string.Format(Say("Report.PackDm"), PackShop.NameOf(pack)) : "") : ""));
        if (!host) HostNote.Post(string.Format(GetString("Report.ToHost"), name, text));
    }

    static void NoticeRelayFailure(Task<string> relay, Action<string> reply, int left = 65)
    {
        if (relay == null || left <= 0) return;
        _ = new LateTask(() =>
        {
            if (!relay.IsCompleted) { NoticeRelayFailure(relay, reply, left - 1); return; }
            if (relay.IsCompletedSuccessfully && relay.Result != null) reply(RelayMessage(relay.Result));
        }, 1f, "");
    }

    static string Submit(PlayerControl pc, string text, IReadOnlyList<string> files, bool isBug, string fcOverride = null, string pack = "")
    {
        var name = pc?.GetPlainName() ?? "?";
        var fc = string.IsNullOrEmpty(fcOverride) ? FriendCodeOf(pc) : fcOverride;
        var stamp = DateTime.Now;
        var kindLabel = GetString(isBug ? "Report.KindBug" : "Report.KindRequest");
        var line = $"[{stamp:yyyy-MM-dd HH:mm:ss}] [{kindLabel}] {name} <{fc}> [{Versions}] ({Situation(pc)}) {text.Replace("\r", "").Replace("\n", " / ")}";

        var saved = new List<string>();
        if (files.Count > 0 || isBug)
        {
            try
            {
                var dir = Path.Combine(AttachDir, stamp.ToString("yyyyMMdd_HHmmss_fff"));
                Directory.CreateDirectory(dir);
                foreach (var f in files)
                {
                    if (!File.Exists(f)) continue;
                    var dest = Path.Combine(dir, Path.GetFileName(f));
                    for (int i = 2; File.Exists(dest) || Path.GetFileName(dest).Equals("log.zip", StringComparison.OrdinalIgnoreCase); i++)
                        dest = Path.Combine(dir, $"{Path.GetFileNameWithoutExtension(f)}_{i}{Path.GetExtension(f)}");
                    File.Copy(f, dest, true);
                    saved.Add(dest);
                }
                if (isBug && SaveLogZip(Path.Combine(dir, "log.zip")) is { } log) saved.Insert(0, log);
                if (saved.Count > 0) line += $"  [{GetString("Report.Attached")}: {string.Join(", ", saved.Select(Path.GetFileName))} → Reports/{Path.GetFileName(dir)}]";
            }
            catch (Exception ex) { Logger.Exception(ex, nameof(BugReport)); }
        }

        try
        {
            Directory.CreateDirectory(Dir);
            File.AppendAllText(FilePath, line + Environment.NewLine);
        }
        catch (Exception ex) { Logger.Exception(ex, nameof(BugReport)); }
        Logger.Info(line, "Report");

        if (DiscordWebhook.HasUrl)
        {
            var upload = new List<string>();
            var skipped = new List<string>();
            long total = 0;
            foreach (var f in saved)
            {
                long len = new FileInfo(f).Length;
                if (total + len <= MaxUpload) { upload.Add(f); total += len; }
                else skipped.Add(Path.GetFileName(f));
            }
            var body = $"📝 {GetString("Report.WebhookTitle")}\n{line}";
            if (skipped.Count > 0) body += "\n" + string.Format(GetString("Report.TooBig"), string.Join(", ", skipped));
            DiscordWebhook.PostWithFiles(body, upload);
        }
        bool own = pc == null || pc == PlayerControl.LocalPlayer;
        if (!own && !SendsHostLog) saved.RemoveAll(f => Path.GetFileName(f).Equals("log.zip", StringComparison.OrdinalIgnoreCase));
        LastRelay = SendToDeveloper(pc, name, fc, text, saved, isBug, pack: pack);
        return name;
    }

    static bool SendsHostLog => Main.GuestReportHostLog.Value && Main.HostLogNoticeShown.Value;

    static Task<string> LastRelay;

    static string Situation(PlayerControl pc)
    {
        try
        {
            if (!GameStates.InMatch && AmongUsClient.Instance && AmongUsClient.Instance.AmHost && AmongUsClient.Instance.IsGameStarted && ShipStatus.Instance)
                return "HideAndSeek";
            if (!GameStates.InMatch) return "Lobby";
            var map = (GameOptionsManager.Instance.currentGameMode == AmongUs.GameOptions.GameModes.HideNSeek || TownOfHostL.Core.Modes.VanillaHnsMeeting.Active ? "HideAndSeek " : "") + GameMap.Current;
            if (pc == null) return map;
            return $"{map} {pc.GetCustomRole().Key()}{(pc.IsAlive() ? "" : " dead")}{(MeetingHud.Instance ? " meeting" : "")}";
        }
        catch { return "?"; }
    }

    const int LogTailBytes = 4_000_000;
    const int PreviousTailBytes = 1_000_000;

    static string SaveLogZip(string zipPath)
    {
        try
        {
            string Mask(string s)
            {
                var user = Environment.UserName;
                if (!string.IsNullOrEmpty(user)) s = s.Replace(@"\Users\" + user + @"\", @"\Users\<user>\", StringComparison.OrdinalIgnoreCase).Replace("/Users/" + user + "/", "/Users/<user>/", StringComparison.OrdinalIgnoreCase);
                s = System.Text.RegularExpressions.Regex.Replace(s, @"([\\/]Users[\\/]+)[^\\/\r\n""]+", "$1<user>", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
                s = System.Text.RegularExpressions.Regex.Replace(s, @"\b[A-Za-z]{3,}#\d{4}\b", "<friendcode>");
                s = System.Text.RegularExpressions.Regex.Replace(s, @"\b[0-9a-f]{32}\b", "<puid>");
                return s;
            }
            using var zip = System.IO.Compression.ZipFile.Open(zipPath, System.IO.Compression.ZipArchiveMode.Create);
            void AddText(string entryName, string text)
            {
                var e = zip.CreateEntry(entryName, System.IO.Compression.CompressionLevel.Optimal);
                using var w = new StreamWriter(e.Open(), new UTF8Encoding(false));
                w.Write(Mask(text));
            }
            Net.NetTrace.Dump("不具合の報告", force: true);
            LogFile.Flush();
            var current = LogFile.CurrentPath;
            if (File.Exists(current))
                AddText(LogStore.CurrentPath != null ? "tohl.log" : "LogOutput.log", LogStore.ReadFrom(current, 0, LogTailBytes));
            var previous = LogStore.PreviousPath;
            if (previous != null && File.Exists(previous))
                AddText("previous.log", LogStore.ReadFrom(previous, 0, PreviousTailBytes));
            if (!string.IsNullOrEmpty(GameLog.LastText)) AddText("gamelog.txt", GameLog.LastText);
            // 暗転・アンチチート・キックなどの出来事の控え
            AddText("incidents.txt", Incidents.RecentText());
            AddText("info.txt", $"TOHL {Main.PluginVersion} ({ThisAssembly.Git.Commit})\nAmong Us {UnityEngine.Application.version}\n使用パック: {Packs.Summary()}\n{DateTime.Now:yyyy-MM-dd HH:mm:ss}\n");
            return zipPath;
        }
        catch (Exception ex)
        {
            Logger.Warn($"ログを付けられなかった: {ex.Message}", nameof(BugReport));
            return null;
        }
    }

    internal static string FriendCodeOf(PlayerControl pc)
    {
        if (pc == null) return "";
        string fc = null;
        try { fc = pc.Data?.FriendCode; } catch { }
        if (string.IsNullOrWhiteSpace(fc))
            try { fc = AmongUsClient.Instance.GetClientFromCharacter(pc)?.FriendCode; } catch { }
        return fc?.Trim() ?? "";
    }

    const string DevRelayUrl = "https://srv.nkzk.win";
    static readonly System.Net.Http.HttpClient relayHttp = new() { Timeout = TimeSpan.FromSeconds(60) };
    static readonly HashSet<string> relayExt = new(StringComparer.OrdinalIgnoreCase) { ".zip", ".png", ".jpg", ".jpeg", ".gif", ".bmp", ".webp", ".mp4", ".mov", ".webm", ".mkv", ".avi" };

    static string TextLang(string text)
    {
        bool latin = false;
        int run = 0;
        foreach (var ch in text ?? "")
        {
            if (ch is >= '぀' and <= 'ヿ' or >= '㐀' and <= '鿿' or >= 'ｦ' and <= 'ﾟ') return "ja";
            if (ch is >= 'A' and <= 'Z' or >= 'a' and <= 'z') { if (++run >= 2) latin = true; }
            else run = 0;
        }
        return latin ? "en" : "";
    }

    static string LangCode()
    {
        try
        {
            if (!TranslationController.InstanceExists) return "";
            return TranslationController.Instance.currentLanguage.languageID switch
            {
                SupportedLangs.Japanese => "ja",
                SupportedLangs.English => "en",
                SupportedLangs.SChinese or SupportedLangs.TChinese => "zh",
                SupportedLangs.Russian => "ru",
                SupportedLangs.Brazilian or SupportedLangs.Portuguese => "pt",
                SupportedLangs.Korean => "ko",
                var l => l.ToString(),
            };
        }
        catch { return ""; }
    }

    public static Task<string> SendTroll(PlayerControl pc, string text)
        => SendToDeveloper(pc, pc?.GetPlainName() ?? "?", FriendCodeOf(pc), text, Array.Empty<string>(), false, "troll");

    static Task<string> SendToDeveloper(PlayerControl pc, string name, string fc, string text, IReadOnlyList<string> saved, bool isBug, string type = null, string pack = "")
    {
        if (string.IsNullOrEmpty(DevRelayUrl) || fc.Length == 0) return null;
        bool fromSelf = pc != null && pc == PlayerControl.LocalPlayer;
        bool fromHost = fromSelf && AmHostOrAlone;
        var payload = JsonSerializer.Serialize(new Dictionary<string, string>
        {
            ["kind"] = fromHost ? "host" : "player",
            ["type"] = type ?? (isBug ? "bug" : "request"),
            ["name"] = name,
            ["friendCode"] = fc,
            ["host"] = HostName(),
            ["hostFriendCode"] = HostFriendCode(),
            ["situation"] = Situation(pc),
            ["version"] = Main.PluginVersion,
            ["commit"] = ThisAssembly.Git.Commit,
            ["packs"] = Packs.Summary(),
            ["pack"] = pack ?? "",
            ["gameVersion"] = GameVersion,
            ["platform"] = Platform,
            ["lang"] = TextLang(text) is { Length: > 0 } tl ? tl : LangCode(),
            ["via"] = fromSelf || pc == null ? "self" : "host",
            ["key"] = RelayKey.Of(fromSelf || pc == null ? fc : HostFriendCode()),
            ["text"] = text,
        });
        var upload = new List<string>();
        long total = 0;
        foreach (var f in saved)
        {
            if (upload.Count >= 6 || !relayExt.Contains(Path.GetExtension(f))) continue;
            long len = new FileInfo(f).Length;
            if (total + len <= MaxUpload) { upload.Add(f); total += len; }
        }
        return Task.Run(async () =>
        {
            try
            {
                using var form = new System.Net.Http.MultipartFormDataContent { { new System.Net.Http.StringContent(payload, Encoding.UTF8), "payload" } };
                foreach (var f in upload) form.Add(new System.Net.Http.ByteArrayContent(File.ReadAllBytes(f)), "files", Path.GetFileName(f));
                using var res = await relayHttp.PostAsync(RelayUrl + "/report", form);
                var body = await res.Content.ReadAsStringAsync();
                if (res.IsSuccessStatusCode)
                {
                    Logger.Info("開発者へ報告を送った", nameof(BugReport));
                    if (fromSelf && type == null)
                    {
                        try
                        {
                            using var ok = JsonDocument.Parse(body);
                            var root = ok.RootElement;
                            if (root.TryGetProperty("id", out var rid) && root.TryGetProperty("token", out var rtk))
                                ReportChat.Added(rid.GetString(), rtk.GetString(), text, isBug);
                        }
                        catch { }
                    }
                    return (string)null;
                }
                Logger.Warn($"開発者への報告を送れなかった: {(int)res.StatusCode} {body}", nameof(BugReport));
                try
                {
                    using var doc = JsonDocument.Parse(body);
                    if (doc.RootElement.TryGetProperty("error", out var e)) return e.GetString() ?? "error";
                }
                catch { }
                return "http_" + (int)res.StatusCode;
            }
            catch (Exception ex)
            {
                Logger.Warn($"開発者への報告を送れなかった: {ex.Message}", nameof(BugReport));
                return "network";
            }
        });
    }

    static string GameVersion
    {
        get
        {
            try { return UnityEngine.Application.version; } catch { return "?"; }
        }
    }

    static string Platform
    {
        get
        {
            try { return Constants.GetPurchasingPlatformType().ToString(); } catch { return ""; }
        }
    }

    static string Versions => $"TOHL {Main.PluginVersion} ({ThisAssembly.Git.Commit}) / Among Us {GameVersion}{(Platform.Length > 0 ? $" {Platform}" : "")} / 使用パック: {Packs.Summary()}";

    public static string RelayMessage(string error) => error switch
    {
        "too_many" => string.Format(GetString("Report.TooMany"), PerDay),
        "too_fast" => GetString("Report.TooFast"),
        "no_host_friend_code" => GetString("Report.NoHostFriendCode"),
        "no_friend_code" => GetString("Report.NoFriendCode"),
        "blocked" => GetString("Report.Blocked"),
        _ => string.Format(GetString("Report.DevFailed"), error),
    };

    public const int PerDay = 5;

    static string HostFriendCode()
    {
        if (AmHostOrAlone) return LocalFriendCode();
        string fc = null;
        try { fc = AmongUsClient.Instance?.GetHost()?.FriendCode; } catch { }
        if (string.IsNullOrWhiteSpace(fc))
            try { fc = FriendCodeOf(AmongUsClient.Instance?.GetHost()?.Character); } catch { }
        return fc?.Trim() ?? "";
    }

    static string HostName()
    {
        try { return (AmongUsClient.Instance?.GetHost()?.Character ?? PlayerControl.LocalPlayer)?.GetPlainName() ?? "?"; }
        catch { return "?"; }
    }

    public static bool SendsToDeveloper => !string.IsNullOrEmpty(DevRelayUrl);
#if DEBUG
    public static string RelayUrl => debugRelay ??= ReadDebugRelay();
    static string debugRelay;
    static string ReadDebugRelay()
    {
        try
        {
            var f = System.IO.Path.Combine(Environment.CurrentDirectory, "TOHL_DATA", "devrelay.txt");
            if (System.IO.File.Exists(f))
            {
                var u = System.IO.File.ReadAllText(f).Trim().TrimEnd('/');
                if (u.StartsWith("http")) { Logger.Info($"試験用の中継を使う: {u}", "BugReport"); return u; }
            }
        }
        catch { }
        return DevRelayUrl.TrimEnd('/');
    }
#else
    public static string RelayUrl => DevRelayUrl.TrimEnd('/');
#endif

    public static void OpenFolder()
    {
        try
        {
            Directory.CreateDirectory(Dir);
            if (!File.Exists(FilePath)) File.WriteAllText(FilePath, "");
            Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{FilePath}\"") { UseShellExecute = true });
        }
        catch (Exception ex) { Logger.Exception(ex, nameof(BugReport)); }
    }

    public static void OpenForm() => ReportWindow.Open();
    public static bool FormOpen => ReportWindow.IsOpen;

    public static string LocalFriendCode()
    {
        var fc = FriendCodeOf(PlayerControl.LocalPlayer);
        if (fc.Length == 0)
            try { fc = EOSManager.Instance?.FriendCode?.Trim() ?? ""; } catch { }
        return fc;
    }

    static bool AmHostOrAlone => AmongUsClient.Instance == null || !AmongUsClient.Instance.AmConnected || AmongUsClient.Instance.AmHost;
    static float lastWindowAt = -999f;

    public static bool SendFromWindow(string text, IReadOnlyList<string> files, bool isBug, string pack, out string message, out Task<string> relay)
    {
        relay = null;
        if (text.Length > MaxLengthForm) text = text[..MaxLengthForm];
        var fc = LocalFriendCode();
        if (fc.Length == 0) { message = GetString("Report.NoFriendCode"); return false; }
        if (!AmHostOrAlone && SendsToDeveloper && HostFriendCode().Length == 0) { message = GetString("Report.NoHostFriendCode"); return false; }
        var now = UnityEngine.Time.realtimeSinceStartup;
        if (!AmHostOrAlone && now - lastWindowAt < Interval) { message = GetString("Report.TooFast"); return false; }
        lastWindowAt = now;
        try
        {
            LastRelay = null;
            Submit(PlayerControl.LocalPlayer, text, files, isBug, fc, pack);
            relay = LastRelay;
            if (AmHostOrAlone)
                message = SendsToDeveloper ? GetString("Report.SentDev") : DiscordWebhook.HasUrl ? GetString("Report.SentWebhook") : GetString("Report.Saved");
            else if (SendsToDeveloper)
                message = GetString("Report.SentDev");
            else
            {
                var line = text.Replace("\r", "").Replace("\n", " ");
                if (line.Length > MaxLength) line = line[..MaxLength];
                PlayerControl.LocalPlayer.RpcSendChat($"{(isBug ? "/bug" : "/req")} {line}");
                message = GetString("Report.Thanks");
            }
            return true;
        }
        catch (Exception ex)
        {
            Logger.Exception(ex, nameof(BugReport));
            message = GetString("Report.WinFailed");
            return false;
        }
    }
}
