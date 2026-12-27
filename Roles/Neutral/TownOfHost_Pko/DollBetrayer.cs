using System.Linq;
using AmongUs.GameOptions;
using TownOfHostL.Modules;
using TownOfHostL.Roles.Core;
using TownOfHostL.Roles.Core.Interfaces;
using TownOfHostL.Roles.Madmate;
using UnityEngine;

namespace TownOfHostL.Roles.Neutral;

/// <summary>ジャッカルの味方。タスクを全部終えるとジャッカルをキルでき、キルするとベトレイヤーになって全員を狙う</summary>
public sealed class DollBetrayer : PortedRole, IKiller, ISchrodingerCatOwner, IAdditionalWinner
{
    public static readonly SimpleRoleInfo RoleInfo =
        SimpleRoleInfo.Create(
            typeof(DollBetrayer),
            player => new DollBetrayer(player),
            CustomRoles.DollBetrayer,
            () => MadBetrayer.OptionCanVent.GetBool() ? RoleTypes.Engineer : RoleTypes.Crewmate,
            CustomRoleTypes.Neutral,
            (int)Options.offsetId.Hamo + 994700,
            SetupOptionItem,
            "dlb",
            "#00b4eb",
            true,
            introSound: () => GetIntroSound(RoleTypes.Shapeshifter),
            assignInfo: new RoleAssignInfo(CustomRoles.DollBetrayer, CustomRoleTypes.Neutral)
            {
                // ジャッカルが配られる試合だけ
                IsInitiallyAssignableCallBack = () => Jackals.Any(role => role.IsEnable())
            }
        );
    public DollBetrayer(PlayerControl player) : base(RoleInfo, player, () => HasTask.ForRecompute) { }

    static readonly CustomRoles[] Jackals =
    {
        CustomRoles.Jackal, CustomRoles.JackalAlien, CustomRoles.JackalMafia, CustomRoles.JackalWolf, CustomRoles.JackalHadouHo, CustomRoles.JackalBusker
    };
    static bool IsJackal(PlayerControl pc) => Jackals.Contains(pc.GetCustomRole());

    static OptionItem OptionRevealTaskCount;
    public static OptionItem OptionCanSeeOther;
    enum OptionName { DollBetrayerImpostorRevealTaskcount, MadBetrayerCanSeeOtherMDBetrayer }

    bool betrayed;
    bool knowsJackal;

    static void SetupOptionItem()
    {
        OptionRevealTaskCount = IntegerOptionItem.Create(RoleInfo, OptionName.DollBetrayerImpostorRevealTaskcount, new(0, 99, 1), 5, false)
            .SetZeroNotation(OptionZeroNotation.Off);
        OptionCanSeeOther = BooleanOptionItem.Create(RoleInfo, OptionName.MadBetrayerCanSeeOtherMDBetrayer, false, false);
        Options.OverrideTasksData.Create(RoleInfo);
        RoleAddAddons.Create(RoleInfo, NeutralKiller: true);
    }

    public override bool? KillsAsNeutral => betrayed;
    public SchrodingerCat.TeamType SchrodingerCatChangeTo => betrayed ? SchrodingerCat.TeamType.Betrayer : SchrodingerCat.TeamType.Jackal;
    static RoleTypes TaskRole => MadBetrayer.OptionCanVent.GetBool() ? RoleTypes.Engineer : RoleTypes.Crewmate;
    public override RoleTypes? CurrentSelfRole => IsTaskFinished || betrayed ? RoleTypes.Impostor : TaskRole;
    public override RoleTypes? AfterMeetingRole => CurrentSelfRole;
    public override bool CanClickUseVentButton => MadBetrayer.OptionCanVent.GetBool();
    public override bool CanUseAbilityButton() => MadBetrayer.OptionCanVent.GetBool() && !IsTaskFinished && !betrayed;
    public bool CanUseImpostorVentButton() => MadBetrayer.OptionCanVent.GetBool() && (IsTaskFinished || betrayed);
    public bool CanUseSabotageButton() => false;
    public bool CanUseKillButton() => Player.IsAlive() && (IsTaskFinished || betrayed);
    public float CalculateKillCooldown() => MadBetrayer.OptionKillCoolDown.GetFloat();
    public override void ApplyGameOptions(IGameOptions opt)
    {
        AURoleOptions.EngineerCooldown = 0.1f;
        AURoleOptions.EngineerInVentMaxTime = 0f;
        opt.SetVision(betrayed && MadBetrayer.OptionHasImpostorVision.GetBool());
    }

    public override bool OnCompleteTask()
    {
        if (!AmongUsClient.Instance.AmHost || !Player.IsAlive()) return true;
        int need = OptionRevealTaskCount.GetInt();
        if (!knowsJackal && need > 0 && MyTaskState.HasCompletedEnoughCountOfTasks(need))
        {
            knowsJackal = true;
            After(() => Utils.NotifyRoles(SpecifySeer: Player), 0.2f, "DollBetrayer.Reveal");
        }
        if (!IsTaskFinished) return true;
        RoleView.SendIfChanged(Player, Player, RoleTypes.Impostor);
        After(() =>
        {
            Player.SetKillCooldown(ForceProtect: true);
            Utils.NotifyRoles(SpecifySeer: Player);
        }, 0.2f, "DollBetrayer.KillCooldown", LateTaskUntil.Death);
        return true;
    }
    public void OnCheckMurderAsKiller(MurderInfo info)
    {
        if (!Is(info.AttemptKiller) || info.IsSuicide) return;
        var target = info.AttemptTarget;
        if (target.Is(CustomRoles.Betrayer) || target.GetRoleClass() is DollBetrayer { betrayed: true }) info.DoKill = false;
        else if (betrayed) return;
        else if (!IsTaskFinished || !IsJackal(target)) info.DoKill = false;
        // ジャッカルのふつうの守りは破る
        else info.KillPower = 3;
    }
    public void OnMurderPlayerAsKiller(MurderInfo info)
    {
        if (betrayed || !Is(info.AttemptKiller) || info.IsSuicide || !IsJackal(info.AttemptTarget)) return;
        betrayed = true;
        MyState.SetCountType(CountTypes.MadBetrayer);
        Utils.AddGameLog("DollBetrayer", string.Format(GetString("DollBetrayerLog"), Player.ColoredName()));
        After(() =>
        {
            Player.SyncSettings();
            Player.SetKillCooldown(ForceProtect: true);
            Utils.NotifyRoles(SpecifySeer: Player);
        }, 0.2f, "DollBetrayer.Betray", LateTaskUntil.Death);
    }
    public override void AfterMeetingTasks()
    {
        if (AmongUsClient.Instance.AmHost && betrayed && Player.IsAlive()) Player.RpcChangeRole(CustomRoles.Betrayer);
    }

    // 裏切る前はジャッカルと一緒に勝つ
    public bool CheckWin(ref CustomRoles winnerRole) => !betrayed && CustomWinnerHolder.WinnerTeam == CustomWinner.Jackal;

    public override string GetMark(PlayerControl seer, PlayerControl seen = null, bool isForMeeting = false)
    {
        seen ??= seer;
        return knowsJackal && Is(seer) && IsJackal(seen) ? "<#00b4eb>★</color>" : "";
    }
    public override string GetLowerText(PlayerControl seer, PlayerControl seen = null, bool isForMeeting = false, bool isForHud = false)
    {
        seen ??= seer;
        if (!Is(seer) || !Is(seen) || isForMeeting || !Player.IsAlive() || !IsTaskFinished || betrayed) return "";
        var text = Utils.ColorString(RoleInfo.RoleColor, GetString("DollBetrayerLowerText"));
        return isForHud ? text : $"<size=60%>{text}</size>";
    }
    public override void OverrideShowMainRoleText(ref Color roleColor, ref string roleText)
    {
        if (!betrayed) return;
        roleText = GetString("Betrayer");
        roleColor = Utils.GetRoleColor(CustomRoles.Betrayer);
    }
    public override string GetProgressText(bool comms = false) => betrayed ? Utils.ColorString(Utils.GetRoleColor(CustomRoles.Betrayer), "★") : "";
    // ジャッカルからは、ドールベトレイヤーだと分かる (裏切っても次の会議まではそのまま)
    protected override void RoleNameAsSeen(PlayerControl seer, ref bool enabled, ref Color roleColor, ref string roleText, ref bool addon)
    {
        if (seer.PlayerId == Player.PlayerId || !IsJackal(seer)) return;
        enabled = true;
        addon = false;
        roleText = GetString("DollBetrayer");
        roleColor = RoleInfo.RoleColor;
    }
}
