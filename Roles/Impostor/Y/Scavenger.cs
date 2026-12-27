using AmongUs.GameOptions;
using UnityEngine;

using TownOfHostL.Roles.Core;
using TownOfHostL.Roles.Crewmate;
using TownOfHostL.Roles.Core.Interfaces;

namespace TownOfHostL.Roles.Impostor;
public sealed class Scavenger : RoleBase, IImpostor, IDissolvingKiller
{
    public static readonly SimpleRoleInfo RoleInfo =
         SimpleRoleInfo.Create(
            typeof(Scavenger),
            player => new Scavenger(player),
            CustomRoles.Scavenger,
            () => RoleTypes.Impostor,
            CustomRoleTypes.Impostor,
            (int)Options.offsetId.ImpY + 500,
            SetUpOptionItem,
            "スカベンジャー"
        );
    public Scavenger(PlayerControl player)
    : base(
        RoleInfo,
        player
    )
    {
        KillCooldown = OptionKillCooldown.GetFloat();
        IgnoreBait = OptionIgnoreBait.GetBool();
        IsEatUpKillLimit = OptionIsEatUpKillLimit.GetBool();
        LimitMaxCount = OptionLimitMaxCount.GetInt();
        EraseBody = OptionEraseBody.GetBool();
        DissolveBody = OptionDissolveBody.GetBool();
    }
    private static OptionItem OptionKillCooldown;
    private static OptionItem OptionIgnoreBait;
    private static OptionItem OptionIsEatUpKillLimit;
    private static OptionItem OptionLimitMaxCount;
    private static OptionItem OptionEraseBody;
    private static OptionItem OptionDissolveBody;
    enum OptionName
    {
        ScavengerIgnoreBait,
        ScavengerIsEatUpKillLimit,
        ScavengerLimitMaxCount,
        ScavengerEraseBody,
        ScavengerDissolveBody,
    }
    private static float KillCooldown;
    public static bool IgnoreBait;
    private static bool IsEatUpKillLimit;
    private static int LimitMaxCount;
    private static bool EraseBody;
    private static bool DissolveBody;

    int limitCount;

    private static void SetUpOptionItem()
    {
        OptionKillCooldown = FloatOptionItem.Create(RoleInfo, GeneralOption.KillCooldown, new(0f, 180f, 2.5f), 30f, false)
            .SetValueFormat(OptionFormat.Seconds);
        OptionIsEatUpKillLimit = BooleanOptionItem.Create(RoleInfo, OptionName.ScavengerIsEatUpKillLimit, false, false);
        OptionLimitMaxCount = IntegerOptionItem.Create(RoleInfo, OptionName.ScavengerLimitMaxCount, new(1, 15, 1), 2, false).SetParent(OptionIsEatUpKillLimit)
            .SetValueFormat(OptionFormat.Pieces);
        OptionIgnoreBait = BooleanOptionItem.Create(RoleInfo, OptionName.ScavengerIgnoreBait, false, false);
        OptionEraseBody = BooleanOptionItem.Create(RoleInfo, OptionName.ScavengerEraseBody, true, false);
        OptionDissolveBody = BooleanOptionItem.Create(RoleInfo, OptionName.ScavengerDissolveBody, true, false).SetParent(OptionEraseBody);
    }
    public override void Add()
    {
        if (IsEatUpKillLimit)
        {
            limitCount = LimitMaxCount;
            Player.AddDoubleTrigger();
        }
    }
    public float CalculateKillCooldown() => KillCooldown;
    public override int? UsesRemaining => IsEatUpKillLimit ? limitCount : null;
    public override string GetProgressText(bool comms = false)
    {
        if (!IsEatUpKillLimit) return string.Empty;

        return Utils.ColorString(limitCount > 0 ? Palette.ImpostorRed : Color.gray, $"[{limitCount}]");
    }

    public void OnCheckMurderAsKiller(MurderInfo info)
    {
        if (!Is(info.AttemptKiller) || info.IsSuicide) return;
        if (!IsEatUpKillLimit || limitCount <= 0) return;
        if (!info.CanKill || info.CheckHasGuard()) return;

        (var killer, var target) = info.AttemptTuple;
        info.CanKill = killer.CheckDoubleTrigger(target, () =>
        {
            if (!killer.IsAlive() || !target.IsAlive()) return;
            var killerId = killer.PlayerId;
            var targetId = target.PlayerId;

            target.SetRealKiller(killer);
            Kill.Force(killer, target, dissolveBody: DissolvesEaten(target));
            limitCount--;
            Logger.Info($"{killer.GetNameWithRole()}：喰らいつくし 残り{limitCount}回", "Scavenger");

            Utils.NotifyRoles(SpecifySeer: killer);
            EatUpKill(killer, target);
        });
    }
    public void OnMurderPlayerAsKiller(MurderInfo info)
    {
        (var killer, var target) = info.AttemptTuple;
        if (!Is(info.AttemptKiller) || info.IsSuicide) return;
        if (IsEatUpKillLimit) return;

        EatUpKill(killer, target);
    }

    public bool DissolvesBody(PlayerControl target) => !IsEatUpKillLimit && DissolvesEaten(target);

    private static bool DissolvesEaten(PlayerControl target)
        => EraseBody && DissolveBody && (IgnoreBait || !target.Is(CustomRoles.Bait));

    private static void EatUpKill(PlayerControl killer, PlayerControl target)
    {
        if (!IgnoreBait && target.Is(CustomRoles.Bait))
        {
            Logger.Info($"{target.GetNameWithRole()}：ベイトキルなので通報される", "Scavenger");
        }
        else
        {
            if (target.Is(CustomRoles.Bait)) Bait.BaitKillPlayer = null;
            ReportDeadBodyPatch.CannotReportByDeadBodyList.Add(target.PlayerId);
            Logger.Info($"{target.GetNameWithRole()}：通報できない死体", "Scavenger");
            if (EraseBody) Modules.DeadBodyEraser.EraseAfterKill(target.PlayerId);
        }
    }

}