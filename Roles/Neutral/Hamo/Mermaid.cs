using System.Linq;
using AmongUs.GameOptions;
using HarmonyLib;
using Hazel;
using TownOfHostL.Roles.Core;
using TownOfHostL.Roles.Core.Interfaces;
using UnityEngine;
using static Il2CppSystem.Threading.SemaphoreSlim;
using static TownOfHostL.Utils;
using static UnityEngine.GraphicsBuffer;

namespace TownOfHostL.Roles.Neutral;

public sealed class Mermaid : PortedRole, ILNKiller, ISchrodingerCatOwner, IAdditionalWinner
{
    public static readonly SimpleRoleInfo RoleInfo =
        SimpleRoleInfo.Create(
            typeof(Mermaid),
            player => new Mermaid(player),
            CustomRoles.Mermaid,
            () => RoleTypes.Impostor,
            CustomRoleTypes.Neutral,
            (int)Options.offsetId.Hamo + 56610,
            SetupOptionItem,
            "mer",
            "#1d7fad",
            true,
            countType: CountTypes.Crew,
            assignInfo: new RoleAssignInfo(CustomRoles.Mermaid, CustomRoleTypes.Neutral)
            {
                AssignCountRule = new(1, 1, 1)
            },
            flags: RoleFlags.NeutralKiller
        );
    public Mermaid(PlayerControl player)
    : base(
        RoleInfo,
        player
    )
    {
        KillCooldown = OptionKillCooldown.GetFloat();
        chatcount = 0;
        IsKilledImpostor = false;
        Currentmode = 1;
        cancangemode = false;
        MeetingCount = 0;
    }
    public static OptionItem OptionKillCooldown;
    public static OptionItem OptionAddWin;
    public static OptionItem OptionChangingChats;
    public static OptionItem OptionNotifyChange;
    public static OptionItem OptionLockMode;
    public static OptionItem OptionNotify;

    static int chatcount;
    static int Currentmode; //1=人魚(インポスター) 0=人間(クルーメイト)
    static bool IsKilledImpostor;
    static bool cancangemode;
    int MeetingCount;

    enum OptionName
    {
        CountKillerAddWin,
        MermaidChangingChats,
        MermaidNotifyChange,
        MermaidLockMode,
        MermaidNotify
    }
    private static float KillCooldown;
    private static void SetupOptionItem()
    {
        SoloWinOption.Create(RoleInfo, defo: 1);

        OptionKillCooldown = FloatOptionItem.Create(RoleInfo, GeneralOption.KillCooldown, new(0f, 180f, 0.5f), 40f, false)
            .SetValueFormat(OptionFormat.Seconds);
        OptionChangingChats = IntegerOptionItem.Create(RoleInfo, OptionName.MermaidChangingChats, new(1, 999, 1), 35, false)
            .SetValueFormat(OptionFormat.Times);
        OptionNotifyChange = BooleanOptionItem.Create(RoleInfo, OptionName.MermaidNotifyChange, false, false);
        OptionLockMode = BooleanOptionItem.Create(RoleInfo, OptionName.MermaidLockMode, true, false);
        OptionNotify = BooleanOptionItem.Create(RoleInfo, OptionName.MermaidNotify, true, false);
        OptionAddWin = BooleanOptionItem.Create(RoleInfo, OptionName.CountKillerAddWin, true, false);

        RoleAddAddons.Create(RoleInfo);
    }
    //にゃんこはその時の陣営にする。
    public SchrodingerCat.TeamType SchrodingerCatChangeTo => Currentmode == 1 ? SchrodingerCat.TeamType.Mad : SchrodingerCat.TeamType.Crew;
    public float CalculateKillCooldown() => KillCooldown;
    public override void Add()
    {
        KillCooldown = OptionKillCooldown.GetFloat();
    }
    public bool CanUseSabotageButton() => false;
    public bool CanUseImpostorVentButton() => false;
    public void OnMurderPlayerAsKiller(MurderInfo info)
    {
        var target = info.AppearanceTarget;
        if (target.Is(CustomRoleTypes.Impostor) && OptionLockMode.GetBool())
        {
            IsKilledImpostor = true;
        }
        else
        {
            IsKilledImpostor = false;
        }
        return;
    }

    public static void ChangeMode(PlayerControl Player)
    {
        if (!Player.IsAlive())
        {
            return;
        }
        if (IsKilledImpostor)
        {
            Currentmode = 1;
            return;
        }
        if (Currentmode == 1)
        {
            Currentmode = 0;
            if (!OptionNotifyChange.GetBool())
            {
                return;
            }
            foreach (var go in Main.AllPlayerControls.Where(pc => pc != null))
            {
                Utils.SendMessage(string.Format(GetString("MermaidChangeNotifyCrew")), go.PlayerId);
            }
            return;
        }
        if (Currentmode == 0)
        {
            Currentmode = 1;
            if (!OptionNotifyChange.GetBool())
            {
                return;
            }
            foreach (var go in Main.AllPlayerControls.Where(pc => pc != null))
            {
                Utils.SendMessage(string.Format(GetString("MermaidChangeNotifyImp")), go.PlayerId);
            }
            return;
        }
    }
    public override string GetProgressText(bool comms = false)
    {
        var progress = Utils.ColorString(Color.white, Currentmode == 1
            ? $"<color=#ff1919>{GetString("Mermaid.FormMermaid")}</color>"
            : $"<color=#8cffff>{GetString("Mermaid.FormHuman")}</color>");
        if (GameStates.IsMeeting)
            progress += Utils.ColorString(Color.white, $"{OptionChangingChats.GetInt() - chatcount})");
        return progress;
    }

    public bool CheckWin(ref CustomRoles winnerRole)
        => Currentmode == 1 && OptionAddWin.GetBool() ? CustomWinnerHolder.WinnerTeam == CustomWinner.Impostor : CustomWinnerHolder.WinnerTeam == CustomWinner.Crewmate;

    public override void AfterMeetingTasks()
    {
        if (cancangemode && !IsKilledImpostor)
        {
            ChangeMode(Player);
        }
        cancangemode = false;
    }
    public override void OnReportDeadBody(PlayerControl reporter, NetworkedPlayerInfo target)
    {
        ++MeetingCount;
        if (MeetingCount == 1 && OptionNotify.GetBool())
        {
            foreach (var go in Main.AllPlayerControls.Where(pc => pc != null))
            {
                Utils.SendMessage(string.Format(GetString("MermaidNotifyText")), go.PlayerId);
            }
        }
        if (OptionChangingChats.GetInt() - chatcount < 0)
        {
            chatcount = OptionChangingChats.GetInt();
        }
    }
    protected override void OnChat()
    {
        // インポスターをキルして姿が固まった後は変わらない
        if (IsKilledImpostor)
        {
            Currentmode = 1;
            return;
        }
        if (++chatcount < OptionChangingChats.GetInt() || cancangemode) return;
        cancangemode = true;
        chatcount = 0;
        Utils.SendMessage(GetString(Currentmode == 1 ? "MermaidChangeNotifyForMermaidCrew" : "MermaidChangeNotifyForMermaidImp"), Player.PlayerId);
    }
}
