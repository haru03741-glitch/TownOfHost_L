using System;
using System.Collections.Generic;
using System.Net.Http;
using System.Text.Json;
using System.Text.RegularExpressions;
using InnerNet;
using static TownOfHostL.Translator;

namespace TownOfHostL.Modules;

public static class WelcomeMessage
{
    private const string Tag = "WelcomeMessage";

    public const int ModeOff = 0;
    public const int ModeFirstSinceLaunch = 1;
    public const int ModeEveryRoom = 2;
    public static readonly string[] Modes = { "ColoredOff", "WelcomeMode.FirstSinceLaunch", "WelcomeMode.EveryRoom" };

    static readonly HashSet<string> greetedSinceLaunch = new();
    static readonly HashSet<string> greetedThisRoom = new();

    public static void OnGameJoined(bool newRoom)
    {
        if (newRoom) greetedThisRoom.Clear();
        if (AmongUsClient.Instance != null && AmongUsClient.Instance.AmHost) FetchText(force: false);
    }

    static string KeyOf(PlayerControl pc)
    {
        var fc = TitleSystem.NormalizeFriendCode(BugReport.FriendCodeOf(pc));
        return fc.Length > 0 ? fc : "name:" + (pc.GetPlainName() ?? pc.PlayerId.ToString());
    }

    static readonly HttpClient http = new() { Timeout = TimeSpan.FromSeconds(6) };
    static volatile string serverText;
    static volatile string serverTextEn;
    static DateTime fetchedAt = DateTime.MinValue;
    static bool fetching;

    static async void FetchText(bool force)
    {
        if (fetching || !BugReport.SendsToDeveloper) return;
        if (!force && serverText != null && DateTime.UtcNow - fetchedAt < TimeSpan.FromMinutes(5)) return;
        fetching = true;
        try
        {
            using var res = await http.GetAsync(BugReport.RelayUrl + "/welcome").ConfigureAwait(false);
            if (!res.IsSuccessStatusCode) return;
            using var doc = JsonDocument.Parse(await res.Content.ReadAsStringAsync().ConfigureAwait(false));
            serverTextEn = doc.RootElement.TryGetProperty("textEn", out var te) ? (te.GetString() ?? "").Trim() : "";
            serverText = doc.RootElement.TryGetProperty("text", out var t) ? (t.GetString() ?? "").Trim() : "";
            fetchedAt = DateTime.UtcNow;
        }
        catch (Exception e) { Logger.Warn($"ウェルカムメッセージの文を引けない: {e.Message}", Tag); }
        finally { fetching = false; }
    }

    public static void OnPlayerJoined(ClientData client)
    {
        if (client == null || !AmongUsClient.Instance.AmHost) return;
        if (Options.WelcomeMessage.GetValue() == ModeOff) return;
        FetchText(force: false);
        float delay = Math.Max(0.5f, Options.WelcomeMessageDelay.GetFloat());
        _ = new LateTask(() =>
        {
            try
            {
                var pc = client.Character;
                if (pc == null || pc.PlayerId == PlayerControl.LocalPlayer.PlayerId) return;
                var mode = Options.WelcomeMessage.GetValue();
                if (!GameStates.IsLobby || mode == ModeOff) return;
                var key = KeyOf(pc);
                bool newInRoom = greetedThisRoom.Add(key);
                bool newSinceLaunch = greetedSinceLaunch.Add(key);
                if (!(mode == ModeEveryRoom ? newInRoom : newSinceLaunch)) return;
                var text = Build(pc);
                if (string.IsNullOrWhiteSpace(text)) return;
                Utils.SendMessageAutoSplit(text, true, GetString("Welcome.Header"), sendTo: pc.PlayerId);
                Logger.Info($"ウェルカムメッセージを送りました: {pc.GetPlainName()}", Tag);
            }
            catch (Exception e) { Logger.Exception(e, Tag); }
        }, delay, "Welcome Message");
    }

    public static string Build(PlayerControl pc)
    {
        var name = (pc?.GetPlainName() ?? "").RemoveHtmlTags();
        var title = pc == null ? null : TitleSystem.ShownTitleOf(pc);
        var text = string.IsNullOrEmpty(serverText) ? GetString("Welcome.Default") : serverText.Replace("\\n", "\n");
        var en = serverTextEn;
        if (!string.IsNullOrEmpty(serverText) && !string.IsNullOrEmpty(en)) text += "\n\n" + en.Replace("\\n", "\n");
        bool wroteTitle = text.Contains("{title}", StringComparison.OrdinalIgnoreCase);
        text = Replace(text, "name", name);
        text = Replace(text, "title", title ?? "");
        text = Replace(text, "version", Main.PluginVersion);
        text = Replace(text, "host", (PlayerControl.LocalPlayer?.GetPlainName() ?? "").RemoveHtmlTags());
        if (!wroteTitle && title != null) text += "\n" + string.Format(GetString("Welcome.TitleLine"), title);
        var addon = Addons.LobbyText();
        if (addon.Length > 0) text += "\n\n" + addon;
        if (Main.IsPrivateBuild) text = GetString("Welcome.PrivateBuild") + "\n" + text.Trim();
        text = text.Trim() + "\n\n" + GetString("Welcome.FriendCodeNotice");
        return text.Trim();
    }

    static string Replace(string text, string key, string value)
        => Regex.Replace(text, "\\{" + key + "\\}", (value ?? "").Replace("$", "$$"), RegexOptions.IgnoreCase);

    public static void Command(ChatCommandContext c)
    {
        FetchText(force: true);
        var mode = GetString(Modes[Math.Clamp(Options.WelcomeMessage.GetValue(), 0, Modes.Length - 1)]);
        HostNote.Post($"<b>{GetString("Welcome.Header")}</b> ({mode})\n{Build(PlayerControl.LocalPlayer)}\n\n{GetString("Welcome.Help")}");
    }
}
