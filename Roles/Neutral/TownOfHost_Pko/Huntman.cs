using System.Collections.Generic;
using System.Linq;
using AmongUs.GameOptions;
using TownOfHostL.Modules;
using TownOfHostL.Roles.Core;
using TownOfHostL.Roles.Core.Interfaces;
using UnityEngine;

namespace TownOfHostL.Roles.Neutral;

/// <summary>シェイプの画面で獲物を決め、近づくと飛び付いてキルする。キルの後は足が速くなり、周りの人の視界を奪うが、名前の色が全員に見える</summary>
public sealed class Huntman : PortedRole, IKiller
{
    public static readonly SimpleRoleInfo RoleInfo =
        SimpleRoleInfo.Create(
            typeof(Huntman),
            player => new Huntman(player),
            CustomRoles.Huntman,
            () => RoleTypes.Shapeshifter,
            CustomRoleTypes.Neutral,
            (int)Options.offsetId.Hamo + 994600,
            SetupOptionItem,
            "hut",
            "#cd853f",
            true,
            countType: CountTypes.Huntman,
            killingFaction: new(CountTypes.Huntman, CustomWinner.Huntman, 150, winnerRoles: [CustomRoles.Huntman]),
            flags: RoleFlags.NeutralKiller
        );
    public Huntman(PlayerControl player) : base(RoleInfo, player, () => HasTask.False) { }

    static OptionItem OptionCooldown;
    static OptionItem OptionCanVent;
    static OptionItem OptionImpostorVision;
    static OptionItem OptionCanSeeTeammate;
    static OptionItem OptionColorTime;
    static OptionItem OptionSpeedTime;
    static OptionItem OptionSpeed;
    static OptionItem OptionDarkenTime;
    static OptionItem OptionDarkenRange;
    /// <summary>飛び付ける距離</summary>
    const float Reach = 5f;
    const string SpeedKey = "Huntman";

    enum OptionName
    {
        StandMasterCanSeeOtherStand, HuntmanchangeColorTime, HuntmanSpeedBoostTime, HuntmanSpeedBoost, StealthDarkenDuration, HuntmanDarkenRange,
    }
    private static void SetupOptionItem()
    {
        SoloWinOption.Create(RoleInfo, defo: 0);
        OptionCooldown = FloatOptionItem.Create(RoleInfo, GeneralOption.Cooldown, new(0f, 180f, 0.5f), 40f, false).SetValueFormat(OptionFormat.Seconds);
        OptionCanVent = BooleanOptionItem.Create(RoleInfo, GeneralOption.CanVent, true, false);
        OptionImpostorVision = BooleanOptionItem.Create(RoleInfo, GeneralOption.ImpostorVision, true, false);
        OptionCanSeeTeammate = BooleanOptionItem.Create(RoleInfo, OptionName.StandMasterCanSeeOtherStand, true, false);
        OptionColorTime = FloatOptionItem.Create(RoleInfo, OptionName.HuntmanchangeColorTime, new(0f, 180f, 0.5f), 7.5f, false).SetValueFormat(OptionFormat.Seconds);
        OptionSpeedTime = FloatOptionItem.Create(RoleInfo, OptionName.HuntmanSpeedBoostTime, new(0f, 180f, 0.5f), 7.5f, false).SetValueFormat(OptionFormat.Seconds);
        OptionSpeed = FloatOptionItem.Create(RoleInfo, OptionName.HuntmanSpeedBoost, new(1f, 10f, 0.25f), 1.75f, false).SetValueFormat(OptionFormat.Multiplier);
        OptionDarkenTime = FloatOptionItem.Create(RoleInfo, OptionName.StealthDarkenDuration, new(0.5f, 30f, 0.5f), 1f, false).SetValueFormat(OptionFormat.Seconds);
        OptionDarkenRange = FloatOptionItem.Create(RoleInfo, OptionName.HuntmanDarkenRange, new(0f, 10f, 0.5f), 2.5f, false).SetValueFormat(OptionFormat.Multiplier);
        RoleAddAddons.Create(RoleInfo, NeutralKiller: true);
    }

    byte prey = byte.MaxValue;
    float colorLeft;
    float speedLeft;
    float darkLeft;
    float deadNoticeLeft;
    readonly List<byte> darkened = new();

    /// <summary>飛び付いている瞬間だけ true (キルボタンは無いが、キルの判定は通す)</summary>
    bool leaping;
    public bool CanUseKillButton() => leaping;
    public bool CanUseSabotageButton() => false;
    public bool CanUseImpostorVentButton() => OptionCanVent.GetBool();
    public float CalculateKillCooldown() => 0f;
    public override void ApplyGameOptions(IGameOptions opt)
    {
        opt.SetVision(OptionImpostorVision.GetBool());
        AURoleOptions.ShapeshifterCooldown = OptionCooldown.GetFloat();
        AURoleOptions.ShapeshifterDuration = 1f;
    }

    public override bool OnCheckShapeshift(PlayerControl target, ref bool animate)
    {
        animate = false;
        if (prey != byte.MaxValue || !Player.IsAlive() || target.PlayerId == Player.PlayerId) return false;
        if (target.Is(CustomRoles.Huntman) && OptionCanSeeTeammate.GetBool()) return false;
        if (target.IsAlive()) prey = target.PlayerId;
        else deadNoticeLeft = 5f;
        Utils.NotifyRoles(SpecifySeer: Player);
        return false;
    }

    public override void OnFixedUpdate(PlayerControl player)
    {
        if (!AmongUsClient.Instance.AmHost || prey == byte.MaxValue || !Player.IsAlive() || !GameStates.IsInTask || GameStates.CalledMeeting) return;
        // ベント・はしごの途中は飛び付かない (動かすと戻れなくなる)
        if (Player.inVent || Player.onLadder || Player.inMovingPlat) return;
        var target = Utils.GetPlayerById(prey);
        if (target == null || !target.IsAlive())
        {
            prey = byte.MaxValue;
            Utils.NotifyRoles(SpecifySeer: Player);
            return;
        }
        if (target.inVent || Vector2.Distance(Player.GetTruePosition(), target.GetTruePosition()) > Reach) return;
        prey = byte.MaxValue;
        // 王と独裁者は狩れない (返り討ちに遭う)
        if (target.Is(CustomRoles.King) || target.Is(CustomRoles.Autocrat))
        {
            MyState.DeathReason = CustomDeathReason.Suicide;
            Kill.Suicide(Player);
            return;
        }
        leaping = true;
        bool killed;
        try { killed = CustomRoleManager.OnCheckMurder(Player, target, Player, target, true, false, 2); }
        finally { leaping = false; }
        if (killed) AfterHunt();
        else Player.RpcResetAbilityCooldown();
        Utils.NotifyRoles(SpecifySeer: Player);
    }
    void AfterHunt()
    {
        colorLeft = OptionColorTime.GetFloat();
        speedLeft = OptionSpeedTime.GetFloat();
        if (speedLeft > 0f) Holdings.MultiplySpeed(Player.PlayerId, SpeedKey, OptionSpeed.GetFloat());
        Player.MarkDirtySettings();
        Player.RpcResetAbilityCooldown();
        darkLeft = OptionDarkenTime.GetFloat();
        float range = OptionDarkenRange.GetFloat();
        foreach (var pc in Main.AllAlivePlayerControls)
        {
            if (pc.Is(CustomRoles.Huntman) || Vector2.Distance(pc.GetTruePosition(), Player.GetTruePosition()) > range) continue;
            darkened.Add(pc.PlayerId);
            PlayerState.GetByPlayerId(pc.PlayerId).IsBlackOut = true;
            pc.MarkDirtySettings();
        }
        After(() => Utils.NotifyRoles(ForceLoop: true), 0.2f, "Huntman.Color");
    }

    protected override void OnTick(float seconds)
    {
        if (darkLeft > 0f && (darkLeft -= seconds) <= 0f) Brighten();
        if (speedLeft > 0f && (speedLeft -= seconds) <= 0f) StopSpeed();
        if (colorLeft > 0f && (colorLeft -= seconds) <= 0f) Utils.NotifyRoles(ForceLoop: true);
        if (deadNoticeLeft > 0f && (deadNoticeLeft -= seconds) <= 0f) Utils.NotifyRoles(SpecifySeer: Player);
    }
    void Brighten()
    {
        darkLeft = 0f;
        foreach (var id in darkened)
        {
            if (PlayerState.GetByPlayerId(id) is { } state) state.IsBlackOut = false;
            Utils.GetPlayerById(id)?.MarkDirtySettings();
        }
        darkened.Clear();
    }
    void StopSpeed()
    {
        speedLeft = 0f;
        Holdings.RemoveSpeed(Player.PlayerId, SpeedKey);
        Player.MarkDirtySettings();
    }
    void Stop()
    {
        prey = byte.MaxValue;
        colorLeft = deadNoticeLeft = 0f;
        Brighten();
        if (speedLeft > 0f) StopSpeed();
    }
    public override void OnStartMeeting() => Stop();
    public override void OnDestroy() => Stop();

    public override bool ShowsRoleColorToAll(bool isMeeting) => !isMeeting && colorLeft > 0f;
    protected override void RoleNameAsSeer(PlayerControl seen, ref bool enabled, ref Color roleColor, ref string roleText, ref bool addon)
    {
        if (seen.PlayerId == Player.PlayerId || !seen.Is(CustomRoles.Huntman) || !OptionCanSeeTeammate.GetBool()) return;
        enabled = true;
        addon = false;
    }
    public override string GetMark(PlayerControl seer, PlayerControl seen = null, bool isForMeeting = false)
    {
        seen ??= seer;
        return Is(seer) && seen.PlayerId == prey ? Utils.ColorString(RoleInfo.RoleColor, "▲") : "";
    }
    public override string GetLowerText(PlayerControl seer, PlayerControl seen = null, bool isForMeeting = false, bool isForHud = false)
    {
        seen ??= seer;
        if (!Is(seer) || !Is(seen) || isForMeeting || !Player.IsAlive()) return "";
        var text = Utils.ColorString(RoleInfo.RoleColor, GetString(deadNoticeLeft > 0f ? "HuntmanPreyDead" : prey == byte.MaxValue ? "HuntmanChoose" : "HuntmanApproach"));
        return isForHud ? text : $"<size=60%>{text}</size>";
    }
    public override string GetAbilityButtonText() => GetString("HuntmanAbility");
}
