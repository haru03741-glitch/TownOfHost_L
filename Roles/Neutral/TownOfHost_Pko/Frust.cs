using System.Linq;
using AmongUs.GameOptions;
using TownOfHostL.Core.Win;
using TownOfHostL.Modules;
using TownOfHostL.Roles.Core;
using TownOfHostL.Roles.Core.Interfaces;

namespace TownOfHostL.Roles.Neutral;

/// <summary>キルされると返り討ちにして、キルできるようになる。されなければ、最後まで生き残って勝つ</summary>
public sealed class Frust : PortedRole, IKiller, ISchrodingerCatOwner
{
    public static readonly SimpleRoleInfo RoleInfo =
        SimpleRoleInfo.Create(
            typeof(Frust),
            player => new Frust(player),
            CustomRoles.Frust,
            () => OptionVentBefore.GetBool() ? RoleTypes.Engineer : RoleTypes.Crewmate,
            CustomRoleTypes.Neutral,
            (int)Options.offsetId.Hamo + 994500,
            SetupOptionItem,
            "Frt",
            "#ff8c00",
            true,
            countType: CountTypes.Crew,
            winTakeOvers: [new(WinTakeOverStage.AfterSoloWins, 110, (ref GameOverReason reason, CustomWinner team) => CheckSurvivorWin(ref reason))],
            killingFaction: new(CountTypes.Frust, CustomWinner.Frust, 160, addWinners: AddWinners)
        );
    public Frust(PlayerControl player) : base(RoleInfo, player, () => HasTask.False)
        => Holdings.Subscribe(CustomRoleManager.TaskWinBlockersOthers, BlockTaskWin);

    static OptionItem OptionKillCooldown;
    static OptionItem OptionVentBefore;
    static OptionItem OptionVentAfter;
    static OptionItem OptionSabotage;
    static OptionItem OptionCrewTaskWin;
    enum OptionName { FrustBeforeCanVent, FrustAfterCanVent, FrustCanSabotage, FoxCrewTaskFin }
    enum FoxCrewTaskFin { FoxCrewTaskFin_MyWin, FoxCrewTaskFin_Lose, FoxCrewTaskFin_NoGameEnd, FoxCrewTaskFin_Addwin }

    /// <summary>一度キルされて、キルできるようになったか</summary>
    bool angry;

    private static void SetupOptionItem()
    {
        SoloWinOption.Create(RoleInfo);
        OptionCrewTaskWin = StringOptionItem.Create(RoleInfo, OptionName.FoxCrewTaskFin, EnumHelper.GetAllNames<FoxCrewTaskFin>(), 0, false);
        OptionKillCooldown = FloatOptionItem.Create(RoleInfo, GeneralOption.KillCooldown, OptionBaseCoolTime, 30f, false).SetValueFormat(OptionFormat.Seconds);
        OptionVentBefore = BooleanOptionItem.Create(RoleInfo, OptionName.FrustBeforeCanVent, false, false);
        OptionVentAfter = BooleanOptionItem.Create(RoleInfo, OptionName.FrustAfterCanVent, true, false);
        OptionSabotage = BooleanOptionItem.Create(RoleInfo, OptionName.FrustCanSabotage, true, false);
    }

    public override bool? KillsAsNeutral => angry;
    public SchrodingerCat.TeamType SchrodingerCatChangeTo => SchrodingerCat.TeamType.Frust;
    public float CalculateKillCooldown() => OptionKillCooldown.GetFloat();
    public bool CanKill => angry;
    public bool CanUseKillButton() => angry && Player.IsAlive();
    public bool CanUseSabotageButton() => angry && OptionSabotage.GetBool();
    public bool CanUseImpostorVentButton() => angry && OptionVentAfter.GetBool();
    public override bool CanUseAbilityButton() => !angry && OptionVentBefore.GetBool();
    public override bool CanClickUseVentButton => (angry ? OptionVentAfter : OptionVentBefore).GetBool();
    public override RoleTypes? CurrentSelfRole => angry ? RoleTypes.Impostor : OptionVentBefore.GetBool() ? RoleTypes.Engineer : RoleTypes.Crewmate;
    public override RoleTypes? AfterMeetingRole => CurrentSelfRole;
    public override void ApplyGameOptions(IGameOptions opt)
    {
        opt.SetVision(false);
        AURoleOptions.EngineerCooldown = 0f;
        AURoleOptions.EngineerInVentMaxTime = 0f;
    }

    public override bool OnCheckMurderAsTarget(MurderInfo info)
    {
        if (!AmongUsClient.Instance.AmHost || angry || info.IsSuicide || !info.DoKill || !info.CanKill || info.KillPower > 9) return true;
        var killer = info.AttemptKiller;
        info.GuardPower = 9;
        angry = true;
        MyState.SetCountType(CountTypes.Frust);
        After(() =>
        {
            RoleView.SendIfChanged(Player, Player, RoleTypes.Impostor);
            Player.ResetKillCooldown();
            Player.SyncSettings();
            Utils.AllPlayerKillFlash();
            if (killer != null && killer.IsAlive()) CustomRoleManager.OnCheckMurder(Player, killer, Player, killer, true, true, 10, CustomDeathReason.Counter);
            Utils.NotifyRoles(SpecifySeer: Player);
        }, 0.1f, "Frust.Counter", LateTaskUntil.Death);
        After(() => Player.SetKillCooldown(OptionKillCooldown.GetFloat(), ForceProtect: true), 0.4f, "Frust.KillCooldown", LateTaskUntil.Death);
        return true;
    }

    static bool BlockTaskWin() => (FoxCrewTaskFin)OptionCrewTaskWin.GetValue() is FoxCrewTaskFin.FoxCrewTaskFin_NoGameEnd
        && Main.AllAlivePlayerControls.Any(pc => pc.GetRoleClass() is Frust);
    // 怒ったフラストの勝ち (人数で決まる)。怒っていないフラストも生きていれば一緒に勝つ
    static void AddWinners()
    {
        foreach (var pc in Main.AllPlayerControls)
            if (pc.GetRoleClass() is Frust frust && (frust.angry || pc.IsAlive())) CustomWinnerHolder.WinnerIds.Add(pc.PlayerId);
    }
    // 怒っていないフラストは、試合が終わった時に生きていれば勝ちを奪う
    static bool CheckSurvivorWin(ref GameOverReason reason)
    {
        bool won = false, byTask = reason is GameOverReason.CrewmatesByTask && CustomWinnerHolder.WinnerTeam is CustomWinner.Crewmate;
        foreach (var pc in Main.AllAlivePlayerControls)
        {
            if (pc.GetRoleClass() is not Frust { angry: false }) continue;
            if (byTask)
            {
                var rule = (FoxCrewTaskFin)OptionCrewTaskWin.GetValue();
                if (rule is FoxCrewTaskFin.FoxCrewTaskFin_Addwin)
                {
                    CustomWinnerHolder.AdditionalWinnerRoles.Add(CustomRoles.Frust);
                    CustomWinnerHolder.WinnerIds.Add(pc.PlayerId);
                    continue;
                }
                if (rule is not FoxCrewTaskFin.FoxCrewTaskFin_MyWin) continue;
            }
            if (CustomWinnerHolder.WinnerTeam is CustomWinner.Frust) CustomWinnerHolder.WinnerIds.Add(pc.PlayerId);
            else if (!CustomWinnerHolder.ResetAndSetAndChWinner(CustomWinner.Frust, pc.PlayerId)) continue;
            CustomWinnerHolder.NeutralWinnerIds.Add(pc.PlayerId);
            won = true;
        }
        if (won) reason = GameOverReason.ImpostorsByKill;
        return won;
    }
    public override string GetLowerText(PlayerControl seer, PlayerControl seen = null, bool isForMeeting = false, bool isForHud = false)
    {
        seen ??= seer;
        if (!Is(seer) || !Is(seen) || isForMeeting || !Player.IsAlive()) return "";
        var text = Utils.ColorString(RoleInfo.RoleColor, GetString(angry ? "FrustAngry" : "FrustCalm"));
        return isForHud ? text : $"<size=60%>{text}</size>";
    }
}
