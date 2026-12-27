// Based on the team chats (ImpostorChat / LoversChat) of https://github.com/Gurge44/EndlessHostRoles Patches/ChatCommandPatch.cs and
// https://github.com/haru03741-glitch/More-Roles-Plus src/Commands/TeamChat.cs (GPL-3.0)
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

using TownOfHostL.Roles.AddOns.Common;
using TownOfHostL.Roles.Core;
using static TownOfHostL.Translator;

namespace TownOfHostL.Modules;

public static class TeamChat
{
    public static OptionItem Enabled;
    public static OptionItem AllowInTask;
    // 秘匿の統一 (TownOfHost-hamo の /sc のように): どのコマンドで送っても自分のいる陣営へ届け、見出しも同じ形にする
    public static OptionItem Unify;
    private static readonly Dictionary<Team, OptionItem> TeamEnabled = new();

    public enum Team { Impostor, Lovers, Jackal, Pavlov, Stand, Raccoon, Freeter }

    private static readonly (Team team, string option, string title, string color)[] Teams =
    {
        (Team.Impostor, "ImpostorHideChat", "TeamChat.ImpostorTitle", "#ff1919"),
        (Team.Lovers, "LoversHideChat", "TeamChat.LoversTitle", null),
        (Team.Jackal, "JackalHideChat", "TeamChat.JackalTitle", "#00b4eb"),
        (Team.Pavlov, "PavlovHideChat", "TeamChat.PavlovTitle", "#e6ab6c"),
        (Team.Stand, "StandHideChat", "TeamChat.StandTitle", "#b98bd8"),
        (Team.Raccoon, "RaccoonHideChat", "TeamChat.RaccoonTitle", "#a0785a"),
        // フリーターと就職先 (TownOfHost-hamo の /fc)。色はフリーターの役職の色
        (Team.Freeter, "FreeterHideChat", "TeamChat.FreeterTitle", null),
    };

    public static void SetupCustomOption()
    {
        TeamEnabled.Clear();
        Enabled = StringOptionItem.Create("TeamChat", new string[] { "ColoredOff", "ColoredOn" }, 0, TabGroup.ModMainSettings, false)
            .SetColor(Palette.ImpostorRed)
            .SetGameMode(CustomGameMode.Standard);
        foreach (var (team, option, _, _) in Teams)
        {
            TeamEnabled[team] = StringOptionItem.Create(option, new string[] { "ColoredOff", "ColoredOn" }, 1, TabGroup.ModMainSettings, false)
                .SetParent(Enabled)
                .SetGameMode(CustomGameMode.Standard);
        }
        AllowInTask = StringOptionItem.Create("GameDisplayHideChat", new string[] { "ColoredOff", "ColoredOn" }, 0, TabGroup.ModMainSettings, false)
            .SetParent(Enabled)
            .SetGameMode(CustomGameMode.Standard);
        Unify = StringOptionItem.Create("TeamChatUnify", new string[] { "ColoredOff", "ColoredOn" }, 0, TabGroup.ModMainSettings, false)
            .SetParent(Enabled)
            .SetGameMode(CustomGameMode.Standard);
    }

    private static bool TeamOn(Team team) => TeamEnabled.TryGetValue(team, out var on) && on.GetBool();

    private static string NameOf(PlayerControl pc)
        => ChatPushOut.Escape(pc.GetPlainName() ?? "?");

    private static bool IsImpostorMember(PlayerControl pc)
        => pc != null && pc.GetCustomRole().IsImpostor() && pc.GetCountTypes() == CountTypes.Impostor
           && !TownOfHostL.Roles.Impostor.ParentWolf.BlocksTeamChat(pc);


    private static bool IsCountMember(PlayerControl pc, CountTypes type)
        => pc != null && pc.GetCountTypes() == type;

    private static List<PlayerControl> Members(PlayerControl from, Team team)
    {
        var list = new List<PlayerControl>();
        switch (team)
        {
            case Team.Impostor:
                if (!IsImpostorMember(from)) return list;
                list.AddRange(Main.AllAlivePlayerControls.Where(IsImpostorMember));
                break;
            case Team.Freeter:
                {
                    // フリーター本人: 自分と就職先 (生きている人)。就職先: 自分と、自分に就職している生きているフリーター
                    if (from.GetRoleClass() is TownOfHostL.Roles.Neutral.Freeter mine)
                    {
                        var job = Utils.GetPlayerById(mine.GetBetTargetId);
                        if (mine.GetBetTargetId == byte.MaxValue || job == null || !job.IsAlive()) return list;
                        list.Add(from);
                        list.Add(job);
                        break;
                    }
                    var freeters = Main.AllAlivePlayerControls
                        .Where(p => p.PlayerId != from.PlayerId && p.GetRoleClass() is TownOfHostL.Roles.Neutral.Freeter f && f.GetBetTargetId == from.PlayerId).ToList();
                    if (freeters.Count == 0) return list;
                    list.Add(from);
                    list.AddRange(freeters);
                    break;
                }
            case Team.Lovers:
                if (LoverPair.MatesOf(from) is { } mates)
                {
                    list.AddRange(mates);
                    break;
                }
                if (!Lovers.playersList.Any(p => p != null && p.PlayerId == from.PlayerId)) return list;
                list.AddRange(Lovers.playersList.Where(p => p != null && p.IsAlive()));
                break;
            default:
                var type = team switch
                {
                    Team.Jackal => CountTypes.Jackal,
                    Team.Pavlov => CountTypes.Pavlov,
                    Team.Raccoon => CountTypes.Raccoon,
                    _ => CountTypes.StandMaster,
                };
                if (!IsCountMember(from, type)) return list;
                list.AddRange(Main.AllAlivePlayerControls.Where(p => IsCountMember(p, type)));
                break;
        }
        return list;
    }

    /// <summary>
    /// /h のコマンド一覧で隠すか。統一している時はラバーズ以外の陣営チャットを /c にまとめて見せ、
    /// 統一していない時は /c を出さない (/lc はいつも出す)
    /// </summary>
    public static bool HidesInHelp(string name)
    {
        bool unify = Unify != null && Unify.GetBool() && Enabled != null && Enabled.GetBool();
        return name.ToLowerInvariant() switch
        {
            "/tc" or "/jc" or "/pc" or "/sc" or "/fc" => unify,
            "/c" => !unify,
            _ => false,
        };
    }

    private static void Tell(PlayerControl to, string title, string text) => Utils.SendMessageAutoSplit(text, true, title, to.PlayerId);

    public static void ImpostorCommand(ChatCommandContext c) => Command(c, Team.Impostor);
    public static void LoversCommand(ChatCommandContext c) => Command(c, Team.Lovers);
    public static void JackalCommand(ChatCommandContext c) => Command(c, Team.Jackal);
    public static void PavlovCommand(ChatCommandContext c) => Command(c, Team.Pavlov);
    public static void FreeterCommand(ChatCommandContext c) => Command(c, Team.Freeter);
    // /sc はスタンド陣営とアライグマ陣営で使う (hamo と同じ)。打った人のいる陣営へ送る
    public static void StandCommand(ChatCommandContext c)
        => Command(c, c.Player != null && IsCountMember(c.Player, CountTypes.Raccoon) ? Team.Raccoon : Team.Stand);

    /// <summary>
    /// /c: 秘匿を統一している時だけ使える、短い陣営チャット。届くのは自分のいる陣営だけ (全部の陣営をまとめて 1 つにはしない)。
    /// 統一していない部屋では、陣営ごとのコマンド (/tc・/lc など) を使ってもらう
    /// </summary>
    public static void CommonCommand(ChatCommandContext c)
    {
        var from = c.Player;
        if (from == null) return;
        if (Unify == null || !Unify.GetBool() || Enabled == null || !Enabled.GetBool())
        {
            Tell(from, MessageStyle.DefaultTitle, GetString("TeamChat.CommonOff"));
            return;
        }
        Command(c, Team.Impostor);
    }

    private static void Command(ChatCommandContext c, Team team)
    {
        var from = c.Player;
        if (from == null) return;
        string system = MessageStyle.DefaultTitle;
        // 秘匿のラバーズ (/lc) は統一に入れず、いつもラバーズだけのチャットのまま
        bool unify = Unify != null && Unify.GetBool() && team != Team.Lovers;
        if (unify && Enabled != null && Enabled.GetBool())
        {
            // 統一: ラバーズ以外で、使えて相手のいる陣営のうち、並びの先のものへ送る (どれにもいなければ、打ったコマンドの陣営で知らせる)
            foreach (var (t, _, _, _) in Teams)
                if (t != Team.Lovers && TeamOn(t) && Members(from, t).Count >= 2) { team = t; break; }
        }
        if (Enabled == null || !Enabled.GetBool() || !TeamOn(team))
        {
            Tell(from, system, GetString("TeamChat.Disabled"));
            return;
        }
        if (c.Args.Length < 2)
        {
            Tell(from, system, $"{c.Args[0]} {GetString("CommandUsage.TeamChat")}");
            return;
        }
        bool inTask = AllowInTask != null && AllowInTask.GetBool();
        if (!(GameStates.IsMeeting || (inTask && GameStates.IsInTask)) || !from.IsAlive())
        {
            Tell(from, system, GetString(inTask ? "TeamChat.NotNowAlive" : "TeamChat.NotNow"));
            return;
        }
        var members = Members(from, team);
        if (members.Count < 2)
        {
            Tell(from, system, GetString("TeamChat.NoTeam"));
            return;
        }
        var info = Teams.First(t => t.team == team);
        var text = ChatPushOut.Escape(string.Join(" ", c.Args.Skip(1)));
        var color = info.color ?? Utils.GetRoleColorCode(team == Team.Freeter ? CustomRoles.Freeter : CustomRoles.Lovers);
        var title = $"<color={color}>{string.Format(GetString(unify ? "TeamChat.UnifiedTitle" : info.title), NameOf(from))}</color>";
        Logger.Info($"陣営チャット ({team}): {from.PlayerId} → {members.Count - 1} 人", "TeamChat");
        foreach (var to in members) Tell(to, title, text);
        // フリーターのチャットは、死んでいる人にも全員届く (hamo と同じ)
        if (team == Team.Freeter)
            foreach (var dead in Main.AllPlayerControls.Where(p => p != null && p.Data != null && !p.Data.Disconnected && !p.IsAlive() && !members.Contains(p)))
                Tell(dead, title, text);
    }
}
