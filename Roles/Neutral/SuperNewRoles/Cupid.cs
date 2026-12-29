using System.Collections.Generic;
using System.Linq;
using AmongUs.GameOptions;
using Hazel;
using UnityEngine;
using TownOfHostL.Roles.AddOns.Common;
using TownOfHostL.Roles.Core;
using TownOfHostL.Roles.Core.Interfaces;
using TownOfHostL.Attributes;
using static TownOfHostL.Utils;

namespace TownOfHostL.Roles.Neutral;

public sealed class Cupid : PortedRole, IKiller, IAdditionalWinner
{
    public static readonly SimpleRoleInfo RoleInfo =
        SimpleRoleInfo.Create(
            typeof(Cupid),
            player => new Cupid(player),
            CustomRoles.Cupid,
            () => RoleTypes.Impostor,
            CustomRoleTypes.Neutral,
            (int)Options.offsetId.Hamo + 50900,
            SetupOptionItem,
            "Cu",
            "#f09199",
            true,
            introSound: () => GetIntroSound(RoleTypes.Scientist),
            assignInfo: new RoleAssignInfo(CustomRoles.Cupid, CustomRoleTypes.Neutral)
            {
                AssignCountRule = new(1, 1, 1)
            }
        );

    public Cupid(PlayerControl player)
    : base(RoleInfo, player, () => HasTask.False)
    {
        KillCooldown = OptKillCooldown.GetFloat();
        LoverChenge = ChangeRoles[OptionLoverChenge.GetValue()];
        IsKnowRole = CuLoversKnowRole.GetBool();

        target1 = byte.MaxValue;
        hasDesignated = false;
        Breakup = false;
    }

    static OptionItem OptKillCooldown;
    static float KillCooldown;
    static OptionItem OptionLoverChenge;
    public static CustomRoles LoverChenge;
    public static OptionItem CupidLoverAddwin;
    public static OptionItem CuLoversSolowin3players;
    static OptionItem CuLoversKnowRole;
    public static bool IsKnowRole;

    byte target1;
    bool hasDesignated;
    bool Breakup;


    public static readonly CustomRoles[] ChangeRoles =
    {
        CustomRoles.Crewmate, CustomRoles.Jester, CustomRoles.Opportunist, CustomRoles.Madmate, CustomRoles.Monochromer
    };

    enum Option
    {
        CupidKillCooldown,
        CupidFallChenge,
        LoversRoleAddwin,
        LoverSoloWin3players,
    }

    private static void SetupOptionItem()
    {
        OptKillCooldown = FloatOptionItem.Create(RoleInfo, Option.CupidKillCooldown,
            new(0f, 60f, 0.5f), 20f, false)
            .SetValueFormat(OptionFormat.Seconds);
        SoloWinOption.Create(RoleInfo, CustomRoles.CupidLovers, () => !CupidLoverAddwin.GetBool(), defo: 13);
        var cRolesString = ChangeRoles.Select(x => x.Key()).ToArray();
        OptionLoverChenge = StringOptionItem.Create(RoleInfo, Option.CupidFallChenge, cRolesString, 4, false);
        CuLoversKnowRole = BooleanOptionItem.Create(RoleInfo, "LoversRole", false, false);
        CupidLoverAddwin = BooleanOptionItem.Create(RoleInfo, Option.LoversRoleAddwin, false, false);
        CuLoversSolowin3players = BooleanOptionItem.Create(RoleInfo, Option.LoverSoloWin3players, false, false);
    }

    public float CalculateKillCooldown() => hasDesignated ? 0f : KillCooldown;
    public bool CanUseKillButton() => Player.IsAlive() && !hasDesignated;
    public bool CanUseSabotageButton() => false;
    public bool CanUseImpostorVentButton() => false;

    public override void ApplyGameOptions(IGameOptions opt)
    {
        opt.SetVision(false);
    }
    public override bool GetTemporaryName(
        ref string name,
        ref bool NoMarker,
        bool isForMeeting,
        PlayerControl seer,
        PlayerControl seen = null)
    {
        seen ??= seer;

        if (IsCupidLoverPlayer(seer.PlayerId)
            && seen.PlayerId == Player.PlayerId)
        {
            name = $"<color={RoleInfo.RoleColorCode}>{GetString("Cupid")}</color>\n{seen.Data.PlayerName}";
            return true;
        }

        return false;
    }

    private static bool IsCupidLoverPlayer(byte playerId)
    {
        return LoverPair.Cupid.Members.Contains(playerId);
    }

    public override void OnFixedUpdate(PlayerControl player)
    {
        if (!AmongUsClient.Instance.AmHost) return;
        if (hasDesignated) return;
        if (target1 == byte.MaxValue) return;

        var t1 = GetPlayerById(target1);
        if (t1 == null || !t1.IsAlive())
        {
            target1 = byte.MaxValue;
            Utils.SendMessage(GetString("CupidTarget1Dead"), Player.PlayerId);
            Utils.NotifyRoles(SpecifySeer: Player);
        }
    }

    public void OnCheckMurderAsKiller(MurderInfo info)
    {
        var (killer, target) = info.AttemptTuple;
        info.DoKill = false;

        if (hasDesignated) return;
        if (target.PlayerId == killer.PlayerId) return;

        if (target.IsLovers()
            || target.Is(CustomRoles.Vega) || target.Is(CustomRoles.Altair)
            || target.Is(CustomRoles.Madonna))
        {
            hasDesignated = true;
            Utils.SendMessage(
                string.Format(GetString("Skill.CupidMynotcollect"),
                    target.ColoredName(),
                    GetString($"{LoverChenge.Key()}")) + GetString("VoteSkillFin"),
                killer.PlayerId);
            Utils.AddGameLog("Cupid",
                string.Format(GetString("Log.CupidFa"),
                    killer.ColoredName(),
                    target.ColoredName()));
            SendRoleInfoNextMeeting(killer.PlayerId);
            killer.RpcChangeRole(LoverChenge);
            Utils.NotifyRoles();
            return;
        }

        if (target1 == byte.MaxValue)
        {
            target1 = target.PlayerId;
            killer.ResetKillCooldown();
            killer.SetKillCooldown();
            Utils.SendMessage(
                string.Format(GetString("CupidTarget1Set"),
                    target.ColoredName()),
                killer.PlayerId);
            Utils.NotifyRoles(SpecifySeer: Player);
            return;
        }

        if (target.PlayerId == target1) return;

        hasDesignated = true;

        var t1 = GetPlayerById(target1);
        var t2 = target;

        if (t1 != null && t2 != null)
        {
            t1.RpcChangeRole(CustomRoles.CupidLovers);
            t2.RpcChangeRole(CustomRoles.CupidLovers);

            Utils.SendMessage(
                string.Format(GetString("Skill.CupidMyCollect"),
                    string.Format(GetString("Cupid.Pair"), t1.ColoredName(), t2.ColoredName()))
                + GetString("VoteSkillFin"),
                killer.PlayerId);
            Utils.SendMessage(
                string.Format(GetString("Skill.CupidCollect"),
                    killer.ColoredName()),
                t1.PlayerId);
            Utils.SendMessage(
                string.Format(GetString("Skill.CupidCollect"),
                    killer.ColoredName()),
                t2.PlayerId);

            Utils.AddGameLog("Cupid",
                string.Format(GetString("Log.CupidCo"),
                    killer.ColoredName(),
                    t1.ColoredName() + "&" + t2.ColoredName()));

            t1.RpcProtectedMurderPlayer();
            t2.RpcProtectedMurderPlayer();
        }

        Utils.NotifyRoles();
    }

    public bool CheckWin(ref CustomRoles winnerRole)
    {
        if (LoverPair.Cupid.Members.Count == 0) return false;
        return CustomWinnerHolder.WinnerTeam == (CustomWinner)CustomRoles.CupidLovers
            || CustomWinnerHolder.AdditionalWinnerRoles.Contains(CustomRoles.CupidLovers);
    }

    public override void AfterMeetingTasks()
    {
        if (Player.Is(CustomRoles.CupidLovers))
        {
            Breakup = true;
        }
        else if (Player.IsAlive() && !Player.Is(CustomRoles.CupidLovers) && Breakup)
        {
            Utils.SendMessage(
                string.Format(GetString("Skill.MadoonnaHAMETU"), GetString($"{LoverChenge.Key()}")),
                Player.PlayerId);
            Breakup = false;
            SendRoleInfoNextMeeting(Player.PlayerId);
            Player.RpcChangeRole(LoverChenge);
        }

    }

    public override string GetProgressText(bool comms = false)
    {
        if (hasDesignated) return "";
        return target1 != byte.MaxValue
            ? $"<color={RoleInfo.RoleColorCode}>(1/2)</color>"
            : $"<color={RoleInfo.RoleColorCode}>(0/2)</color>";
    }

    public override string GetLowerText(PlayerControl seer, PlayerControl seen = null,
        bool isForMeeting = false, bool isForHud = false)
    {
        seen ??= seer;
        if (!Is(seer) || seer.PlayerId != seen.PlayerId || isForMeeting || !Player.IsAlive()) return "";
        if (hasDesignated) return "";
        return target1 == byte.MaxValue
            ? $"{(isForHud ? "" : "<size=60%>")}<color={RoleInfo.RoleColorCode}>{GetString("Cupid.PickFirst")}</color>"
            : $"{(isForHud ? "" : "<size=60%>")}<color={RoleInfo.RoleColorCode}>{GetString("Cupid.PickSecond")}</color>";
    }

    private static string GetString(string key) => Translator.GetString(key);

}
