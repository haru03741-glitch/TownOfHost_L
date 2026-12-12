using System.Collections.Generic;
using System.Linq;
using AmongUs.GameOptions;
using TownOfHostL.Modules;
using TownOfHostL.Roles.Core;
using TownOfHostL.Roles.Impostor;
using static TownOfHostL.Translator;

namespace TownOfHostL.Roles.Crewmate;

// 君臨者: キルでは死なない。会議で設定数の票を受けると追放される。死ぬ (追放される) と、クルーが後追いし、バフ属性を失い、役職がクルーになる。
// クルー陣営からは君臨者だと分かる。
// 役職の元: TownOfHost_K (TownOfHost-hamo の King から移した)
public sealed class King : RoleBase
{
    public static readonly SimpleRoleInfo RoleInfo =
        SimpleRoleInfo.Create(
            typeof(King),
            player => new King(player),
            CustomRoles.King,
            () => RoleTypes.Crewmate,
            CustomRoleTypes.Crewmate,
            (int)Options.offsetId.Hamo + 32200,
            SetupOptionItem,
            "k",
            "#FFD700"
        );

    public King(PlayerControl player)
    : base(RoleInfo, player)
    {
        isDead = false;
        isExiled = false;
        penaltyDone = false;
        Holdings.Subscribe(CustomRoleManager.EveryoneNeedsSeenNamesOthers, () => true);
    }

    private static OptionItem OptExileVoteCount;
    private static OptionItem OptExileCrewDies;
    private static OptionItem OptDeathReason;
    private static OptionItem OptRemoveAddonCount;
    private static OptionItem OptRemoveRoleCount;
    private static OptionItem OptCanBeGuessed;

    private static readonly CustomDeathReason[] DeathReasons =
    {
        CustomDeathReason.Kill, CustomDeathReason.Suicide, CustomDeathReason.Revenge, CustomDeathReason.FollowingSuicide
    };

    private bool isDead;
    private bool isExiled;
    private bool penaltyDone;

    private enum OptionName
    {
        KingExileVoteCount,
        KingExileCrewDies,
        KingDeathReason,
        KingAddon,
        KingRole,
        KingCanGuesser,
    }

    private static void SetupOptionItem()
    {
        OptExileVoteCount = IntegerOptionItem.Create(RoleInfo, OptionName.KingExileVoteCount, new(1, 15, 1), 3, false)
            .SetValueFormat(OptionFormat.Votes);
        OptExileCrewDies = IntegerOptionItem.Create(RoleInfo, OptionName.KingExileCrewDies, new(0, 15, 1), 5, false)
            .SetValueFormat(OptionFormat.Players);
        OptDeathReason = StringOptionItem.Create(RoleInfo, OptionName.KingDeathReason,
            DeathReasons.Select(r => "DeathReason." + r).ToArray(), 3, false);
        OptRemoveAddonCount = IntegerOptionItem.Create(RoleInfo, OptionName.KingAddon, new(0, 15, 1), 5, false)
            .SetValueFormat(OptionFormat.Players);
        OptRemoveRoleCount = IntegerOptionItem.Create(RoleInfo, OptionName.KingRole, new(0, 15, 1), 5, false)
            .SetValueFormat(OptionFormat.Players);
        OptCanBeGuessed = BooleanOptionItem.Create(RoleInfo, OptionName.KingCanGuesser, true, false);
    }

    /// <summary>ゲッサーで撃てない君臨者か (設定「ゲッサーで撃ち抜けれる」が OFF)</summary>
    public static bool IsGuessImmune(PlayerControl target)
        => target != null && target.GetRoleClass() is King && OptCanBeGuessed?.GetBool() == false;

    private CustomDeathReason FollowReason
        => DeathReasons[System.Math.Clamp(OptDeathReason.GetValue(), 0, DeathReasons.Length - 1)];

    public override bool VotingResults(ref NetworkedPlayerInfo Exiled, ref bool IsTie, Dictionary<byte, int> vote, byte[] mostVotedPlayers, bool ClearAndExile)
    {
        if (vote.TryGetValue(Player.PlayerId, out var count) && count >= OptExileVoteCount.GetInt())
        {
            IsTie = false;
            Exiled = Player.Data;
            isExiled = true;
            return true;
        }
        return false;
    }

    public override bool OnCheckMurderAsTarget(MurderInfo info)
    {
        info.GuardPower = 9;
        var (killer, target) = info.AppearanceTuple;
        // バウンティハンターの狙いが君臨者なら、狙いを引き直す
        if (killer.GetRoleClass() is BountyHunter bountyHunter && bountyHunter.GetTarget() == Player)
            bountyHunter.ResetTarget();
        killer.SetKillCooldown(ForceProtect: true, target: target);
        return false;
    }

    public override void OnPlayerDead(PlayerControl player)
    {
        if (player.PlayerId != Player.PlayerId) return;
        // 試合中に抜けただけの死では罰を起こさない (追放の後に抜けた時は OnPlayerLeft が遅らせて起こす)
        if (!isExiled && MyState.DeathReason is CustomDeathReason.Disconnected) return;
        TriggerPenalty();
    }

    public override void OnPlayerLeft(byte playerId)
    {
        if (playerId != Player.PlayerId) return;
        if (AmongUsClient.Instance.AmHost && isExiled && !penaltyDone)
            _ = new LateTask(TriggerPenalty, 20f, "KingExiledLeft");
        isDead = true;
    }

    public override void OnFixedUpdate(PlayerControl player)
    {
        if (!AmongUsClient.Instance.AmHost) return;
        if (GameStates.ExiledAnimate) return;
        if (!isExiled)
        {
            if (isDead) return;
            if (player.Data.Disconnected && MyState.DeathReason is CustomDeathReason.Disconnected) return;
        }
        if (!player.IsAlive()) TriggerPenalty();
    }

    private void TriggerPenalty()
    {
        if (!AmongUsClient.Instance.AmHost) return;
        if (penaltyDone) return;
        if (isDead && !isExiled) return;
        penaltyDone = true;
        isDead = true;
        isExiled = false;

        var rand = IRandom.Instance;
        var crews = Main.AllAlivePlayerControls
            .Where(pc => pc != null && pc != Player && pc.IsAlive() && pc.Is(CustomRoleTypes.Crewmate))
            .ToList();

        // 後追い (選ばれた人は、属性・役職を失う対象から外れる)
        for (var i = 0; i < OptExileCrewDies.GetInt(); i++)
        {
            var target = TakeRandom(crews, rand, remove: true);
            if (target == null) break;
            KillFollower(target, i);
        }

        // バフ属性を失う
        for (var i = 0; i < OptRemoveAddonCount.GetInt(); i++)
        {
            var target = TakeRandom(crews, rand, remove: false);
            if (target == null) break;
            var state = PlayerState.GetByPlayerId(target.PlayerId);
            if (state == null) continue;
            foreach (var addon in state.SubRoles.Where(a => a.IsBuffAddOn()).ToArray())
            {
                state.RemoveSubRole(addon);
                Logger.Info($"{target.GetNameWithRole().RemoveHtmlTags()} の {addon} を外した", "King");
            }
        }

        // 役職がクルーになる
        for (var i = 0; i < OptRemoveRoleCount.GetInt(); i++)
        {
            var target = TakeRandom(crews, rand, remove: false);
            if (target == null) break;
            if (target.GetCustomRole() == CustomRoles.Crewmate) continue;
            target.RpcChangeRole(CustomRoles.Crewmate);
            Logger.Info($"{target.GetNameWithRole().RemoveHtmlTags()} の役職がクルーになった", "King");
        }

        _ = new LateTask(() => Utils.NotifyRoles(ForceLoop: true), 0.4f, "KingResetNotify");
    }

    private static PlayerControl TakeRandom(List<PlayerControl> list, IRandom rand, bool remove)
    {
        while (list.Count > 0)
        {
            var index = rand.Next(0, list.Count);
            var pc = list[index];
            if (pc == null || !pc.IsAlive())
            {
                list.RemoveAt(index);
                continue;
            }
            if (remove) list.RemoveAt(index);
            return pc;
        }
        return null;
    }

    private void KillFollower(PlayerControl target, int order)
    {
        var reason = FollowReason;
        target.SetRealKiller(Player);
        if (GameStates.CalledMeeting || MeetingHud.Instance != null)
        {
            MeetingHudPatch.TryAddAfterMeetingDeathPlayers(reason, target.PlayerId);
            Logger.Info($"{target.GetNameWithRole().RemoveHtmlTags()} は会議の後に後追いする", "King");
            return;
        }
        // 君臨者はもう死んでいるので、君臨者を殺し手にしたキルの判定は通らない。後追いする本人の死として起こす
        var state = PlayerState.GetByPlayerId(target.PlayerId);
        if (state != null) state.DeathReason = reason;
        if (GameStates.ExiledAnimate || AntiBlackout.IsCached)
        {
            // 追放の形は 1 人ごとに全員の情報を送り直すので、同じフレームに何人も送らないよう 0.3 秒ずつ空ける
            if (order == 0) target.RpcExileV3(reason);
            else _ = new LateTask(() => { if (target != null && target.IsAlive()) target.RpcExileV3(reason); }, 0.3f * order, "KingFollowExile");
        }
        else Kill.Suicide(target);
        Logger.Info($"{target.GetNameWithRole().RemoveHtmlTags()} が巻き込まれた", "King");
    }

    // クルー陣営からは君臨者だと分かる
    public override void OverrideDisplayRoleNameAsSeen(PlayerControl seer, bool isMeeting, ref TownOfHostL.Core.RoleNameView view)
    {
        seer ??= Player;
        if (seer.PlayerId == Player.PlayerId) return;
        if (!seer.Is(CustomRoleTypes.Crewmate)) return;
        view.Enabled = true;
        view.SetMainRole(RoleInfo.RoleColor, GetString("King"));
    }
}
