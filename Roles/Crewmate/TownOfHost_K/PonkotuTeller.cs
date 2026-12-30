using System;
using System.Collections.Generic;
using System.Linq;
using AmongUs.GameOptions;
using Hazel;
using TownOfHostL.Roles.Core;
using TownOfHostL.Roles.Core.Interfaces;
using TownOfHostL.Roles.Madmate;
using UnityEngine;
using static TownOfHostL.Modules.SelfVoteManager;

namespace TownOfHostL.Roles.Crewmate;

public sealed class PonkotuTeller : PortedRole, IKiller, ISelfVoter, IGavelUser
{
    public static readonly SimpleRoleInfo RoleInfo =
        SimpleRoleInfo.Create(
            typeof(PonkotuTeller),
            player => new PonkotuTeller(player),
            CustomRoles.PonkotuTeller,
            () => RoleTypes.Crewmate,
            CustomRoleTypes.Crewmate,
            (int)Options.offsetId.Hamo + 34000,
            SetupOptionItem,
            "po",
            "#6b3ec3",
            introSound: () => GetIntroSound(RoleTypes.Scientist)
        );
    public PonkotuTeller(PlayerControl player)
    : base(
        RoleInfo,
        player
    )
    {
        taskTurn = new(this, TaskTurnSettings, () => Canuseability() && Max > count && MyTaskState.HasCompletedEnoughCountOfTasks((int)cantaskcount), id => UseTellAbility(id));
        if (taskTurn.On) SetPetAction(taskTurn.Toggle);
        collect = Optioncollect.GetInt();
        Max = OptionMaximum.GetFloat();
        Divination.Clear();
        count = 0;
        MeetingUsedcount = 0;
        TellRole = OptionRole.GetBool();
        rolename = Optionrolename.GetBool();
        cantaskcount = Optioncantaskcount.GetFloat();
        Votemode = (AbilityVoteMode)OptionVoteMode.GetValue();
        onemeetingmaximum = Option1MeetingMaximum.GetFloat();
        Awakened = !OptAwakening.GetBool() || cantaskcount < 1;
        IsAbilityUseVote = OptionAbilityUseVote.GetBool();
        if (!OptionNonAlignFortuneTeller.GetBool())
        {
            rolename = true;
            TellRole = !FortuneTeller.OptionConfirmCamp.GetBool();
            cantaskcount = FortuneTeller.OptionForecastTaskTrigger.GetFloat();
            Votemode = (AbilityVoteMode)FortuneTeller.OptionVoteMode.GetValue();
            onemeetingmaximum = 0;
            Awakened = true;
            Max = FortuneTeller.OptionNumOfForecast.GetFloat();
            IsAbilityUseVote = false;
            spflug = 0;
        }
        GameTell = new();
    }
    static OptionItem OptionNonAlignFortuneTeller;
    private static OptionItem Optioncollect;
    private static OptionItem OptionMaximum;
    private static OptionItem OptionRole;
    private static OptionItem OptionVoteMode;
    static OptionItem OptionAbilityUseVote; static bool IsAbilityUseVote;
    private static OptionItem Optioncantaskcount;
    private static OptionItem Option1MeetingMaximum;
    private static OptionItem Optionrolename;
    private static OptionItem OptionDontChengeGame;
    static OptionItem OptAwakening;
    static OptionItem MeisFT;
    bool Awakened;
    public float collect;
    public float Max;
    public bool TellRole;
    public bool rolename;
    public AbilityVoteMode Votemode;
    int count;
    float cantaskcount;
    float onemeetingmaximum;
    float MeetingUsedcount;
    Dictionary<byte, CustomRoles> Divination = new();
    Dictionary<byte, CustomRoles> GameTell = new();

    int spflug = 0;
    enum Option
    {
        TellerCollectRect,
        TellMaximum,
        AbilityVotemode, AbilityUseVote,
        TellerCanSeeRolename,
        TellRole,
        PonkotuTellerFTOption,
        PonkotuTellerMyisFT,
        PonkotuDontChengeGame
    }

    private static void SetupOptionItem()
    {
        Optioncollect = FloatOptionItem.Create(RoleInfo, Option.TellerCollectRect, new(0f, 100f, 2f), 70f, false)
            .SetValueFormat(OptionFormat.Percent);
        OptionNonAlignFortuneTeller = BooleanOptionItem.Create(RoleInfo, Option.PonkotuTellerFTOption, true, false);
        OptionMaximum = IntegerOptionItem.Create(RoleInfo, Option.TellMaximum, new(1, 99, 1), 1, false, OptionNonAlignFortuneTeller)
            .SetValueFormat(OptionFormat.Times);
        OptionAbilityUseVote = BooleanOptionItem.Create(RoleInfo, Option.AbilityUseVote, false, false);
        OptionVoteMode = StringOptionItem.Create(RoleInfo, Option.AbilityVotemode, EnumHelper.GetAllNames<AbilityVoteMode>(), 1, false, OptionNonAlignFortuneTeller);
        Optionrolename = BooleanOptionItem.Create(RoleInfo, Option.TellerCanSeeRolename, true, false, OptionNonAlignFortuneTeller);
        OptionRole = BooleanOptionItem.Create(RoleInfo, Option.TellRole, true, false, OptionNonAlignFortuneTeller);
        Optioncantaskcount = IntegerOptionItem.Create(RoleInfo, GeneralOption.cantaskcount, new(0, 99, 1), 5, false, OptionNonAlignFortuneTeller);
        Option1MeetingMaximum = IntegerOptionItem.Create(RoleInfo, GeneralOption.MeetingMaxTime, new(0, 99, 1), 0, false, OptionNonAlignFortuneTeller)
            .SetValueFormat(OptionFormat.Times).SetZeroNotation(OptionZeroNotation.Infinity);
        OptAwakening = BooleanOptionItem.Create(RoleInfo, GeneralOption.AbilityAwakening, false, false, OptionNonAlignFortuneTeller);
        MeisFT = BooleanOptionItem.Create(RoleInfo, Option.PonkotuTellerMyisFT, false, false);
        OptionDontChengeGame = BooleanOptionItem.Create(RoleInfo, Option.PonkotuDontChengeGame, false, false);
        SaruWarningOption.AddTo(RoleInfo);
            TaskTurnSettings = TaskTurnFortune.CreateOptions(RoleInfo);
    }
    public override void OnStartMeeting() => MeetingUsedcount = 0;
    public override string GetProgressText(bool comms = false) => Utils.ColorString(!MyTaskState.HasCompletedEnoughCountOfTasks((int)cantaskcount) ? Color.gray : Max <= count ? Color.gray : Color.cyan, $"({Max - count})");
    public override string GetLowerText(PlayerControl seer, PlayerControl seen = null, bool isForMeeting = false, bool isForHud = false)
    {
        seen ??= seer;
        if (isForMeeting && Player.IsAlive() && Awakened && seer.PlayerId == seen.PlayerId && Canuseability() && Max > count && MyTaskState.HasCompletedEnoughCountOfTasks((int)cantaskcount))
        {
            var mes = $"<color={RoleInfo.RoleColorCode}>{(Votemode == AbilityVoteMode.SelfVote ? GetString("SelfVoteRoleInfoMeg") : GetString("NomalVoteRoleInfoMeg"))}</color>";
            return isForHud ? mes : $"<size=40%>{mes}</size>";
        }
        return "";
    }
    bool ISelfVoter.CanUseVoted() => (Canuseability() && Max > count && MyTaskState.HasCompletedEnoughCountOfTasks((int)cantaskcount) && (MeetingUsedcount < onemeetingmaximum || onemeetingmaximum == 0)) && !taskTurn.BlocksMeeting && !IsAbilityUseVote;

    GavelState IGavelUser.Gavel => new(Max > count && (MeetingUsedcount < onemeetingmaximum || onemeetingmaximum == 0) && !taskTurn.BlocksMeeting, (int)cantaskcount, (int)Max - count, onemeetingmaximum != 0 && MeetingUsedcount >= onemeetingmaximum);
    public override bool CheckAnyVote(byte votedForId, PlayerControl voter)
    {
        if (taskTurn.BlocksMeeting) return true;
        if (!Canuseability()) return true;
        if (Max > count && Is(voter) && MyTaskState.HasCompletedEnoughCountOfTasks((int)cantaskcount) && (MeetingUsedcount < onemeetingmaximum || onemeetingmaximum == 0))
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
        int chance = IRandom.Instance.Next(0, 101);
        var target = Utils.GetPlayerById(votedForId);
        if (!target.IsAlive()) return;
        if (target.GetRoleClass() is MadPsycho ms)
        {
            ms.Psycho(Player, 1, true);
            return;
        }
        if (GameTell.TryGetValue(votedForId, out var telledrole) && OptionDontChengeGame.GetBool())
        {
            Logger.Info($"Player: {Player.name},Target: {target.name}, count: {count}(再掲)", "PonkotuTeller");
            var lasttext = GetString("Skill.Tellerfin") + (telledrole.IsCrewmate() ? "!" : "...");
            if (MeisFT.GetBool()) Utils.SendMessage(string.Format(GetString("Skill.Teller"), target.ColoredName(), TellRole ? "<b>" + GetString($"{telledrole.Key()}").Color(Utils.GetRoleColor(telledrole)) + "</b>" : GetString($"{telledrole.GetCustomRoleTypes()}")) + lasttext + $"\n\n" + (onemeetingmaximum != 0 ? string.Format(GetString("RemainingOneMeetingCount"), Math.Min(onemeetingmaximum - MeetingUsedcount, Max - count)) : string.Format(GetString("RemainingCount"), Max - count) + (Votemode == AbilityVoteMode.SelfVote ? "\n\n" + GetString("VoteSkillFin") : "")), Player.PlayerId);
            else Utils.SendMessage(string.Format(GetString("Skill.Teller"), target.ColoredName(), TellRole ? "<b>" + GetString($"{telledrole.Key()}").Color(Utils.GetRoleColor(telledrole)) + "</b>" : GetString($"{telledrole.GetCustomRoleTypes()}")) + $"..?" + $"\n\n" + (onemeetingmaximum != 0 ? string.Format(GetString("RemainingOneMeetingCount"), Math.Min(onemeetingmaximum - MeetingUsedcount, Max - count)) : string.Format(GetString("RemainingCount"), Max - count) + (Votemode == AbilityVoteMode.SelfVote ? "\n\n" + GetString("VoteSkillFin") : "")), Player.PlayerId);
            return;
        }
        count++;
        MeetingUsedcount++;
        if (chance < collect && collect is not 0)
        {
            Logger.Info($"Player: {Player.name},Target: {target.name}, count: {count}(成功)", "PonkotuTeller");
            var FtR = target.GetTellResults(Player);
            var role = target.GetTellResults(null);
            GameTell.TryAdd(votedForId, role);
            var lasttext = GetString("Skill.Tellerfin") + (role.IsCrewmate() ? "!" : "...");
            if (MeisFT.GetBool()) Utils.SendMessage(string.Format(GetString("Skill.Teller"), target.ColoredName(), TellRole ? "<b>" + GetString($"{role.Key()}").Color(Utils.GetRoleColor(role)) + "</b>" : GetString($"{role.GetCustomRoleTypes()}")) + lasttext + $"\n\n" + (onemeetingmaximum != 0 ? string.Format(GetString("RemainingOneMeetingCount"), Math.Min(onemeetingmaximum - MeetingUsedcount, Max - count)) : string.Format(GetString("RemainingCount"), Max - count) + (Votemode == AbilityVoteMode.SelfVote ? "\n\n" + GetString("VoteSkillFin") : "")), Player.PlayerId);
            else Utils.SendMessage(string.Format(GetString("Skill.Teller"), target.ColoredName(), TellRole ? "<b>" + GetString($"{role.Key()}").Color(Utils.GetRoleColor(role)) + "</b>" : GetString($"{role.GetCustomRoleTypes()}")) + $"..?" + $"\n\n" + (onemeetingmaximum != 0 ? string.Format(GetString("RemainingOneMeetingCount"), Math.Min(onemeetingmaximum - MeetingUsedcount, Max - count)) : string.Format(GetString("RemainingCount"), Max - count) + (Votemode == AbilityVoteMode.SelfVote ? "\n\n" + GetString("VoteSkillFin") : "")), Player.PlayerId);

            if (0 <= spflug && !target.GetCustomRole().IsCrewmate())
                spflug++;
        }
        else
        {
            var tage = new List<PlayerControl>(Main.AllPlayerControls);
            tage.Remove(target);
            var rand = IRandom.Instance;
            var P = tage[rand.Next(0, tage.Count)];
            var role = P.GetTellResults(null);

            GameTell.TryAdd(votedForId, role);
            Logger.Info($"Player: {Player.name},Target: {target.name},changeto{P.name}, count: {count}(失敗)", "PonkotuTeller");
            var lasttext = GetString("Skill.Tellerfin") + (role.IsCrewmate() ? "!" : "...");
            if (MeisFT.GetBool()) Utils.SendMessage(string.Format(GetString("Skill.Teller"), target.ColoredName(), TellRole ? "<b>" + GetString($"{role.Key()}").Color(Utils.GetRoleColor(role)) + "</b>" : GetString($"{role.GetCustomRoleTypes()}")) + lasttext + $"\n\n" + (onemeetingmaximum != 0 ? string.Format(GetString("RemainingOneMeetingCount"), Math.Min(onemeetingmaximum - MeetingUsedcount, Max - count)) : string.Format(GetString("RemainingCount"), Max - count) + (Votemode == AbilityVoteMode.SelfVote ? "\n\n" + GetString("VoteSkillFin") : "")), Player.PlayerId);
            else Utils.SendMessage(string.Format(GetString("Skill.Teller"), target.ColoredName(), TellRole ? "<b>" + GetString($"{role.Key()}").Color(Utils.GetRoleColor(role)) + "</b>" : GetString($"{role.GetCustomRoleTypes()}")) + $"..?" + $"\n\n" + (onemeetingmaximum != 0 ? string.Format(GetString("RemainingOneMeetingCount"), Math.Min(onemeetingmaximum - MeetingUsedcount, Max - count)) : string.Format(GetString("RemainingCount"), Max - count) + (Votemode == AbilityVoteMode.SelfVote ? "\n\n" + GetString("VoteSkillFin") : "")), Player.PlayerId);

            bool Iscrewmate = target.GetCustomRole().IsCrewmate();
            if (Iscrewmate != role.IsCrewmate())
            {
            }
            spflug = -100;
        }
    }
    public override CustomRoles Misidentify() => Awakened ? (MeisFT.GetBool() ? CustomRoles.FortuneTeller : CustomRoles.NotAssigned) : CustomRoles.Crewmate;
    public override bool OnCompleteTask()
    {
        if (MyTaskState.HasCompletedEnoughCountOfTasks((int)cantaskcount))
        {
            if (Awakened == false)
                SendRoleInfoNextMeeting(Player.PlayerId);
            Awakened = true;
        }
        return true;
    }
    public override string GetSuffix(PlayerControl seer, PlayerControl seen = null, bool isForMeeting = false)
    {
        seen ??= seer;
        if (Divination.TryGetValue(seen.PlayerId, out var role) && rolename)
        {
            if (TellRole) return $"<color={Utils.GetRoleColorCode(role)}>" + GetString(role.Key());
            else return GetString(role.GetCustomRoleTypes().ToString());
        }
        return "";
    }
    public override void CheckWinner(GameOverReason reason)
    {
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
