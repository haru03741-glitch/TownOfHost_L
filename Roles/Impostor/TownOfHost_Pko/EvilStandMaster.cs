using System.Collections.Generic;
using System.Linq;
using AmongUs.GameOptions;
using Hazel;
using UnityEngine;
using TownOfHostL.Roles.Core;
using TownOfHostL.Roles.Core.Interfaces;
using static TownOfHostL.Utils;
using static TownOfHostL.Translator;
using static TownOfHostL.Utils;

namespace TownOfHostL.Roles.Impostor;

public sealed class EvilStandMaster : PortedRole, IImpostor, IUsePhantomButton
{
    public static readonly SimpleRoleInfo RoleInfo =
        SimpleRoleInfo.Create(
            typeof(EvilStandMaster),
            player => new EvilStandMaster(player),
            CustomRoles.EvilStandMaster,
            () => RoleTypes.Phantom,
            CustomRoleTypes.Impostor,
            (int)Options.offsetId.Hamo + 327000,
            SetupOptionItem,
            "esm"
        );

    public EvilStandMaster(PlayerControl player) : base(RoleInfo, player) { }

    static OptionItem OptionWarpCooldown;
    static OptionItem OptionWarpStayDuration;
    static OptionItem OptionReduceTeammateKillCD;
    static OptionItem OptionTeammateKillCDReduce;
    static OptionItem OptionReduceOwnKillCD;
    static OptionItem OptionOwnKillCDReduce;

    static float WarpCooldown;
    static float WarpStayDuration;
    static bool ReduceTeammateKillCD;
    static float TeammateKillCDReduce;
    static bool ReduceOwnKillCD;
    static float OwnKillCDReduce;

    enum OptionName
    {
        EvilStandMasterWarpCooldown,
        EvilStandMasterWarpStayDuration,
        EvilStandMasterReduceTeammateKillCD,
        EvilStandMasterTeammateKillCDReduce,
        EvilStandMasterReduceOwnKillCD,
        EvilStandMasterOwnKillCDReduce,
    }

    static void SetupOptionItem()
    {
        OptionWarpCooldown = FloatOptionItem.Create(RoleInfo, OptionName.EvilStandMasterWarpCooldown,
            new(1f, 180f, 1f), 30f, false).SetValueFormat(OptionFormat.Seconds);

        OptionWarpStayDuration = FloatOptionItem.Create(RoleInfo, OptionName.EvilStandMasterWarpStayDuration,
            new(0f, 30f, 0.5f), 5f, false).SetValueFormat(OptionFormat.Seconds);

        OptionReduceTeammateKillCD = BooleanOptionItem.Create(RoleInfo, 
            OptionName.EvilStandMasterReduceTeammateKillCD, true, false);
        OptionTeammateKillCDReduce = FloatOptionItem.Create(RoleInfo, 
            OptionName.EvilStandMasterTeammateKillCDReduce,
            new(0f, 60f, 0.5f), 10f, false, OptionReduceTeammateKillCD).SetValueFormat(OptionFormat.Seconds);

        OptionReduceOwnKillCD = BooleanOptionItem.Create(RoleInfo, 
            OptionName.EvilStandMasterReduceOwnKillCD, true, false);
        OptionOwnKillCDReduce = FloatOptionItem.Create(RoleInfo, 
            OptionName.EvilStandMasterOwnKillCDReduce,
            new(0f, 60f, 0.5f), 5f, false, OptionReduceOwnKillCD).SetValueFormat(OptionFormat.Seconds);
    }

    public override void Add()
    {
        WarpCooldown = OptionWarpCooldown.GetFloat();
        WarpStayDuration = OptionWarpStayDuration.GetFloat();
        ReduceTeammateKillCD = OptionReduceTeammateKillCD.GetBool();
        TeammateKillCDReduce = OptionTeammateKillCDReduce.GetFloat();
        ReduceOwnKillCD = OptionReduceOwnKillCD.GetBool();
        OwnKillCDReduce = OptionOwnKillCDReduce.GetFloat();
    }

    public float CalculateKillCooldown() => 30f;
    public bool CanUseKillButton() => Player.IsAlive();
    public bool CanUseSabotageButton() => true;
    public bool CanUseImpostorVentButton() => true;

    public override void ApplyGameOptions(IGameOptions opt)
    {
        AURoleOptions.PhantomCooldown = WarpCooldown;
    }

    public void OnClick(ref bool AdjustKillCooldown, ref bool? ResetCooldown)
    {
        AdjustKillCooldown = true;
        ResetCooldown = false;
        if (!Player.IsAlive()) return;

        var candidates = GetWarpCandidates();

        if (candidates.Count == 0)
        {
            if (ReduceOwnKillCD && OwnKillCDReduce > 0f)
            {
                AdjustKillCooldown = false;

                float newCd = Mathf.Max(0.1f, Player.killTimer - OwnKillCDReduce);
                Player.SetKillCooldown(newCd);
                Logger.Info($"[EvilStandMaster] ワープ不可→自分のキルCD {OwnKillCDReduce}秒短縮", "EvilStandMaster");
            }
            return;
        }

        var target = candidates[IRandom.Instance.Next(candidates.Count)];
        var pos = Player.GetTruePosition();

        target.RpcSnapTo(pos);
        Logger.Info($"[EvilStandMaster] {target.Data?.PlainName()} を {pos} にワープ", "EvilStandMaster");

        if (WarpStayDuration > 0f)
        {
            var origSpeed = TownOfHostL.Modules.PlayerSpeed.Get(target.PlayerId);

            Holdings.Freeze(target.PlayerId, "EvilStandMaster");
            target.MarkDirtySettings();

            After(() =>
            {
                if (!target.IsAlive()) return;
                Holdings.RemoveSpeed(target.PlayerId, "EvilStandMaster");
                target.MarkDirtySettings();
            }, WarpStayDuration, $"EvilStandMaster.Unfreeze.{target.PlayerId}");
        }

        if (ReduceTeammateKillCD && TeammateKillCDReduce > 0f)
        {
            float newCd = Mathf.Max(0.1f, target.killTimer - TeammateKillCDReduce);
            target.SetKillCooldown(newCd);
            Logger.Info($"[EvilStandMaster] {target.Data?.PlainName()} のキルCD {TeammateKillCDReduce}秒短縮", "EvilStandMaster");
        }

        Utils.NotifyRoles();
    }

    private List<PlayerControl> GetWarpCandidates()
    {
        return Main.AllAlivePlayerControls
            .Where(pc =>
                pc.PlayerId != Player.PlayerId &&
                pc.GetCustomRole().IsImpostor() &&
                !pc.inVent &&
                !pc.inMovingPlat &&
                !pc.walkingToVent &&
                !pc.onLadder &&
                !pc.MyPhysics.Animations.IsPlayingEnterVentAnimation() &&
                !pc.MyPhysics.Animations.IsPlayingAnyLadderAnimation())
            .ToList();
    }

    bool IUsePhantomButton.IsresetAfterKill => false;
    bool IUsePhantomButton.UseOneclickButton => true;

    public override string GetAbilityButtonText() => GetString("EvilStandMasterButtonText");

    public override string GetLowerText(PlayerControl seer, PlayerControl seen = null,
        bool isForMeeting = false, bool isForHud = false)
    {
        seen ??= seer;
        if (!Is(seer) || seer.PlayerId != seen.PlayerId || !Player.IsAlive() || isForMeeting) return "";

        var count = GetWarpCandidates().Count;
        string size = isForHud ? "" : "<size=60%>";
        string color = RoleInfo.RoleColorCode;

        return count > 0
            ? $"{size}<color={color}>{string.Format(GetString("EvilStandMaster.Targets"), count)}</color>"
            : $"{size}<color=#888888>{GetString("EvilStandMaster.NoTargets")}</color>";
    }
}
