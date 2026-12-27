using System.Collections.Generic;
using AmongUs.GameOptions;
using Hazel;
using Rewired;
using TownOfHostL.Patches;
using TownOfHostL.Roles.Core;
using TownOfHostL.Roles.Core.Interfaces;
using TownOfHostL.Roles.Crewmate;
using TownOfHostL.Roles.Vanilla;
using UnityEngine;

namespace TownOfHostL.Roles.Madmate;
public sealed class JekyllandHydeRole : PortedRole
{
    public static readonly SimpleRoleInfo RoleInfo =
        SimpleRoleInfo.Create(
            typeof(JekyllandHydeRole),
            player => new JekyllandHydeRole(player),
            CustomRoles.JekyllandHyde,
            () => RoleTypes.Crewmate,
            CustomRoleTypes.Crewmate,
            (int)Options.offsetId.Hamo + 34800,
            SetupOptionItem,
            "jah",
            "#ffffff",
            introSound: () => GetIntroSound(RoleTypes.Shapeshifter)
        );

    public JekyllandHydeRole(PlayerControl player)
        : base(RoleInfo, player, () => HasTask.ForRecompute)
    {
        UsedKusuriId.Clear();
    }
    public override void Add()
    {
        if (!AmongUsClient.Instance.AmHost) return;
        After(() =>
        {
            int rnd = Random.Range(0, 2);
            if (rnd == 0)
            {
                Player.RpcChangeRole(CustomRoles.Jekyll);
            }
            else
            {
                Player.RpcChangeRole(CustomRoles.Hyde);
            }
        }, 0.2f, "");
    }
    public static OptionItem OptionAmmo;
    public static OptionItem OptionImpVision;
    public static OptionItem OptionKillCool;
    public static OptionItem OptionCanVent;
    public static OptionItem OptionCanVentMove;

    public static List<byte> UsedKusuriId = new();
    static void SetupOptionItem()
    {
        ObjectOptionitem.Create(RoleInfo, "JekyllSetting", true, null).SetColor(Jekyll.RoleInfo.RoleColor);

        Options.OverrideTasksData.Create(RoleInfo, RoleInfo.RoleName, tasks: (true, 2, 2, 2));

        ObjectOptionitem.Create(RoleInfo, "HydeSetting", true, null).SetColor(Hyde.RoleInfo.RoleColor);

        OptionAmmo = IntegerOptionItem.Create(RoleInfo, OptionName.WolfBoyShotLimit, new(1, 15, 1), 1, false)
            .SetValueFormat(OptionFormat.Times);

        OptionKillCool = FloatOptionItem.Create(RoleInfo, GeneralOption.KillCooldown, OptionBaseCoolTime, 30f, false)
            .SetValueFormat(OptionFormat.Seconds);

        OptionImpVision = BooleanOptionItem.Create(RoleInfo, GeneralOption.ImpostorVision, false, false);

        OptionCanVent = BooleanOptionItem.Create(RoleInfo, GeneralOption.CanVent, false, false);
        OptionCanVentMove = BooleanOptionItem.Create(RoleInfo, OptionName.MadmateCanMovedByVent, false, false, OptionCanVent);

        JekyllForm.HideRoleOptions(CustomRoles.Jekyll);
        JekyllForm.HideRoleOptions(CustomRoles.Hyde);
        JekyllForm.HideRoleOptions(CustomRoles.HydeImp);
    }

    enum OptionName
    {
        WolfBoyShotLimit,
        MadmateCanMovedByVent
    }
}

public sealed class Jekyll : PortedRole
{
    public static readonly SimpleRoleInfo RoleInfo =
        SimpleRoleInfo.Create(
            typeof(Jekyll),
            player => new Jekyll(player),
            CustomRoles.Jekyll,
            () => RoleTypes.Crewmate,
            CustomRoleTypes.Crewmate,
            (int)Options.offsetId.Hamo + 34900,
            SetupOptionItem,
            "jkl",
            "#8cffff",
            assignInfo: new RoleAssignInfo(CustomRoles.Jekyll, CustomRoleTypes.Crewmate)
            {
                IsInitiallyAssignableCallBack = () => false
            }
        );

    public Jekyll(PlayerControl player)
        : base(RoleInfo, player, () => HasTask.ForRecompute)
    {
        CanChangeHyde = false;
        SetPetAction(OnPetAction);
    }
    bool skipSwapForThisMeeting;
    bool CanChangeHyde = false;
    static void SetupOptionItem()
    {
        JekyllForm.HideRoleOptions(CustomRoles.Jekyll);
    }
    public override void Add()
    {
        SetPetAction(OnPetAction);
    }
    public override void OnStartMeeting()
    {
        skipSwapForThisMeeting = JekyllForm.IsSpecialMeetingNoSwap();
    }
    public override void AfterMeetingTasks()
    {
        if (!AmongUsClient.Instance.AmHost || !Player.IsAlive()) return;
        if (skipSwapForThisMeeting)
        {
            skipSwapForThisMeeting = false;
            return;
        }
        skipSwapForThisMeeting = false;
        Player.RpcChangeRole(CustomRoles.Hyde);
    }
    void OnPetAction()
    {
        if (!IsTaskFinished || JekyllandHydeRole.UsedKusuriId.Contains(Player.PlayerId)) return;
        JekyllandHydeRole.UsedKusuriId.Add(Player.PlayerId);
        Player.RpcChangeRole(CustomRoles.Hyde);
    }
    public override bool OnCompleteTask()
    {
        if (IsTaskFinished)
        {
            CanChangeHyde = true;
        }
        return true;
    }

}

public sealed class Hyde : PortedRole, IKiller
{
    public static readonly SimpleRoleInfo RoleInfo =
        SimpleRoleInfo.Create(
            typeof(Hyde),
            player => new Hyde(player),
            CustomRoles.Hyde,
            () => RoleTypes.Impostor,
            CustomRoleTypes.Madmate,
            (int)Options.offsetId.Hamo + 70660,
            SetupOptionItem,
            "hyd",
            "#ff1919",
            true,
            assignInfo: new RoleAssignInfo(CustomRoles.Hyde, CustomRoleTypes.Madmate)
            {
                IsInitiallyAssignableCallBack = () => false
            },
            introSound: () => GetIntroSound(RoleTypes.Impostor)
        );

    public Hyde(PlayerControl player)
        : base(RoleInfo, player, () => HasTask.ForRecompute)
    {
        KillCooldown = JekyllandHydeRole.OptionKillCool.GetFloat();
        CanVent = JekyllandHydeRole.OptionCanVent.GetBool();
        CanMove = JekyllandHydeRole.OptionCanVentMove.GetBool();
        KillCount = JekyllandHydeRole.OptionAmmo.GetInt();
    }
    public override void ApplyGameOptions(IGameOptions opt) => opt.SetVision(JekyllandHydeRole.OptionImpVision.GetBool());
    bool skipSwapForThisMeeting;
    static float KillCooldown;
    static bool CanVent;
    static bool CanMove;
    int KillCount;
    public float CalculateKillCooldown() => KillCooldown;
    public bool CanUseSabotageButton() => false;
    public bool CanUseImpostorVentButton() => CanVent;
    public override bool CanVentMoving(PlayerPhysics physics, int ventId) => CanMove;
    bool IKiller.CanUseKillButton() => CanUseKillButton();

    static void SetupOptionItem()
    {
        JekyllForm.HideRoleOptions(CustomRoles.Hyde);
    }

    public override void OnStartMeeting()
    {
        skipSwapForThisMeeting = JekyllForm.IsSpecialMeetingNoSwap();
    }

    public override void AfterMeetingTasks()
    {
        if (!AmongUsClient.Instance.AmHost || !Player.IsAlive()) return;
        if (skipSwapForThisMeeting)
        {
            skipSwapForThisMeeting = false;
            return;
        }
        skipSwapForThisMeeting = false;
        Player.RpcChangeRole(CustomRoles.Jekyll);
    }
    bool CanUseKillButton() => KillCount > 0;
    public void OnCheckMurderAsKiller(MurderInfo info)
    {
        if (CanUseKillButton())
        {
            info.DoKill = false;
            return;
        }
        --KillCount;
        var (killer, target) = info.AttemptTuple;
        if (target.Is(CustomRoleTypes.Impostor))
        {
            Player.RpcChangeRole(CustomRoles.HydeImp);
        }
    }
    public override string GetProgressText(bool comms = false) => Utils.ColorString(CanUseKillButton() ? Color.yellow : Color.gray, $"({KillCount})");

}

public sealed class HydeImp : PortedRole, IKiller
{
    public static readonly SimpleRoleInfo RoleInfo =
        SimpleRoleInfo.Create(
            typeof(HydeImp),
            player => new HydeImp(player),
            CustomRoles.HydeImp,
            () => RoleTypes.Impostor,
            CustomRoleTypes.Impostor,
            (int)Options.offsetId.Hamo + 70670,
            SetupOptionItem,
            "hyd",
            "#ff1919",
            assignInfo: new RoleAssignInfo(CustomRoles.HydeImp, CustomRoleTypes.Impostor)
            {
                IsInitiallyAssignableCallBack = () => false
            },
            introSound: () => GetIntroSound(RoleTypes.Impostor)
        );

    public HydeImp(PlayerControl player)
        : base(RoleInfo, player, () => HasTask.ForRecompute)
    {
        KillCooldown = JekyllandHydeRole.OptionKillCool.GetFloat();
    }
    static float KillCooldown;
    public float CalculateKillCooldown() => KillCooldown;
    public bool CanUseSabotageButton() => true;
    public bool CanUseImpostorVentButton() => true;
    static void SetupOptionItem()
    {
        JekyllForm.HideRoleOptions(CustomRoles.HydeImp);
    }
}

/// <summary>ジキルとハイドの共通の処理</summary>
internal static class JekyllForm
{
    /// <summary>天秤・ニムロッド・暗殺の会議では姿を替えない</summary>
    internal static bool IsSpecialMeetingNoSwap()
    {
        if (Roles.Crewmate.Balancer.Id != byte.MaxValue
            || (Roles.Crewmate.Balancer.target1 != byte.MaxValue
                && Roles.Crewmate.Balancer.target2 != byte.MaxValue))
        {
            return true;
        }

        if (Roles.Crewmate.Nimrod.IsExecutionMeeting())
        {
            return true;
        }

        if (Roles.Impostor.Assassin.IsGuessing) return true;

        return false;
    }

    internal static void HideRoleOptions(CustomRoles role)
    {
        if (Options.CustomRoleSpawnChances != null &&
            Options.CustomRoleSpawnChances.TryGetValue(role, out var spawnOption))
        {
            spawnOption.SetHidden(true);
        }

        if (Options.CustomRoleCounts != null &&
            Options.CustomRoleCounts.TryGetValue(role, out var countOption))
        {
            countOption.SetHidden(true);
        }
    }
}
