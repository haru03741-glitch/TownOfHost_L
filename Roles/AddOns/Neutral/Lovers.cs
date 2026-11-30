using System.Collections.Generic;
using UnityEngine;
using TownOfHostL.Roles.Core;
using static TownOfHostL.Options;
using TownOfHostL.Attributes;
using TownOfHostL.Core.Win;
using TownOfHostL.Roles.Core.Interfaces;
using TownOfHostL.Roles.Neutral;

namespace TownOfHostL.Roles.AddOns.Common;

public static class Lovers
{
    public static readonly AddOnInfo Info = new(
        CustomRoles.Lovers,
        AddOnGroup.Neutral,
        "#ff6be4",
        setupOptions: SetupCustomOption,
        onAdd: Add,
        flags: RoleFlags.FirstWriteAddOn | RoleFlags.Pair | RoleFlags.TasksNotCountedForWin | RoleFlags.NoTeamWin | RoleFlags.NeedsSeenNames,
        win: new(SoloWinTier.Pair, CustomWinner.Lovers, CheckSoloWin, CheckAdditionalWin),
        chatCommand: "ラバーズ");

    private static Color RoleColor => Utils.GetRoleColor(CustomRoles.Lovers);
    public static List<PlayerControl> playersList = new(2);
    private static bool isLoversDead = false;
    public static OptionItem LoversAddWin;

    public static void SetupCustomOption()
    {
        SetupRoleOptions(TabGroup.Addons, CustomRoles.Lovers, (1, 1, 1));
        LoversAddWin = BooleanOptionItem.Create("LoversAddWin", false, TabGroup.Addons, false).SetParent(CustomRoleSpawnChances[CustomRoles.Lovers]);
    }
    [GameModuleInitializer]
    public static void Init()
    {
        playersList = new();
        isLoversDead = false;
    }
    public static void Add(byte playerId)
    {
        var lover = Utils.GetPlayerById(playerId);
        if (!playersList.Contains(lover))
            playersList.Add(lover);
        CustomRoleManager.OnPlayerDeadOthers.Add(OnPlayerDead);
        CustomRoleManager.OnPlayerRevivedOthers.Add(OnPlayerRevived);
    }
    /// <summary>恋人が全員生き返ったら、また後を追うようにする</summary>
    private static void OnPlayerRevived(byte playerId)
    {
        if (playersList.Count > 0 && playersList.TrueForAll(p => p != null && p.IsAlive())) isLoversDead = false;
    }
    /// <summary>恋人が死んだら (死に方によらず) 相方が後を追う。会議中なら会議の後に死ぬ</summary>
    private static void OnPlayerDead(byte playerId, CustomDeathReason _)
    {
        if (GameStates.IsMeeting) VoteSuicide(playerId);
        else KillSuicide(playerId);
    }
    public static bool IsEnable => playersList.Count > 0;

    /// <summary>追加勝利の設定 (恋人・純愛者のどちらか) が入っていれば、単独勝利せずに追加勝利する</summary>
    private static bool WinsAdditionally => LoversAddWin.GetBool() || (CustomRoles.PlatonicLover.IsPresent() && PlatonicLover.AddWin);
    /// <summary>恋人が全員生きていれば、タスク勝利以外の勝ちを横取りする</summary>
    private static bool CheckSoloWin(WinnerResolver.Context ctx, PlayerControl pc)
        => pc.IsAlive() && playersList.Count > 0 && playersList.TrueForAll(p => p.IsAlive())
           && ctx.Reason != GameOverReason.CrewmatesByTask && !WinsAdditionally;
    private static bool CheckAdditionalWin(PlayerControl pc) => pc.IsAlive() && WinsAdditionally;
    public static bool IsThisRole(byte playerId)
    {
        var pc = Utils.GetPlayerById(playerId);
        return playersList.Contains(pc);
    }

    public static void KillSuicide(byte deadTargetId)
    {
        var target = Utils.GetPlayerById(deadTargetId);
        if (!playersList.Contains(target) || isLoversDead) return;

        isLoversDead = true;

        foreach (var lover in playersList)
        {
            if (lover == target) continue;

            lover.SetRealKiller(target);
            PlayerState.GetByPlayerId(lover.PlayerId).DeathReason = CustomDeathReason.FollowingSuicide;
            Kill.Suicide(lover);
            Logger.Info($"{target.GetNameWithRole()}のLover後追い:{lover.GetNameWithRole()}", "KillFollowingSuicide");
        }
    }
    public static void VoteSuicide(byte deadTargetId)
    {
        var target = Utils.GetPlayerById(deadTargetId);
        if (!playersList.Contains(target) || isLoversDead) return;

        isLoversDead = true;

        foreach (var lover in playersList)
        {
            if (lover == target) continue;

            MeetingHudPatch.TryAddAfterMeetingDeathPlayers(CustomDeathReason.FollowingSuicide, lover.PlayerId);
            lover.SetRealKiller(target);
            Logger.Info($"{target.GetNameWithRole()}のLover後追い:{lover.GetNameWithRole()}", "VoteFollowingSuicide");
        }
    }

    public static string GetMark(PlayerControl seer, PlayerControl seen = null)
    {
        //seenが省略の場合seer
        seen ??= seer;

        if (seer.Is(CustomRoles.Lovers) && seen.Is(CustomRoles.Lovers))
            return "♥".Color(RoleColor);
        if (!seer.IsAlive() && seen.Is(CustomRoles.Lovers))
            return "♥".Color(RoleColor);

        return string.Empty;
    }
}