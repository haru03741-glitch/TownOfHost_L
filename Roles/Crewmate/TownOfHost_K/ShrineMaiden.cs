using AmongUs.GameOptions;
using UnityEngine;
using Hazel;
using TownOfHostL.Roles.Core;
using System;
using static TownOfHostL.Modules.SelfVoteManager;
using TownOfHostL.Roles.Core.Interfaces;
using TownOfHostL.Roles.Madmate;

namespace TownOfHostL.Roles.Crewmate;

public sealed class ShrineMaiden : PortedRole, ISelfVoter, IGavelUser
{
    public static readonly SimpleRoleInfo RoleInfo =
        SimpleRoleInfo.Create(
            typeof(ShrineMaiden),
            player => new ShrineMaiden(player),
            CustomRoles.ShrineMaiden,
            () => RoleTypes.Crewmate,
            CustomRoleTypes.Crewmate,
            (int)Options.offsetId.Hamo + 40000,
            SetupOptionItem,
            "SM",
            "#b7282e",
            introSound: () => GetIntroSound(RoleTypes.Scientist)
        );
    public ShrineMaiden(PlayerControl player)
    : base(
        RoleInfo,
        player
    )
    {
        Max = OptionMaximum.GetFloat();
        IsReport = false;
        count = 0;
        MeetingUsedcount = 0;
        cantaskcount = Optioncantaskcount.GetFloat();
        Awakened = !OptAwakening.GetBool() || cantaskcount < 1;
        Votemode = (VoteMode)OptionVoteMode.GetValue();
        onemeetingmaximum = Option1MeetingMaximum.GetFloat();
        OnikuId = byte.MaxValue;
        IsAbilityUseVote = OptionAbilityUseVote.GetBool();
    }

    private static OptionItem OptionMaximum;
    private static OptionItem OptionVoteMode;
    private static OptionItem Optioncantaskcount;
    private static OptionItem Option1MeetingMaximum;
    static OptionItem OptAwakening;
    bool Awakened;
    public float Max;
    public VoteMode Votemode;
    static OptionItem OptionAbilityUseVote; static bool IsAbilityUseVote;
    int count;
    float cantaskcount;
    float onemeetingmaximum;
    float MeetingUsedcount;
    static bool IsReport;
    static byte OnikuId;

    enum Option
    {
        TellMaximum,
        AbilityVotemode, AbilityUseVote,
    }
    public enum VoteMode
    {
        NomalVote,
        SelfVote,
    }

    private static void SetupOptionItem()
    {
        OptionMaximum = IntegerOptionItem.Create(RoleInfo, Option.TellMaximum, new(1, 99, 1), 1, false)
            .SetValueFormat(OptionFormat.Times);
        OptionVoteMode = StringOptionItem.Create(RoleInfo, Option.AbilityVotemode, EnumHelper.GetAllNames<AbilityVoteMode>(), 1, false);
        OptionAbilityUseVote = BooleanOptionItem.Create(RoleInfo, Option.AbilityUseVote, false, false);
        Optioncantaskcount = IntegerOptionItem.Create(RoleInfo, GeneralOption.cantaskcount, new(0, 99, 1), 5, false);
        Option1MeetingMaximum = IntegerOptionItem.Create(RoleInfo, GeneralOption.MeetingMaxTime, new(0, 99, 1), 0, false)
            .SetValueFormat(OptionFormat.Times);
        OptAwakening = BooleanOptionItem.Create(RoleInfo, GeneralOption.AbilityAwakening, false, false);
        SaruWarningOption.AddTo(RoleInfo);
    }
    public override void OnReportDeadBody(PlayerControl _, NetworkedPlayerInfo target)
    {
        if (target == null)
        {
            IsReport = false;
        }
        else
        {
            IsReport = true;
            OnikuId = target.PlayerId;
        }
    }
    public override void AfterMeetingTasks()
    {
        IsReport = false;
        OnikuId = byte.MaxValue;
    }
    public override void OnStartMeeting() => MeetingUsedcount = 0;
    public override string GetProgressText(bool comms = false) => Utils.ColorString(!MyTaskState.HasCompletedEnoughCountOfTasks((int)cantaskcount) ? Color.gray : Max <= count ? Color.gray : Color.cyan, $"({Max - count})");
    public override string GetLowerText(PlayerControl seer, PlayerControl seen = null, bool isForMeeting = false, bool isForHud = false)
    {
        seen ??= seer;
        if (IsReport && Player.IsAlive() && isForMeeting && Awakened && seer.PlayerId == seen.PlayerId && Canuseability() && Max > count && MyTaskState.HasCompletedEnoughCountOfTasks((int)cantaskcount))
        {
            var mes = $"<color={RoleInfo.RoleColorCode}>{(Votemode == VoteMode.SelfVote ? GetString("SelfVoteRoleInfoMeg") : GetString("NomalVoteRoleInfoMeg"))}</color>";
            return isForHud ? mes : $"<size=40%>{mes}</size>";
        }
        return "";
    }
    bool ISelfVoter.CanUseVoted() => Canuseability() && IsReport && MyTaskState.HasCompletedEnoughCountOfTasks((int)cantaskcount) && (MeetingUsedcount < onemeetingmaximum || onemeetingmaximum == 0) && !IsAbilityUseVote;
    GavelState IGavelUser.Gavel => new(IsReport && Awakened && Max > count && (MeetingUsedcount < onemeetingmaximum || onemeetingmaximum == 0), (int)cantaskcount, (int)Max - count, onemeetingmaximum != 0 && MeetingUsedcount >= onemeetingmaximum, IsReport ? null : GetString("GavelNeedReport"));
    public override bool CheckAnyVote(byte votedForId, PlayerControl voter)
    {
        if (!Canuseability()) return true;
        if (IsReport && Max > count && Is(voter) && MyTaskState.HasCompletedEnoughCountOfTasks((int)cantaskcount) && (MeetingUsedcount < onemeetingmaximum || onemeetingmaximum == 0))
        {
            if (Votemode == VoteMode.NomalVote)
            {
                if (Player.PlayerId == votedForId || votedForId == SkipId) return true;
                ShrineMaidenAbility(votedForId);
                return IsAbilityUseVote;
            }
            else
            {
                if (CheckSelfVoteMode(Player, votedForId, out var status))
                {
                    if (status is VoteStatus.Self)
                        Utils.SendMessage(string.Format(GetString("SkillMode"), GetString("Mode.Divied"), GetString("Vote.Divied")) + GetString("VoteSkillMode"), Player.PlayerId);
                    if (status is VoteStatus.Skip)
                        Utils.SendMessage(GetString("VoteSkillFin"), Player.PlayerId);
                    if (status is VoteStatus.Vote)
                        ShrineMaidenAbility(votedForId);
                    SetMode(Player, status is VoteStatus.Self);
                    return IsAbilityUseVote && status is VoteStatus.Vote;
                }
            }
        }
        return true;
    }
    public void ShrineMaidenAbility(byte votedForId)
    {
        var target1 = Utils.GetPlayerById(OnikuId);
        var target2 = Utils.GetPlayerById(votedForId);
        if (!target2.IsAlive()) return;
        count++;
        MeetingUsedcount++;

        Logger.Info($"Player: {Player.name},Target1: {target1.name}Target2: {target2.name}", "ShrineMaiden");
        var role1 = target1.GetTellResults(Player);
        var role2 = target2.GetTellResults(Player);
        var t1 = role1.GetCustomRoleTypes();
        var t2 = role2.GetCustomRoleTypes();
        var madmate = Options.MadTellOpt().GetCustomRoleTypes();
        if (role1 is not CustomRoles.Hyde && t1 == CustomRoleTypes.Madmate) t1 = madmate is CustomRoleTypes.Madmate ? CustomRoleTypes.Impostor : madmate;
        if (role2 is not CustomRoles.Hyde && t2 == CustomRoleTypes.Madmate) t2 = madmate is CustomRoleTypes.Madmate ? CustomRoleTypes.Impostor : madmate;

        if (t1 == t2)
        {
            Utils.SendMessage(string.Format(GetString("ShrineMaidencollect"), target1.ColoredName(), target2.ColoredName()) + (onemeetingmaximum != 0 ? string.Format(GetString("RemainingOneMeetingCount"), Math.Min(onemeetingmaximum - MeetingUsedcount, Max - count)) : string.Format(GetString("RemainingCount"), Max - count)) + (Votemode == VoteMode.SelfVote ? "\n\n" + GetString("VoteSkillFin") : ""), Player.PlayerId);
        }
        else
        {
            Utils.SendMessage(string.Format(GetString("ShrineMaidennotcollect"), target1.ColoredName(), target2.ColoredName()) + (onemeetingmaximum != 0 ? string.Format(GetString("RemainingOneMeetingCount"), Math.Min(onemeetingmaximum - MeetingUsedcount, Max - count)) : string.Format(GetString("RemainingCount"), Max - count)) + (Votemode == VoteMode.SelfVote ? "\n\n" + GetString("VoteSkillFin") : ""), Player.PlayerId);

            if (t1 == CustomRoleTypes.Impostor || t2 == CustomRoleTypes.Impostor)
            {
                if (t1 == CustomRoleTypes.Neutral || t2 == CustomRoleTypes.Neutral)
                {
                }
            }
        }
    }
    public override CustomRoles Misidentify() => Awakened ? CustomRoles.NotAssigned : CustomRoles.Crewmate;
    public override bool OnCompleteTask()
    {
        if (MyTaskState.HasCompletedEnoughCountOfTasks((int)cantaskcount)) Awakened = true;
        return true;
    }
}
