using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using AmongUs.GameOptions;

using TownOfHostL.Roles.Core;
using TownOfHostL.Roles.Core.Interfaces;
using TownOfHostL.Roles.Madmate;
using Hazel;

namespace TownOfHostL.Roles.Neutral;

public sealed class Strawdoll : PortedRole, IKiller, IUsePhantomButton
{
    public static readonly SimpleRoleInfo RoleInfo =
        SimpleRoleInfo.Create(
            typeof(Strawdoll),
            player => new Strawdoll(player),
            CustomRoles.Strawdoll,
            () => RoleTypes.Phantom,
            CustomRoleTypes.Neutral,
            (int)Options.offsetId.Hamo + 54700,
            SetupOptionItem,
            "St",
            "#7b4122",
            true,
            introSound: () => GetIntroSound(RoleTypes.Crewmate)
        );
    public Strawdoll(PlayerControl player)
    : base(
        RoleInfo,
        player,
        () => HasTask.False
    )
    {
        KillCooldown = OptionKillCoolDown.GetFloat();
        ShapeCooldown = OptionShapeCoolDown.GetFloat();
        CanUseVent = OptionCanUseVent.GetBool();
        WinKilledCount = OptionWinKilledCount.GetInt();
        IsTpToVent = OptionTpToVent.GetBool();
        reprisaldistance = OptionReprisalDistance.GetFloat();
        StopTime = OptionStopTime.GetFloat();
        IsNonSnap = OptionNonSnaptarget.GetBool();

        Target = null;
        killedcount = 0;
        ShapePosition = Vector2.zero;
        Ventid = -1;
        IsShapeShift = false;
    }
    public bool CanKill { get; private set; } = false;
    static OptionItem OptionWinKilledCount; static int WinKilledCount;
    static OptionItem OptionKillCoolDown; static float KillCooldown;
    static OptionItem OptionShapeCoolDown; static float ShapeCooldown;
    static OptionItem OptionCanUseVent; static bool CanUseVent;
    static OptionItem OptionTpToVent; static bool IsTpToVent;
    static OptionItem OptionNonSnaptarget; static bool IsNonSnap;
    static OptionItem OptionReprisalDistance; static float reprisaldistance;
    static OptionItem OptionStopTime; static float StopTime;

    PlayerControl Target;
    int killedcount;
    Vector2 ShapePosition;
    int Ventid;
    bool IsShapeShift;
    enum OptionName
    {
        StrawdollTargetCooldown,
        StrawdollShapeCooldown,
        StrawdollWinKilledCount,
        StrawdollTpToVent,
        StrawdollSuicidetarget,
        StrawdollReprisaldistance,
        StrawdollStoptime
    }

    private static void SetupOptionItem()
    {
        SoloWinOption.Create(RoleInfo, defo: 1);
        OptionWinKilledCount = IntegerOptionItem.Create(RoleInfo, OptionName.StrawdollWinKilledCount, new(1, 10, 1), 3, false);
        OptionKillCoolDown = FloatOptionItem.Create(RoleInfo, OptionName.StrawdollTargetCooldown, OptionBaseCoolTime, 10f, false)
            .SetValueFormat(OptionFormat.Seconds);
        OptionShapeCoolDown = FloatOptionItem.Create(RoleInfo, OptionName.StrawdollShapeCooldown, OptionBaseCoolTime, 10f, false)
            .SetValueFormat(OptionFormat.Seconds);
        OptionCanUseVent = BooleanOptionItem.Create(RoleInfo, GeneralOption.CanVent, false, false);
        OptionTpToVent = BooleanOptionItem.Create(RoleInfo, OptionName.StrawdollTpToVent, false, false, OptionCanUseVent);
        OptionNonSnaptarget = BooleanOptionItem.Create(RoleInfo, OptionName.StrawdollSuicidetarget, false, false);
        OptionReprisalDistance = FloatOptionItem.Create(RoleInfo, OptionName.StrawdollReprisaldistance, new(0, 3, 0.5f), 1f, false)
            .SetValueFormat(OptionFormat.Multiplier).SetZeroNotation(OptionZeroNotation.Off);
        OptionStopTime = FloatOptionItem.Create(RoleInfo, OptionName.StrawdollStoptime, new(0, 10, 0.5f), 3, false)
            .SetValueFormat(OptionFormat.Seconds).SetZeroNotation(OptionZeroNotation.Off);
    }
    public override void ApplyGameOptions(IGameOptions opt)
    {
        opt.SetFloat(FloatOptionNames.CrewLightMod, Main.DefaultCrewmateVision);
        opt.SetFloat(FloatOptionNames.ImpostorLightMod, Main.DefaultCrewmateVision);
        opt.SetVision(false);
        AURoleOptions.PhantomCooldown = ShapeCooldown;
    }
    public bool CanUseKillButton() => Target is null;
    public bool CanUseImpostorVentButton() => CanUseVent;
    public bool CanUseSabotageButton() => false;
    public float CalculateKillCooldown() => KillCooldown;
    public override string GetMark(PlayerControl seer, PlayerControl seen = null, bool isForMeeting = false)
    {
        seen ??= seer;
        bool IsSeenTarget = (seen?.PlayerId ?? 250) == (Target?.PlayerId ?? byte.MaxValue);
        if ((IsSeenTarget && IsShapeShift) || Is(seen))
            return Utils.ColorString(RoleInfo.RoleColor.ShadeColor(0.2f), $"({killedcount}/{WinKilledCount})");

        if (IsSeenTarget && !IsShapeShift) return $"<{RoleInfo.RoleColorCode}>★</color>";

        return "";
    }
    public override string GetProgressText(bool comms = false) => false ? Utils.ColorString(RoleInfo.RoleColor.ShadeColor(0.2f), $"({killedcount}/{WinKilledCount})") : "";
    public override string GetLowerText(PlayerControl seer, PlayerControl seen = null, bool isForMeeting = false, bool isForHud = false)
    {
        seen ??= seer;
        if (seen == seer)
        {
            var lowertext = Target == null ? GetString("StrawdollSetTarget") : GetString("StrawdollShape");
            return isForHud ? lowertext : $"<size=60%>{lowertext}</size>";
        }
        return "";
    }

    public void OnCheckMurderAsKiller(MurderInfo info)
    {
        info.DoKill = false;
        var (killer, target) = info.AttemptTuple;
        if (target.GetRoleClass() is MadPsycho ms)
        {
            ms.Psycho(Player, 1);
            return;
        }
        if (Target == null)
        {
            Target = target;
            Player.SetKillCooldown(target: target, ForceProtect: true, delay: true);
            Utils.NotifyRoles(SpecifySeer: Player);
        }
    }
    void IUsePhantomButton.OnClick(ref bool AdjustKillCooldown, ref bool? ResetCooldown)
    {
        AdjustKillCooldown = false;
        ResetCooldown = false;
        if (IsShapeShift) return;

        if (Target == null)
        {
            AdjustKillCooldown = true;
            ResetCooldown = false;
            return;
        }
        IsShapeShift = true;
        Player.RpcShapeshift(Target, true);
        ShapePosition = Player.GetTruePosition();
        Utils.NotifyRoles(true, SpecifySeer: Player);
        if (IsTpToVent)
        {
            Dictionary<Vent, float> Distance = new();
            Vector2 position = Player.transform.position;
            foreach (var vent in ShipStatus.Instance.AllVents)
                Distance.Add(vent, Vector2.Distance(position, vent.transform.position));

            Ventid = Distance.OrderByDescending(x => x.Value).Last().Key.Id;
            ShapePosition = Distance.OrderByDescending(x => x.Value).Last().Key.transform.position + new Vector3(0, 0.1f);
        }
    }
    public override void OnFixedUpdate(PlayerControl player)
    {
        if (reprisaldistance is 0) return;
        if (AmongUsClient.Instance.AmHost is false || player.IsAlive() is false || Target.IsAlive() is false || IsShapeShift is false) return;

        var distance = Vector2.Distance(player.GetTruePosition(), Target.GetTruePosition());
        if (distance < reprisaldistance)
        {
            IsShapeShift = false;
            MyState.DeathReason = CustomDeathReason.Spell;
            Kill.Suicide(Player);
        }
    }
    public override bool OnCheckMurderAsTarget(MurderInfo info)
    {
        var (killer, target) = info.AppearanceTuple;
        if (Target.IsAlive() && IsShapeShift && info.CheckHasGuard() is false)
        {
            if (IsNonSnap is false)
            {
                IsShapeShift = false;
                Target.RpcSnapTo(Player.GetTruePosition());
            }
            After(() =>
            {
                if (CustomRoleManager.OnCheckMurder(killer, Target, Target, Target, true, true, 10, CustomDeathReason.Spell))
                {
                    Target = null;
                    killedcount++;
                    Utils.AddGameLog("Strawdoll", string.Format(GetString("StrawdollKilledLog"), killedcount));
                    if (WinKilledCount <= killedcount)
                    {
                        if (CustomWinnerHolder.ResetAndSetAndChWinner(CustomWinner.Strawdoll, Player.PlayerId))
                        {
                            return;
                        }
                    }
                    IsShapeShift = false;
                    if (StopTime > 0)
                    {
                        var tmpSpeed = TownOfHostL.Modules.PlayerSpeed.Get(Player.PlayerId);
                        Holdings.Freeze(Player.PlayerId, "Strawdoll");
                        Player.MarkDirtySettings();
                        After(() =>
                        {
                            Holdings.RemoveSpeed(Player.PlayerId, "Strawdoll");
                            Player.MarkDirtySettings();
                            RPC.PlaySound(Player.PlayerId, Sounds.TaskComplete);
                        }, StopTime, "Strawdoll Stopmove");
                    }
                    Player.RpcShapeshift(Player, false);
                    Player.RpcSnapTo(ShapePosition);
                    if (IsTpToVent && Ventid > -1)
                    {
                        Player.MyPhysics.RpcEnterVent(Ventid);
                        return;
                    }
                    return;
                }
                Target = null;
                Utils.NotifyRoles(SpecifySeer: Player);
            }, IsNonSnap ? 0f : Main.LagTime, "SnapCheck");
            return false;
        }
        return true;
    }

    public override void OnStartMeeting()
    {
        Target = null;
        ShapePosition = Vector2.zero;
        Ventid = -1;
        IsShapeShift = false;
    }

    public override void OnPlayerLeft(byte playerId)
    {
        if (Target is not null && Target.PlayerId == playerId)
        {
            var (shifted, position, vent) = (IsShapeShift, ShapePosition, Ventid);
            Target = null;
            ShapePosition = Vector2.zero;
            Ventid = -1;
            IsShapeShift = false;

            if (!AmongUsClient.Instance.AmHost) return;

            if (shifted && Player.IsAlive() && GameStates.IsInTask && !GameStates.IsMeeting)
            {
                Player.RpcShapeshift(Player, false);
                Player.RpcSnapTo(position);
                if (IsTpToVent && vent > -1) Player.MyPhysics.RpcEnterVent(vent);
            }
            Player.SetKillCooldown(1);
        }
    }
    public override string GetAbilityButtonText() => GetString(StringNames.ShapeshiftAbility);
    bool IKiller.OverrideKillButtonText(out string text) { text = GetString("MadChanger_Targetset"); return true; }

    public override void CheckWinner(GameOverReason reason)
    {
    }
}
