using System.Collections.Generic;
using AmongUs.GameOptions;
using UnityEngine;
using TownOfHostL.Roles.Core;
using static TownOfHostL.Modules.SelfVoteManager;
using Hazel;
using TownOfHostL.Roles.Core.Interfaces;

namespace TownOfHostL.Roles.Crewmate;

public sealed class AmateurTeller : PortedRole, IKiller, ISelfVoter, IGavelUser
{
    public static readonly SimpleRoleInfo RoleInfo =
        SimpleRoleInfo.Create(
            typeof(AmateurTeller),
            player => new AmateurTeller(player),
            CustomRoles.AmateurTeller,
            () => RoleTypes.Crewmate,
            CustomRoleTypes.Crewmate,
            (int)Options.offsetId.Hamo + 30100,
            SetupOptionItem,
            "AT",
            "#6b3ec3"
        );
    public AmateurTeller(PlayerControl player)
    : base(
        RoleInfo,
        player
    )
    {
        taskTurn = new(this, TaskTurnSettings, () => Canuseability() && maximum > count && MyTaskState.HasCompletedEnoughCountOfTasks((int)cantaskcount), id => UseTellAbility(id));
        if (taskTurn.On) SetPetAction(taskTurn.Toggle);
        Targets.Clear();
        Divination.Clear();
        count = 0;
        Use = false;
        Awakened = !OptAwakening.GetBool() || OptionCanTaskcount.GetInt() < 1;
        UseTarget = byte.MaxValue;
        Votemode = (AbilityVoteMode)OptionVoteMode.GetValue();
        Holdings.SubscribeShared(CustomRoleManager.MarkOthers, OtherArrow);
        maximum = OptionMaximum.GetInt();
        cantaskcount = OptionCanTaskcount.GetInt();
        targetcanseearrow = TargetCanseeArrow.GetBool();
        targetcanseeplayer = TargetCanseePlayer.GetBool();
        canseerole = OptionRole.GetBool();
        canusebutton = AbilityUseTurnCanButton.GetBool();
        IsAbilityUseVote = OptionAbilityUseVote.GetBool();
    }

    static OptionItem OptionMaximum;
    static OptionItem OptionVoteMode;
    static OptionItem OptionRole;
    static OptionItem OptionAbilityUseVote; static bool IsAbilityUseVote;
    static OptionItem OptionCanTaskcount;
    static OptionItem OptAwakening;
    static OptionItem TargetCanseeArrow;
    static OptionItem TargetCanseePlayer;
    static OptionItem AbilityUseTurnCanButton;
    public AbilityVoteMode Votemode;
    static bool canusebutton;
    static bool canseerole;
    static int maximum;
    static int cantaskcount;
    static bool targetcanseearrow;
    static bool targetcanseeplayer;
    int count;
    bool Awakened;
    bool Use;
    byte UseTarget;
    List<byte> Targets = new();
    Dictionary<byte, CustomRoles> Divination = new();
    static HashSet<AmateurTeller> tellers = new();

    enum Option
    {
        TellMaximum,
        AbilityVotemode,
        AbilityUseVote,
        TellRole,
        AmateurTellerTargetCanseeArrow,
        AmateurTellerCanUseAbilityTurnButton,
        AmateurTellerTargetCanseePlayer
    }

    public override void Add()
    {
        taskTurn.Add();
        tellers.Add(this);
    }
    public override void OnDestroy()
    {
        taskTurn.OnDestroy();
        tellers.Remove(this);
    }
    private static void SetupOptionItem()
    {
        OptionMaximum = IntegerOptionItem.Create(RoleInfo, Option.TellMaximum, new(1, 99, 1), 1, false)
            .SetValueFormat(OptionFormat.Times);
        OptionVoteMode = StringOptionItem.Create(RoleInfo, Option.AbilityVotemode, EnumHelper.GetAllNames<AbilityVoteMode>(), 1, false);
        OptionAbilityUseVote = BooleanOptionItem.Create(RoleInfo, Option.AbilityUseVote, false, false);
        OptionRole = BooleanOptionItem.Create(RoleInfo, Option.TellRole, true, false);
        TargetCanseePlayer = BooleanOptionItem.Create(RoleInfo, Option.AmateurTellerTargetCanseePlayer, true, false);
        TargetCanseeArrow = BooleanOptionItem.Create(RoleInfo, Option.AmateurTellerTargetCanseeArrow, true, false, TargetCanseePlayer);
        AbilityUseTurnCanButton = BooleanOptionItem.Create(RoleInfo, Option.AmateurTellerCanUseAbilityTurnButton, true, false);
        OptionCanTaskcount = IntegerOptionItem.Create(RoleInfo, GeneralOption.cantaskcount, new(0, 99, 1), 5, false);
        OptAwakening = BooleanOptionItem.Create(RoleInfo, GeneralOption.AbilityAwakening, false, false);
        SaruWarningOption.AddTo(RoleInfo);
            TaskTurnSettings = TaskTurnFortune.CreateOptions(RoleInfo);
    }
    public override bool NeedsSeenNames => true;
    public override string GetProgressText(bool comms = false) => Utils.ColorString(!MyTaskState.HasCompletedEnoughCountOfTasks((int)cantaskcount) ? Color.gray : maximum <= count ? Color.gray : Color.cyan, $"({maximum - count})");
    public override void OnReportDeadBody(PlayerControl reporter, NetworkedPlayerInfo target)
    {
        taskTurn.OnReportDeadBody();
        Use = false;
        TargetArrow.Remove(UseTarget, Player.PlayerId);
        Targets.Add(UseTarget);
        UseTarget = byte.MaxValue;
    }
    public override bool CancelReportDeadBody(PlayerControl reporter, NetworkedPlayerInfo target, ref DontReportReason reportreson)
    {
        if (UseTarget != byte.MaxValue && reporter.PlayerId == Player.PlayerId && target == null && !canusebutton)
        {
            reportreson = DontReportReason.CantUseButton;
            return true;
        }
        return false;
    }
    bool ISelfVoter.CanUseVoted() => (Canuseability() && maximum > count && MyTaskState.HasCompletedEnoughCountOfTasks((int)cantaskcount) && (!Use)) && !taskTurn.BlocksMeeting && !IsAbilityUseVote;
    GavelState IGavelUser.Gavel => new(maximum > count && !Use && !taskTurn.BlocksMeeting, cantaskcount, maximum - count, Use);
    public override bool CheckAnyVote(byte votedForId, PlayerControl voter)
    {
        if (taskTurn.BlocksMeeting) return true;
        if (!Canuseability()) return true;
        if (maximum > count && Is(voter) && MyTaskState.HasCompletedEnoughCountOfTasks((int)cantaskcount) && (!Use))
        {
            var target = Utils.GetPlayerById(votedForId);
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
        var target = Utils.GetPlayerById(votedForId);
        if (!target.IsAlive()) return;
        count++;
        Use = true;
        UseTarget = target.PlayerId;
        TargetArrow.Add(target.PlayerId, Player.PlayerId);
        Utils.SendMessage(target.PlayerId.ColoredName() + GetString("AmatruertellerTellMeg"), Player.PlayerId);
    }
    public override CustomRoles Misidentify() => Awakened ? CustomRoles.NotAssigned : CustomRoles.Crewmate;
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
    public static string OtherArrow(PlayerControl seer, PlayerControl seen, bool isForMeeting = false)
    {
        seen ??= seer;
        if (isForMeeting) return "";
        if (!targetcanseeplayer) return "";

        foreach (var tell in tellers)
        {
            if (seer.PlayerId == tell.UseTarget && seer == seen)
            {
                var ar = "";
                if (seer.GetCustomRole().GetCustomRoleTypes() is not CustomRoleTypes.Crewmate)
                {
                    if (targetcanseearrow) ar = $"\n{TargetArrow.GetArrows(seer, tell.Player.PlayerId)}";
                    return $"<color=#6b3ec3>★{ar}</color>";
                }
            }
            else if (seen.PlayerId == tell.UseTarget && seer == tell.Player)
                return "<color=#6b3ec3>★</color>";
        }
        return "";
    }
    public override string GetLowerText(PlayerControl seer, PlayerControl seen = null, bool isForMeeting = false, bool isForHud = false)
    {
        seen ??= seer;
        if (isForMeeting && Player.IsAlive() && Awakened && seer.PlayerId == seen.PlayerId && Canuseability() && maximum > count && MyTaskState.HasCompletedEnoughCountOfTasks((int)cantaskcount))
        {
            var mes = $"<color={RoleInfo.RoleColorCode}>{(Votemode == AbilityVoteMode.SelfVote ? GetString("SelfVoteRoleInfoMeg") : GetString("NomalVoteRoleInfoMeg"))}</color>";
            return isForHud ? mes : $"<size=40%>{mes}</size>";
        }
        return "";
    }
    protected override void RoleNameAsSeer(PlayerControl seen, ref bool enabled, ref Color roleColor, ref string roleText, ref bool addon)
    {
        if (!Player.IsAlive()) return;
        if (UseTarget == seen.PlayerId) return;
        if (Targets.Contains(seen.PlayerId))
        {
            addon = false;
            if (!canseerole)
            {
                enabled = true;
                switch (seen.GetCustomRole().GetCustomRoleTypes())
                {
                    case CustomRoleTypes.Crewmate:
                    case CustomRoleTypes.Madmate:
                        roleColor = Palette.CrewmateBlue;
                        roleText = GetString("Crewmate");
                        break;
                    case CustomRoleTypes.Impostor:
                        roleColor = Palette.ImpostorRed;
                        roleText = GetString("Impostor");
                        break;
                    case CustomRoleTypes.Neutral:
                        roleColor = StringHelper.CodeColor("#cccccc");
                        roleText = GetString("Neutral");
                        break;
                }
            }
            else
            {
                enabled = true;
            }
        }
    }

    public override void OnMurderPlayerAsTarget(MurderInfo info)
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
    public override void AfterMeetingTasks() => taskTurn.AfterMeetingTasks();
    public override void OnFixedUpdate(PlayerControl player) => taskTurn.OnFixedUpdate();
    public override string GetMark(PlayerControl seer, PlayerControl seen = null, bool isForMeeting = false) => taskTurn.GetMark(seer, seen ?? seer, isForMeeting);
    public override void ApplyGameOptions(IGameOptions opt) { if (taskTurn.On) opt.SetVision(false); }
}
