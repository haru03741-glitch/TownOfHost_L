using AmongUs.GameOptions;
using Hazel;
using TownOfHostL.Roles.Core;
using TownOfHostL.Roles.Core.Interfaces;
using UnityEngine;

namespace TownOfHostL.Roles.Neutral;

public sealed class Mario : PortedRole, IKiller, IUsePhantomButton
{
    public static readonly SimpleRoleInfo RoleInfo =
        SimpleRoleInfo.Create(
            typeof(Mario),
            player => new Mario(player),
            CustomRoles.Mario,
            () => OptionVentCooldown.GetFloat() < 2f ? RoleTypes.Phantom : RoleTypes.Engineer,
            CustomRoleTypes.Neutral,
            (int)Options.offsetId.Hamo + 552900,
            SetupOptionItem,
            "Mi",
            "#ff6201"
        );

    public Mario(PlayerControl player)
        : base(RoleInfo, player)
    {
        VentCooldownTimer = OptionVentCooldown.GetFloat();
        Count = OptionWinVentCount.GetInt();
    }
    static OptionItem OptionVentCooldown;
    static OptionItem OptionWinVentCount;

    float? VentCooldownTimer;
    // 今の待ち時間を本人の画面へ送ったか (本人の画面が自分で数えるので 1 回でよい)
    bool cooldownShown;
    int Count;
    enum OptionName
    {
        MarioVentCooldown,
        MarioVentCount
    }

    private static void SetupOptionItem()
    {
        SoloWinOption.Create(RoleInfo, defo: 15);
        OptionVentCooldown = FloatOptionItem.Create(RoleInfo, OptionName.MarioVentCooldown, new(0f, 180f, 0.5f), 2f, false)
            .SetValueFormat(OptionFormat.Seconds);
        OptionWinVentCount = IntegerOptionItem.Create(RoleInfo, OptionName.MarioVentCount, new(1, 999, 1), 30, false)
            .SetValueFormat(OptionFormat.Times);
    }
    public override void ApplyGameOptions(IGameOptions opt)
    {
        opt.SetVision(false);
        AURoleOptions.EngineerCooldown = OptionVentCooldown.GetFloat();
        AURoleOptions.EngineerInVentMaxTime = 0.1f;
        AURoleOptions.PhantomCooldown = VentCooldownTimer ?? 0f;
    }
    float IKiller.CalculateKillCooldown() => 999f;
    bool IKiller.CanUseSabotageButton() => false;
    bool IKiller.CanUseImpostorVentButton() => true;
    bool IKiller.CanUseKillButton() => false;
    bool IKiller.CanKill => false;
    public override bool CanVentMoving(PlayerPhysics physics, int ventId) => false;
    bool IUsePhantomButton.IsPhantomRole => true;
    bool IUsePhantomButton.IsresetAfterKill => false;
    public override void OnFixedUpdate(PlayerControl player)
    {
        if (OptionVentCooldown.GetFloat() >= 2f) return;

        if (VentCooldownTimer != null && VentCooldownTimer > 0f)
        {
            if (!cooldownShown)
            {
                cooldownShown = true;
                Player.RpcResetAbilityCooldown(sync: true);
            }
            VentCooldownTimer -= Time.fixedDeltaTime;
        }
    }
    public override bool OnEnterVent(PlayerPhysics physics, int ventId)
    {
        // 2 秒以上の待ち時間は、エンジニアの待ち時間として本人の画面が数える (OnFixedUpdate では減らない)
        if (VentCooldownTimer == null || OptionVentCooldown.GetFloat() < 2f && VentCooldownTimer > 0.1f) return false;

        --Count;
        Utils.NotifyRoles(SpecifySeer: Player);
        if (Count <= 0)
        {
            Win();
        }
        After(() =>
        {
            if (Player != null && Player.inVent) Player.MyPhysics.RpcBootFromVent(ventId);
        }, 0.5f, "Mario.Boot");
        VentCooldownTimer = null;
        cooldownShown = false;
        _ = new LateTask(() => VentCooldownTimer = OptionVentCooldown.GetFloat(), 1.2f, "", true);
        return true;
    }
    public override string GetProgressText(bool comms = false)
    {
        var progress = Utils.ColorString(RoleInfo.RoleColor, $"({Count})");
        return progress;
    }
    private void Win()
    {
        if (CustomWinnerHolder.ResetAndSetAndChWinner(CustomWinner.Mario, Player.PlayerId))
        {
            CustomWinnerHolder.WinnerIds.Add(Player.PlayerId);
            CustomWinnerHolder.NeutralWinnerIds.Add(Player.PlayerId);
        }
    }
    void IUsePhantomButton.OnClick(ref bool AdjustKillCooldown, ref bool? ResetCooldown)
    {
        AdjustKillCooldown = false;
        ResetCooldown = false;
    }
    public override string GetAbilityButtonText() => GetString("TriggerVent");
}
