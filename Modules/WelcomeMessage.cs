using System;
using System.Collections.Generic;
using System.Net.Http;
using System.Text.Json;
using System.Text.RegularExpressions;
using InnerNet;
using static TownOfHostL.Translator;

namespace TownOfHostL.Modules;

/// <summary>
/// 部屋に入ってきた人へのウェルカムメッセージ (ホストだけが送る・本人にだけ見える)。
/// ・中身は運営が Discord の /welcome (決めた人の DM だけ) で決め、報告の鯖 (GET /welcome) から引く。
///   鯖に文が無い・つながらない時は決まりの文 (Welcome.Default)
/// ・いつ出すかはホストの設定 (WelcomeMessage):
///     起動してから初めての人 … Among Us を起動し直すまで、同じ人 (フレンドコード) には 1 回だけ
///     部屋に入るたび         … 部屋に入った (作った) 時から数えて、同じ人には 1 回 (試合の後にロビーへ戻った時は出さない)
///   と、入ってから何秒後に出すか (WelcomeMessageDelay)
/// ・最後にいつも、フレンドコードを使うことのお知らせ (Welcome.FriendCodeNotice) を付ける
/// ・{name} = 入ってきた人の名前・{title} = その人の二つ名・{version} = TOHL の版・{host} = ホストの名前 に置き換える
/// </summary>
public static class WelcomeMessage
{
    private const string Tag = "WelcomeMessage";

    public const int ModeOff = 0;
    public const int ModeFirstSinceLaunch = 1;
    public const int ModeEveryRoom = 2;
    public static readonly string[] Modes = { "ColoredOff", "WelcomeMode.FirstSinceLaunch", "WelcomeMode.EveryRoom" };

    /// <summary>起動してから送った人 (起動し直すと空になる)</summary>
    static readonly HashSet<string> greetedSinceLaunch = new();
    /// <summary>この部屋で送った人</summary>
    static readonly HashSet<string> greetedThisRoom = new();

    /// <summary>部屋に入った (作った) 時に呼ぶ</summary>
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

    // =====================================================================
    //  鯖の文 (運営が決める)
    // =====================================================================
    static readonly HttpClient http = new() { Timeout = TimeSpan.FromSeconds(6) };
    /// <summary>鯖の文 (null = まだ引けていない・空 = 決まりの文)</summary>
    static volatile string serverText;
    /// <summary>英語の文 (運営が決めた時だけ)。入ってきた人の言語はホストに分からないので、日本語の文の後に続けて送る</summary>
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

    // =====================================================================
    //  送る
    // =====================================================================
    /// <summary>人が入ってきた時 (ホストの CreatePlayer) に呼ぶ。設定の秒数の後に送る</summary>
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
                // 部屋ごとの数えも、起動してからの数えも、両方に覚える (設定を途中で変えても二度出ないように)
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
        // 文に {title} が無くても、二つ名を持っていれば一言足す
        if (!wroteTitle && title != null) text += "\n" + string.Format(GetString("Welcome.TitleLine"), title);
        // フレンドコードを使うことのお知らせ (運営の文でも決まりの文でも、いつも最後に付ける)
        text = text.Trim() + "\n\n" + GetString("Welcome.FriendCodeNotice");
        return text.Trim();
    }

    static string Replace(string text, string key, string value)
        => Regex.Replace(text, "\\{" + key + "\\}", (value ?? "").Replace("$", "$$"), RegexOptions.IgnoreCase);

    /// <summary>/welcome (ホスト): 今の文を自分の名前で見る (鯖から引き直す)</summary>
    public static void Command(ChatCommandContext c)
    {
        FetchText(force: true);
        var mode = GetString(Modes[Math.Clamp(Options.WelcomeMessage.GetValue(), 0, Modes.Length - 1)]);
        HostNote.Post($"<b>{GetString("Welcome.Header")}</b> ({mode})\n{Build(PlayerControl.LocalPlayer)}\n\n{GetString("Welcome.Help")}");
    }
}
