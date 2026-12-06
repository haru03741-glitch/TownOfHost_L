using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using static TownOfHostL.Translator;

namespace TownOfHostL.Modules;

/// <summary>
/// 荒らしの通報: /rp ID か名前 理由 (/troll・/通報 も同じ)。誰でも打てる (TOHL を入れていない人も)。
/// 運営の報告の鯖 (BugReport と同じ中継) へ「通報」として送り、相手の名前・フレンドコードと、相手の最近のチャットを添える。
/// 返事は打った本人にだけ出し、相手やほかの人には知らせない。1 人 60 秒に 1 回まで。自分は通報できない。
/// </summary>
public static class TrollReport
{
    // 1 人ぶん残す最近のチャットの数・1 行の長さ
    const int KeepLines = 10;
    const int LineLength = 120;
    // 1 人が続けて通報できる間隔 (秒)
    const float Interval = 60f;
    const int ReasonLength = 200;

    static readonly Dictionary<byte, List<string>> recent = new();
    static readonly Dictionary<byte, float> lastAt = new();

    /// <summary>チャットの書き込みを覚える (ホストのみ。コマンドは覚えない)</summary>
    public static void OnChat(PlayerControl pc, string text)
    {
        try
        {
            if (pc == null || string.IsNullOrWhiteSpace(text) || text.TrimStart().StartsWith("/")) return;
            if (AmongUsClient.Instance == null || !AmongUsClient.Instance.AmHost) return;
            if (!recent.TryGetValue(pc.PlayerId, out var list)) recent[pc.PlayerId] = list = new();
            var line = text.Replace("\r", " ").Replace("\n", " ").Trim();
            if (line.Length > LineLength) line = line[..LineLength] + "…";
            list.Add($"{DateTime.Now:HH:mm:ss} {line}");
            if (list.Count > KeepLines) list.RemoveAt(0);
        }
        catch { }
    }

    public static void Host(ChatCommandContext c) => Handle(c, true);
    public static void Remote(ChatCommandContext c) => Handle(c, false);

    static void Handle(ChatCommandContext c, bool host)
    {
        var by = c.Player ?? PlayerControl.LocalPlayer;
        void Reply(string text)
        {
            if (host) HostNote.Post(text);
            else Utils.SendMessageAutoSplit(text, true, sendTo: by.PlayerId);
        }
        if (c.Args.Length < 3)
        {
            Reply(GetString("Troll.HowTo"));
            return;
        }
        // 名前に空白がある人もいるので、長い名前から順に当てて、残りを理由にする
        PlayerControl target = null;
        var cut = 2;
        if (byte.TryParse(c.Arg(1), out var id)) target = Utils.GetPlayerById(id);
        if (target == null)
        {
            for (var i = c.Args.Length - 1; i >= 2 && target == null; i--)
            {
                target = ChatCommands.FindPlayer(string.Join(" ", c.Args[1..i]));
                if (target != null) cut = i;
            }
        }
        if (target == null)
        {
            Reply(string.Format(GetString("Troll.NotFound"), c.Arg(1)));
            return;
        }
        if (target.PlayerId == by.PlayerId)
        {
            Reply(GetString("Troll.Self"));
            return;
        }
        var reason = string.Join(" ", c.Args[cut..]).Trim();
        if (reason.Length == 0)
        {
            Reply(GetString("Troll.HowTo"));
            return;
        }
        if (reason.Length > ReasonLength) reason = reason[..ReasonLength];
        if (!BugReport.SendsToDeveloper)
        {
            Reply(GetString("Troll.NoRelay"));
            return;
        }
        if (BugReport.FriendCodeOf(by).Length == 0)
        {
            Reply(GetString("Report.NoFriendCode"));
            return;
        }
        var now = UnityEngine.Time.realtimeSinceStartup;
        if (lastAt.TryGetValue(by.PlayerId, out var last) && now - last < Interval)
        {
            Reply(GetString("Troll.TooFast"));
            return;
        }
        lastAt[by.PlayerId] = now;

        var targetName = target.GetPlainName() ?? "?";
        var targetFc = BugReport.FriendCodeOf(target);
        var sb = new StringBuilder();
        sb.Append("通報: ").Append(targetName).Append(" (").Append(targetFc.Length > 0 ? targetFc : "フレンドコードなし").Append(")\n");
        sb.Append("理由: ").Append(reason).Append('\n');
        sb.Append("場面: ").Append(GameStates.IsLobby ? "ロビー" : GameStates.IsMeeting ? "会議" : "試合中").Append('\n');
        sb.Append("相手の最近のチャット:");
        if (recent.TryGetValue(target.PlayerId, out var lines) && lines.Count > 0)
            foreach (var l in lines) sb.Append('\n').Append(l);
        else sb.Append(" (なし)");
        BugReport.SendTroll(by, sb.ToString());
        Logger.Info($"荒らしの通報: {by.GetPlainName()} → {targetName}", nameof(TrollReport));
        Reply(string.Format(GetString("Troll.Sent"), targetName));
    }
}
