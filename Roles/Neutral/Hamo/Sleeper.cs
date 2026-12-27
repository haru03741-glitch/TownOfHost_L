using AmongUs.GameOptions;
using Hazel;

using TownOfHostL.Roles.Core;
using TownOfHostL.Roles.Core.Interfaces;

namespace TownOfHostL.Roles.Neutral;

// From: TownOfHost_hamo
public sealed class Sleeper : PortedRole, IAdditionalWinner, IKiller
{
    public static readonly SimpleRoleInfo RoleInfo =
        SimpleRoleInfo.Create(
            typeof(Sleeper),
            player => new Sleeper(player),
            CustomRoles.Sleeper,
            () => RoleTypes.Phantom,
            CustomRoleTypes.Neutral,
            (int)Options.offsetId.Hamo + 56200,
            SetupOptionItem,
            "slp",
            "#7a6ff0",
            introSound: () => GetIntroSound(RoleTypes.Crewmate)
        );

    public Sleeper(PlayerControl player)
    : base(
        RoleInfo,
        player
    )
    {
        GaugeSpeedSeconds = OptionGaugeSpeed.GetInt();
        CoolTimeSeconds = OptionCoolTime.GetInt();
        VentDecreaseAmount = OptionVentDecrease.GetInt();
        PlayVentAnimation = OptionPlayVentAnimation.GetBool();
        AddWinOnly = OptionAddWinOnly.GetBool();

        SleepinessGauge = 0f;
        IsAsleepForever = false;
    }

    public static OptionItem OptionGaugeSpeed;
    public static OptionItem OptionCoolTime;
    public static OptionItem OptionVentDecrease;
    public static OptionItem OptionPlayVentAnimation;
    public static OptionItem OptionAddWinOnly;

    enum OptionName
    {
        SleeperGaugeSpeed,
        SleeperCoolTime,
        SleeperVentDecrease,
        SleeperPlayVentAnimation,
        SleeperAddWinOnly
    }

    private readonly int GaugeSpeedSeconds;
    private readonly int CoolTimeSeconds;
    private readonly int VentDecreaseAmount;
    private readonly bool PlayVentAnimation;
    private readonly bool AddWinOnly;

    public float SleepinessGauge;
    public bool IsAsleepForever;
    private float gaugeUpdateTimer = 0f;

    private float GetRemainingSecondsUntilFull()
    {
        float progressRatio = SleepinessGauge / 100f;
        float remaining = CoolTimeSeconds * (1f - progressRatio);
        return remaining;
    }

    public bool CanKill => false;
    public bool IsKiller => false;
    public bool CanUseSabotageButton() => false;
    public bool CanUseImpostorVentButton() => true;

    public override string GetAbilityButtonText() => GetString("Sleeper.Button");

    private static void SetupOptionItem()
    {
        SoloWinOption.Create(RoleInfo, defo: 15);
        OptionGaugeSpeed = IntegerOptionItem.Create(RoleInfo, OptionName.SleeperGaugeSpeed, new(1, 100, 1), 5, false)
            .SetValueFormat(OptionFormat.Seconds);
        OptionCoolTime = IntegerOptionItem.Create(RoleInfo, OptionName.SleeperCoolTime, new(1, 100, 1), 60, false)
            .SetValueFormat(OptionFormat.Seconds);
        OptionVentDecrease = IntegerOptionItem.Create(RoleInfo, OptionName.SleeperVentDecrease, new(10, 100, 10), 70, false)
            .SetValueFormat(OptionFormat.Percent);
        OptionPlayVentAnimation = BooleanOptionItem.Create(RoleInfo, OptionName.SleeperPlayVentAnimation, true, false);
        OptionAddWinOnly = BooleanOptionItem.Create(RoleInfo, OptionName.SleeperAddWinOnly, false, false);
    }

    public override void OnSpawn(bool initialState = false)
    {
        SleepinessGauge = 0f;
        if (AmongUsClient.Instance.AmHost) { }
    }

    public override void ApplyGameOptions(IGameOptions opt)
    {
        float remaining = GetRemainingSecondsUntilFull();
        AURoleOptions.PhantomCooldown = remaining > 0.1f ? remaining : 0.1f;
    }

    public override void OnFixedUpdate(PlayerControl player)
    {
        if (!AmongUsClient.Instance.AmHost) return;
        if (!GameStates.IsInTask) return;
        if (!Player.IsAlive()) return;
        if (IsAsleepForever) return;

        float prev = SleepinessGauge;

        float gaugePerSecond = 100f / UnityEngine.Mathf.Max(CoolTimeSeconds, 1);
        SleepinessGauge += gaugePerSecond * UnityEngine.Time.fixedDeltaTime;
        if (SleepinessGauge > 100f) SleepinessGauge = 100f;

        // ネイティブのクールダウンゲージ表示(ApplyGameOptions経由)と、永眠判定に使う
        // 内部値とのズレを防ぐため、毎フレームDirty化してApplyGameOptionsを反映させる。
        Player.MarkDirtySettings();

        gaugeUpdateTimer += UnityEngine.Time.fixedDeltaTime;
        bool percentChanged = UnityEngine.Mathf.FloorToInt(prev) != UnityEngine.Mathf.FloorToInt(SleepinessGauge);
        if (percentChanged && gaugeUpdateTimer >= GaugeSpeedSeconds)
        {
            gaugeUpdateTimer = 0f;
        }

        if (SleepinessGauge >= 100f)
            FallAsleepForever();
    }

    public override bool OnEnterVent(PlayerPhysics physics, int ventId)
    {
        if (!AmongUsClient.Instance.AmHost) return PlayVentAnimation;
        if (!Player.IsAlive() || IsAsleepForever) return PlayVentAnimation;

        SleepinessGauge -= VentDecreaseAmount;
        if (SleepinessGauge < 0f) SleepinessGauge = 0f;

        Player.MarkDirtySettings();
        Player.RpcResetAbilityCooldown(sync: true);
        Logger.Info($"{Player.GetNameWithRole().RemoveHtmlTags()} が眠った (睡魔ゲージ: {SleepinessGauge:F0}%)", "Sleeper");

        // falseを返すとベントから追い出されアニメーションも見せない = 「アニメーションを再生しない」設定に対応
        return PlayVentAnimation;
    }

    private void FallAsleepForever()
    {
        if (!AmongUsClient.Instance.AmHost) return;
        if (IsAsleepForever) return;

        IsAsleepForever = true;

        var state = PlayerState.GetByPlayerId(Player.PlayerId);
        state.DeathReason = CustomDeathReason.Suicide;
        Kill.Suicide(Player);

        Logger.Info($"{Player.GetNameWithRole().RemoveHtmlTags()} は永眠した", "Sleeper");
    }

    public bool CheckWin(ref CustomRoles winnerRole)
    {
        if (Player?.IsAlive() != true) return false;
        if (IsAsleepForever) return false;

        winnerRole = CustomRoles.Sleeper;

        if (!AddWinOnly)
        {
            CustomWinnerHolder.ResetAndSetAndChWinner(CustomWinner.Sleeper, Player.PlayerId, true);
        }

        return true;
    }
}
