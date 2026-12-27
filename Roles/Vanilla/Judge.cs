using System;
using UnityEngine;

using AmongUs.GameOptions;
using TownOfHostL.Roles.Core;

namespace TownOfHostL.Roles.Vanilla;

public sealed class Judge : RoleBase
{
    public static readonly SimpleRoleInfo RoleInfo =
        SimpleRoleInfo.CreateForVanilla(
            typeof(Judge),
            player => new Judge(player),
            RoleTypes.Judge,
            "#8cffff",
            flags: RoleFlags.NoComingOutOption
        );
    public Judge(PlayerControl player)
    : base(
        RoleInfo,
        player
    )
    { }

    private bool isMisfire = false;
    private int limitAbility = 1;

    public override bool CallJudgeVote(PlayerControl voter, PlayerControl votefor, ref byte ExilePlayerid)
        => JudgeOverrule(voter, votefor, ref ExilePlayerid, ref isMisfire, ref limitAbility,
            player => player.GetCustomRole().GetCustomRoleTypes()
                is CustomRoleTypes.Impostor or CustomRoleTypes.Madmate);

    public override void OnExileWrapUp(NetworkedPlayerInfo exiled, ref bool DecidedWinner)
        => SetMisfireDeathReason(this, exiled, ref isMisfire);

    public override string GetSuffix(PlayerControl seer, PlayerControl seen = null, bool isForMeeting = false)
        => isForMeeting && Is(seer) && Is(seen ?? seer)
            ? MeetingHint(this, limitAbility, Main.NormalOptions.GetFloat(FloatOptionNames.JudgeTaskRequirementPercentage)) : "";

    public static string MeetingHint(RoleBase role, int limitAbility, float requirement)
    {
        if (!role.Player.IsAlive() || limitAbility <= 0 || !Modules.SelfVoteManager.Canuseability()) return "";
        var tasks = role.MyTaskState;
        int remaining = Mathf.CeilToInt(tasks.AllTasksCount * requirement / 100f) - tasks.CompletedTasksCount;
        var text = remaining > 0
            ? string.Format(Translator.GetString("JudgeMeetingTasksLeft"), remaining)
            : Translator.GetString("JudgeMeetingReady");
        return text.Color(role.Player.GetRoleColor());
    }

    public static bool JudgeOverrule(PlayerControl voter, PlayerControl votefor, ref byte ExilePlayerid,
                                     ref bool isMisfire, ref int limitAbility,
                                     Func<PlayerControl, bool> canJudge)
    {
        ExilePlayerid = byte.MaxValue;
        if (voter == null || votefor == null) return false;
        if (!votefor.IsAlive()) return false;
        if (limitAbility <= 0)
        {
            Logger.Info($"{voter.GetNameWithRole()} は裁決回数を使い切っています", "Judge");
            return false;
        }
        limitAbility--;

        if (canJudge(votefor))
        {
            ExilePlayerid = votefor.PlayerId;
            votefor.SetRealKiller(voter);
        }
        else
        {
            isMisfire = true;
            ExilePlayerid = voter.PlayerId;
        }
        return true;
    }

    public static void SetMisfireDeathReason(RoleBase roleClass, NetworkedPlayerInfo exiled, ref bool isMisfire)
    {
        if (!isMisfire || exiled == null) return;
        isMisfire = false;
        if (exiled.PlayerId != roleClass.Player.PlayerId) return;
        roleClass.MyState.DeathReason = CustomDeathReason.Misfire;
    }
}
