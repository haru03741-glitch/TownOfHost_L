using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using static TownOfHostL.Translator;

namespace TownOfHostL.Modules;

/// <summary>
/// 部屋に新しく入ってきた人へのウェルカムメッセージ (ホストだけが送る・本人にだけ見える)。
/// ・同じ人 (フレンドコード) には、その部屋で 1 回だけ送る (試合の後にロビーへ戻った時は送らない)
/// ・文は TOHL_DATA/welcome.txt (ホストが /welcome set で書ける)。無ければ定型文の welcome:、それも無ければ決まりの文
/// ・{name} = 入ってきた人の名前・{title} = その人の二つ名・{version} = TOHL の版・{host} = ホストの名前 に置き換える
/// </summary>
public static class WelcomeMessage
{
    private const string Tag = "WelcomeMessage";
    private const string FilePath = "./TOHL_DATA/welcome.txt";

    /// <summary>この部屋でもう送った人</summary>
    static readonly HashSet<string> greeted = new();

    /// <summary>部屋に入った (作った) 時に呼ぶ</summary>
    public static void Reset() => greeted.Clear();

    static string KeyOf(PlayerControl pc)
    {
        var fc = TitleSystem.NormalizeFriendCode(BugReport.FriendCodeOf(pc));
        return fc.Length > 0 ? fc : "name:" + (pc.Data?.PlayerName ?? pc.PlayerId.ToString());
    }

    /// <summary>入ってきた人へ送る (CreatePlayer の少し後に呼ぶ)</summary>
    public static void OnPlayerJoined(PlayerControl pc)
    {
        if (pc == null || !AmongUsClient.Instance.AmHost) return;
        if (pc.PlayerId == PlayerControl.LocalPlayer.PlayerId) return;
        if (!GameStates.IsLobby) return;
        if (!Options.WelcomeMessage.GetBool()) return;
        if (!greeted.Add(KeyOf(pc))) return;
        var text = Build(pc);
        if (string.IsNullOrWhiteSpace(text)) return;
        Utils.SendMessageAutoSplit(text, true, GetString("Welcome.Header"), sendTo: pc.PlayerId);
        Logger.Info($"ウェルカムメッセージを送りました: {pc.Data?.PlayerName}", Tag);
    }

    static string ReadCustom()
    {
        try { return File.Exists(FilePath) ? File.ReadAllText(FilePath).Trim() : ""; }
        catch (Exception e) { Logger.Warn($"welcome.txt を読めない: {e.Message}", Tag); return ""; }
    }

    static string Template()
    {
        var custom = ReadCustom();
        if (custom.Length > 0) return custom.Replace("\\n", "\n");
        var tpl = TemplateManager.GetTemplates("welcome");
        if (tpl.Count > 0) return string.Join("\n", tpl);
        return GetString("Welcome.Default");
    }

    public static string Build(PlayerControl pc)
    {
        var name = (pc?.Data?.PlayerName ?? "").RemoveHtmlTags();
        var title = pc == null ? null : TitleSystem.ShownTitleOf(pc);
        var text = Template();
        bool wroteTitle = text.Contains("{title}", StringComparison.OrdinalIgnoreCase);
        text = Replace(text, "name", name);
        text = Replace(text, "title", title ?? "");
        text = Replace(text, "version", Main.PluginVersion);
        text = Replace(text, "host", (PlayerControl.LocalPlayer?.Data?.PlayerName ?? "").RemoveHtmlTags());
        // 文に {title} が無くても、二つ名を持っていれば一言足す
        if (!wroteTitle && title != null) text += "\n" + string.Format(GetString("Welcome.TitleLine"), title);
        return text.Trim();
    }

    static string Replace(string text, string key, string value)
        => System.Text.RegularExpressions.Regex.Replace(text, "\\{" + key + "\\}", (value ?? "").Replace("$", "$$"), System.Text.RegularExpressions.RegexOptions.IgnoreCase);

    // =====================================================================
    //  /welcome (ホスト)  … 今の文を見る・set 文・reset・test
    // =====================================================================
    public static void Command(ChatCommandContext c)
    {
        var sub = c.Arg(1).ToLowerInvariant();
        switch (sub)
        {
            case "set":
                {
                    var text = string.Join(" ", c.Args.Skip(2)).Trim();
                    if (text.Length == 0) { HostNote.Post(GetString("Welcome.SetUsage")); return; }
                    try
                    {
                        Directory.CreateDirectory("./TOHL_DATA");
                        File.WriteAllText(FilePath, text);
                        HostNote.Post(GetString("Welcome.Saved") + "\n" + Build(PlayerControl.LocalPlayer));
                    }
                    catch (Exception e) { HostNote.Post(GetString("Welcome.SaveFailed") + " " + e.Message); }
                    return;
                }
            case "reset":
                try { if (File.Exists(FilePath)) File.Delete(FilePath); } catch (Exception e) { Logger.Warn(e.Message, Tag); }
                HostNote.Post(GetString("Welcome.ResetDone"));
                return;
            case "on":
            case "off":
                Options.WelcomeMessage.SetValue(sub == "on" ? 1 : 0);
                HostNote.Post(GetString(sub == "on" ? "Welcome.TurnedOn" : "Welcome.TurnedOff"));
                return;
            default:
                // 今の文を自分の名前で見せる
                HostNote.Post($"<b>{GetString("Welcome.Header")}</b> ({GetString(Options.WelcomeMessage.GetBool() ? "ColoredOn" : "ColoredOff")})\n{Build(PlayerControl.LocalPlayer)}\n\n{GetString("Welcome.Help")}");
                return;
        }
    }
}
