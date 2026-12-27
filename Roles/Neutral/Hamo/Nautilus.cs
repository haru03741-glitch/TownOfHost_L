using AmongUs.GameOptions;

using TownOfHostL.Modules;
using TownOfHostL.Roles.Core;

namespace TownOfHostL.Roles.Crewmate;

// From: TownOfHost_hamo
public sealed class Nautilus : PortedRole
{
    public static readonly SimpleRoleInfo RoleInfo =
        SimpleRoleInfo.Create(
            typeof(Nautilus),
            player => new Nautilus(player),
            CustomRoles.Nautilus,
            () => RoleTypes.Crewmate,
            CustomRoleTypes.Crewmate,
            (int)Options.offsetId.Hamo + 39100,
            null,
            "naut",
            "#2700BD",
            introSound: () => GetIntroSound(RoleTypes.Crewmate)
        );

    public Nautilus(PlayerControl player)
    : base(
        RoleInfo,
        player
    )
    {
    }


    private bool revengedThisTurn;

    public override void OnReportDeadBody(PlayerControl reporter, NetworkedPlayerInfo target)
    {
        revengedThisTurn = false;
    }

    public override bool OnCheckMurderAsTarget(MurderInfo info)
    {
        if (!AmongUsClient.Instance.AmHost) return true;
        if (revengedThisTurn) return true;

        var killer = info.AttemptKiller;

        if (!MeetingVoteManager.LastVotes.TryGetValue(Player.PlayerId, out var votedForId))
            return true;

        if (votedForId == MeetingVoteManager.Skip || votedForId == MeetingVoteManager.NoVote)
            return true;

        var votedForPlayer = Utils.GetPlayerById(votedForId);
        if (votedForPlayer == null || !votedForPlayer.IsAlive())
            return true;

        if (votedForPlayer.PlayerId == killer.PlayerId)
        {
            CustomWinnerHolder.CantWinPlayerIds.Add(Player.PlayerId);
            Logger.Info($"{Player.GetNameWithRole().RemoveHtmlTags()}は前回投票した相手に殺されたため、勝利できなくなりました", "Nautilus");
            return true;
        }

        revengedThisTurn = true;
        var revengeTargetId = votedForPlayer.PlayerId;
        var selfId = Player.PlayerId;

        _ = new LateTask(() =>
        {
            var target = Utils.GetPlayerById(revengeTargetId);
            var self = Utils.GetPlayerById(selfId);
            if (target == null || self == null) return;
            if (!target.IsAlive()) return;

            CustomRoleManager.OnCheckMurder(
                self, target, self, target, true, false,
                deathReason: CustomDeathReason.Revenge);
            Logger.Info($"{self.GetNameWithRole().RemoveHtmlTags()}の道連れ先:{target.GetNameWithRole().RemoveHtmlTags()}", "Nautilus");
        }, 0.1f, "Nautilus.Revenge", true);

        return true;
    }

    public override void OnFixedUpdate(PlayerControl player)
    {
        if (!AmongUsClient.Instance.AmHost) return;
        if (!MeetingVoteManager.LastVotes.TryGetValue(Player.PlayerId, out var votedForId)) return;
        if (votedForId == MeetingVoteManager.Skip || votedForId == MeetingVoteManager.NoVote) return;

        if (!Main.AfterMeetingDeathPlayers.ContainsKey(Player.PlayerId)) return;
        if (!Main.AfterMeetingDeathPlayers.ContainsKey(votedForId)) return;

        if (!CustomWinnerHolder.CantWinPlayerIds.Contains(Player.PlayerId))
        {
            CustomWinnerHolder.CantWinPlayerIds.Add(Player.PlayerId);
            Logger.Info($"{Player.GetNameWithRole().RemoveHtmlTags()}は投票先の追放に伴う同時死亡のため、勝利できなくなりました", "Nautilus");
        }
    }
}
