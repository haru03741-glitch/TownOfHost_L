using TownOfHostL.Roles.Neutral;
using AmongUs.GameOptions;
using Hazel;
using TownOfHostL.Roles.Core;
using TownOfHostL.Roles.Core.Interfaces;
using UnityEngine;

namespace TownOfHostL.Roles.Madmate;

public sealed class MadBetrayer : PortedRole, IKiller, ISchrodingerCatOwner
{
    public static readonly SimpleRoleInfo RoleInfo =
        SimpleRoleInfo.Create(
            typeof(MadBetrayer),
            player => new MadBetrayer(player),
            CustomRoles.MadBetrayer,
            () => OptionCanVent.GetBool() ? RoleTypes.Engineer : RoleTypes.Crewmate,
            CustomRoleTypes.Madmate,
            (int)Options.offsetId.Hamo + 20200,
            SetupOptionItem,
            "MBet",
            "#8b2551",
            true,
            introSound: () => GetIntroSound(RoleTypes.Shapeshifter),
            assignInfo: new RoleAssignInfo(CustomRoles.MadBetrayer, CustomRoleTypes.Madmate)
            {
                AssignCountRule = new(1, 1, 1)
            },
            killingFaction: new(CountTypes.MadBetrayer, CustomWinner.MadBetrayer, 140, winnerRoles: [CustomRoles.MadBetrayer], addWinners: AddBetrayers)
        );
    public MadBetrayer(PlayerControl player)
    : base(
        RoleInfo,
        player,
        () => HasTask.ForRecompute
    )
    {
        KillCooldown = OptionKillCoolDown.GetFloat();
        ImpostorRevealTaskCount = OptionImpostorRevealTaskCount.GetInt();
        CanVent = OptionCanVent.GetBool();
        CanUseSabotage = OptionCanUseSabotage.GetBool();
        HasImpostorVision = OptionHasImpostorVision.GetBool();

        IsBetray = false;
        IsImpostorReveal = false;
    }
    static bool IsBetray;
    public override bool? KillsAsNeutral => IsBetray;
    public override bool WinsWithBaseTeam => !IsBetray;
    bool IsImpostorReveal;

    // 裏切ったドールベトレイヤーと、ベトレイヤーになった人も同じ陣営で勝つ
    static void AddBetrayers()
    {
        foreach (var pc in Main.AllPlayerControls)
            if (pc.GetCountTypes() == CountTypes.MadBetrayer) CustomWinnerHolder.WinnerIds.Add(pc.PlayerId);
    }

    public static OptionItem OptionKillCoolDown; static float KillCooldown;
    static OptionItem OptionImpostorRevealTaskCount; static int ImpostorRevealTaskCount;
    public static OptionItem OptionCanVent; static bool CanVent;
    public static OptionItem OptionCanUseSabotage; static bool CanUseSabotage;
    public static OptionItem OptionHasImpostorVision; static bool HasImpostorVision;
    enum OptionName
    {
        MadBetrayerImpostorRevealTaskcount,
    }

    static void SetupOptionItem()
    {
        SoloWinOption.Create(RoleInfo, defo: 2);
        OptionKillCoolDown = FloatOptionItem.Create(RoleInfo, GeneralOption.KillCooldown, OptionBaseCoolTime, 20f, false)
                .SetValueFormat(OptionFormat.Seconds);
        OptionImpostorRevealTaskCount = IntegerOptionItem.Create(RoleInfo, OptionName.MadBetrayerImpostorRevealTaskcount, new(0, 99, 1), 5, false)
                .SetZeroNotation(OptionZeroNotation.Off);
        OptionCanVent = BooleanOptionItem.Create(RoleInfo, GeneralOption.CanVent, true, false);
        OptionCanUseSabotage = BooleanOptionItem.Create(RoleInfo, GeneralOption.CanUseSabotage, false, false);
        OptionHasImpostorVision = BooleanOptionItem.Create(RoleInfo, GeneralOption.ImpostorVision, true, false);
        Options.OverrideTasksData.Create(RoleInfo);
        RoleAddAddons.Create(RoleInfo, MadMate: true);
    }
    public SchrodingerCat.TeamType SchrodingerCatChangeTo => SchrodingerCat.TeamType.Betrayer;

    public override void ApplyGameOptions(IGameOptions opt)
    {
        if (IsBetray)
        {
            opt.SetVision(HasImpostorVision);
        }
        else
            opt.SetVision(false);
    }
    public static bool IsMadmate() => IsBetray is false;

    public override string GetMark(PlayerControl seer, PlayerControl seen = null, bool isForMeeting = false)
    {
        if (IsImpostorReveal is false) return "";
        seen ??= seer;
        var role = seen.GetCustomRole();
        if (role.GetCustomRoleTypes() is CustomRoleTypes.Impostor || role is CustomRoles.WolfBoy or CustomRoles.Egoist)
            return "<#ff1919>★</color>";
        return "";
    }
    public override string GetLowerText(PlayerControl seer, PlayerControl seen = null, bool isForMeeting = false, bool isForHud = false)
    {
        seen ??= seer;
        if (Is(seen) is false || isForMeeting) return "";
        if (IsTaskFinished && !IsBetray)
            return $"<{RoleInfo.RoleColorCode}>{GetString("MadBetrayerLowerText")}</color>";
        return "";
    }
    public override void OverrideShowMainRoleText(ref Color roleColor, ref string roleText)
    {
        if (IsBetray) roleText = GetString("Betrayer");
    }
    public override string GetProgressText(bool comms = false) => IsBetray ? $"<{RoleInfo.RoleColorCode}>★</color>" : "";

    public override RoleTypes? AfterMeetingRole => IsTaskFinished || IsBetray ? RoleTypes.Impostor : RoleTypes.Engineer;
    bool IKiller.CanUseImpostorVentButton() => CanVent && IsTaskFinished;
    public override bool CanUseAbilityButton() => CanVent;
    bool IKiller.CanUseSabotageButton() => IsBetray && CanUseSabotage;
    float IKiller.CalculateKillCooldown() => KillCooldown;
    bool IKiller.CanUseKillButton() => IsTaskFinished || IsBetray;

    public override bool OnCompleteTask()
    {
        if (Player.IsAlive() is false) return true;
        if (IsImpostorReveal is false && MyTaskState.HasCompletedEnoughCountOfTasks(ImpostorRevealTaskCount) && ImpostorRevealTaskCount is not 0)
        {
            IsImpostorReveal = true;
            After(() => Utils.NotifyRoles(SpecifySeer: Player), 0.2f, "SetImpostorKillCool");
        }
        if (IsTaskFinished)
        {
            HasAbility = false;
            if (!AmongUsClient.Instance.AmHost) return true;
            Player.RpcSetRoleDesync(RoleTypes.Impostor, Player.GetClientId());
            After(() => Player.SetKillCooldown(ForceProtect: true), 0.2f, "SetImpostorKillCool");
        }
        return true;
    }
    void IKiller.OnCheckMurderAsKiller(MurderInfo info)
    {
        var (killer, target) = info.AppearanceTuple;
        if (IsBetray is true)
        {
            return;
        }

        if (IsTaskFinished is false || (IsBetray is false && target.GetCustomRole().IsImpostor() is false))
        {
            info.DoKill = false;
            return;
        }
        if (target.GetCustomRole().IsImpostor() && IsBetray is false)
        {
            info.KillPower = 3;
            IsBetray = true;
            MyState.SetCountType(CountTypes.MadBetrayer);
            Utils.AddGameLog("MadBetrayer", GetString("MadBetrayerLog"));

            After(() => Player.SetKillCooldown(ForceProtect: true), 0.2f, "SetImpostorKillCool");
        }
    }
}
