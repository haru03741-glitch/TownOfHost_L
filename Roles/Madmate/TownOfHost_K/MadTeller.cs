using AmongUs.GameOptions;
using UnityEngine;
using Hazel;
using System;
using System.Linq;

using TownOfHostL.Roles.Core;
using TownOfHostL.Roles.Core.Interfaces;

using static TownOfHostL.Modules.SelfVoteManager;

namespace TownOfHostL.Roles.Madmate;

public sealed class MadTeller : PortedRole, IKiller, IKillFlashSeeable, IDeathReasonSeeable, ISelfVoter, IGavelUser
{
    public static readonly SimpleRoleInfo RoleInfo =
        SimpleRoleInfo.Create(
            typeof(MadTeller),
            player => new MadTeller(player),
            CustomRoles.MadTeller,
            () => RoleTypes.Crewmate,
            CustomRoleTypes.Madmate,
            (int)Options.offsetId.Hamo + 21100,
            SetupOptionItem,
            "Mt",
            introSound: () => GetIntroSound(RoleTypes.Scientist)
        );
    public MadTeller(PlayerControl player)
    : base(
        RoleInfo,
        player,
        () => HasTask.ForRecompute
    )
    {
        taskTurn = new(this, TaskTurnSettings, () => Canuseability() && Max > count && Check(), id => UseTellAbility(id));
        if (taskTurn.On) SetPetAction(taskTurn.Toggle);
        collect = Optioncollect.GetInt();
        Max = OptionMaximum.GetFloat();
        count = 0;
        MeetingUsedcount = 0;
        srole = OptionRole.GetBool();
        canSeeKillFlash = Options.MadmateCanSeeKillFlash.GetBool();
        canSeeDeathReason = Options.MadmateCanSeeDeathReason.GetBool();
        Votemode = (AbilityVoteMode)OptionVoteMode.GetValue();
        onemeetingmaximum = Option1MeetingMaximum.GetFloat();
        MyTaskState.NeedTaskCount = OptionTaskTrigger.GetInt();
        IsAbilityUseVote = OptionAbilityUseVote.GetBool();
    }
    private static bool canSeeKillFlash;
    private static bool canSeeDeathReason;
    private static OptionItem OptionTaskTrigger;
    private static OptionItem Optioncollect;
    private static OptionItem OptionMaximum;
    private static OptionItem OptionRole;
    private static OptionItem OptionVoteMode;
    static OptionItem OptionAbilityUseVote; static bool IsAbilityUseVote;
    private static OptionItem Option1MeetingMaximum;
    public bool? CheckKillFlash(MurderInfo info) => canSeeKillFlash;
    public bool? CheckSeeDeathReason(PlayerControl seen) => canSeeDeathReason;
    public override CustomRoles TellResults(PlayerControl player) => Options.MadTellOpt();
    public static float collect;
    public bool srole;
    public float Max;
    public AbilityVoteMode Votemode;
    int count;
    float onemeetingmaximum;
    float MeetingUsedcount;

    enum Option
    {
        TellerCollectRect,
        TellMaximum, AbilityUseVote,
        TellRole,
        AbilityVotemode
    }

    private static void SetupOptionItem()
    {
        Optioncollect = FloatOptionItem.Create(RoleInfo, Option.TellerCollectRect, new(0f, 100f, 2f), 100f, false)
            .SetValueFormat(OptionFormat.Percent);
        OptionMaximum = IntegerOptionItem.Create(RoleInfo, Option.TellMaximum, new(1, 99, 1), 1, false)
            .SetValueFormat(OptionFormat.Times);
        OptionVoteMode = StringOptionItem.Create(RoleInfo, Option.AbilityVotemode, EnumHelper.GetAllNames<AbilityVoteMode>(), 1, false);
        OptionAbilityUseVote = BooleanOptionItem.Create(RoleInfo, Option.AbilityUseVote, false, false);
        OptionRole = BooleanOptionItem.Create(RoleInfo, Option.TellRole, true, false);
        Option1MeetingMaximum = IntegerOptionItem.Create(RoleInfo, GeneralOption.MeetingMaxTime, new(0, 99, 1), 0, false)
            .SetValueFormat(OptionFormat.Times).SetZeroNotation(OptionZeroNotation.Infinity);
        OptionTaskTrigger = IntegerOptionItem.Create(RoleInfo, GeneralOption.TaskTrigger, new(0, 99, 1), 1, false).SetValueFormat(OptionFormat.Pieces);
        Options.OverrideTasksData.Create(RoleInfo);
            TaskTurnSettings = TaskTurnFortune.CreateOptions(RoleInfo);
    }
    bool Check() => MyTaskState.HasCompletedEnoughCountOfTasks(OptionTaskTrigger.GetInt());
    public override void OnStartMeeting() => MeetingUsedcount = 0;
    public override string GetProgressText(bool comms = false) => Utils.ColorString(!Check() ? Color.gray : Max <= count ? Color.gray : Color.cyan, $"({Max - count})");
    public override string GetLowerText(PlayerControl seer, PlayerControl seen = null, bool isForMeeting = false, bool isForHud = false)
    {
        seen ??= seer;
        if (isForMeeting && Player.IsAlive() && seer.PlayerId == seen.PlayerId && Canuseability() && Max > count && Check())
        {
            var mes = $"<color={RoleInfo.RoleColorCode}>{(Votemode == AbilityVoteMode.SelfVote ? GetString("SelfVoteRoleInfoMeg") : GetString("NomalVoteRoleInfoMeg"))}</color>";
            return isForHud ? mes : $"<size=40%>{mes}</size>";
        }
        return "";
    }
    bool ISelfVoter.CanUseVoted() => (Canuseability() && Max > count && Check() && (MeetingUsedcount < onemeetingmaximum || onemeetingmaximum == 0)) && !taskTurn.BlocksMeeting && !IsAbilityUseVote;

    GavelState IGavelUser.Gavel => new(Max > count && (MeetingUsedcount < onemeetingmaximum || onemeetingmaximum == 0) && !taskTurn.BlocksMeeting, OptionTaskTrigger.GetInt(), (int)Max - count, onemeetingmaximum != 0 && MeetingUsedcount >= onemeetingmaximum);
    public override bool CheckAnyVote(byte votedForId, PlayerControl voter)
    {
        if (taskTurn.BlocksMeeting) return true;
        if (!Canuseability()) return true;
        if (Max > count && Is(voter) && Check() && (MeetingUsedcount < onemeetingmaximum || onemeetingmaximum == 0))
        {
            if (Votemode == AbilityVoteMode.NomalVote)
            {
                if (Player.PlayerId == votedForId || votedForId == SkipId) return true;
                UseTellAbility(votedForId);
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
                        UseTellAbility(votedForId);
                    SetMode(Player, status is VoteStatus.Self);
                    return IsAbilityUseVote && status is VoteStatus.Vote;
                }
            }
        }
        return true;
    }
    public void UseTellAbility(byte votedForId)
    {
        int chance = IRandom.Instance.Next(1, 101);
        var target = Utils.GetPlayerById(votedForId);
        if (!target.IsAlive()) return;
        if (target.GetRoleClass() is MadPsycho ms)
        {
            ms.Psycho(Player, 1, true);
            return;
        }
        count++;
        MeetingUsedcount++;
        if (chance <= collect || collect is 100)
        {
            Logger.Info($"Player: {Player.name},Target: {target.name}, count: {count}(成功)", "MadTeller");
            var role = target.GetTellResults(Player);
            var lasttext = role.IsImpostorTeam() ? "!" : "...";
            Utils.SendMessage(string.Format(GetString("Skill.Teller"), target.ColoredName(), srole ? "<b>" + GetString($"{role.Key()}").Color(Utils.GetRoleColor(role)) + "</b>" : GetString($"{role.GetCustomRoleTypes()}")) + lasttext + $"\n\n" + (onemeetingmaximum != 0 ? string.Format(GetString("RemainingOneMeetingCount"), Math.Min(onemeetingmaximum - MeetingUsedcount, Max - count)) : string.Format(GetString("RemainingCount"), Max - count) + (Votemode == AbilityVoteMode.SelfVote ? "\n\n" + GetString("VoteSkillFin") : "")), Player.PlayerId);
        }
        else
        {
            Logger.Info($"Player: {Player.name},Target: {target.name}, count: {count}(失敗)", "MadTeller");
            Utils.SendMessage(string.Format(GetString("Skill.MadTeller"), target.ColoredName()) + "\n\n" + (onemeetingmaximum != 0 ? string.Format(GetString("RemainingOneMeetingCount"), Math.Min(onemeetingmaximum - MeetingUsedcount, Max - count)) : string.Format(GetString("RemainingCount"), Max - count) + (Votemode == AbilityVoteMode.SelfVote ? "\n\n" + GetString("VoteSkillFin") : "")), Player.PlayerId);
        }
    }
    public override bool OnCompleteTask()
    {
        if (Check())
        {
            Player.MarkDirtySettings();
        }

        return true;
    }
    static TaskTurnFortune.Settings TaskTurnSettings;
    readonly TaskTurnFortune taskTurn;
    public override RoleTypes? CurrentSelfRole => taskTurn.SelfRole;
    bool IKiller.CanKill => false;
    bool IKiller.IsKiller => false;
    bool IKiller.CanUseKillButton() => taskTurn.CanUseKillButton();
    float IKiller.CalculateKillCooldown() => taskTurn.Cooldown;
    bool IKiller.CanUseSabotageButton() => false;
    bool IKiller.CanUseImpostorVentButton() => false;
    public override void Add() => taskTurn.Add();
    public override void OnDestroy() => taskTurn.OnDestroy();
    public override void OnReportDeadBody(PlayerControl reporter, NetworkedPlayerInfo target) => taskTurn.OnReportDeadBody();
    public override void AfterMeetingTasks() => taskTurn.AfterMeetingTasks();
    public override void OnFixedUpdate(PlayerControl player) => taskTurn.OnFixedUpdate();
    public override string GetMark(PlayerControl seer, PlayerControl seen = null, bool isForMeeting = false) => taskTurn.GetMark(seer, seen ?? seer, isForMeeting);
    public override void ApplyGameOptions(IGameOptions opt) { if (taskTurn.On) opt.SetVision(false); }
}
