using AmongUs.GameOptions;

using TownOfHostL.Patches;
using TownOfHostL.Modules;
using TownOfHostL.Roles.Core;
using TownOfHostL.Roles.Core.Interfaces;
using static TownOfHostL.Modules.SelfVoteManager;
using static TownOfHostL.Translator;

namespace TownOfHostL.Roles.Crewmate;

public sealed class Repeater : RoleBase, ISelfVoter, IGavelUser
{
    // 役職の元: TownOfHost-hamo
    public static readonly SimpleRoleInfo RoleInfo =
        SimpleRoleInfo.Create(
            typeof(Repeater),
            player => new Repeater(player),
            CustomRoles.Repeater,
            () => RoleTypes.Crewmate,
            CustomRoleTypes.Crewmate,
            (int)Options.offsetId.Hamo + 96600,
            SetupOptionItem,
            "Rpt",
            "#8CFF19"
        );

    public Repeater(PlayerControl player) : base(RoleInfo, player)
    {
        taskCountToUnlock = OptionTaskCountToUnlock.GetInt();
        maxUseCount = OptionUseCount.GetInt();
        extendMeetingSeconds = OptionExtendSeconds.GetInt();
        revealJudgement = OptionRevealJudgement.GetBool();

        remainingUses = maxUseCount;
        isArmedThisMeeting = false;
    }

    static OptionItem OptionTaskCountToUnlock;
    static OptionItem OptionUseCount;
    static OptionItem OptionExtendSeconds;
    static OptionItem OptionRevealJudgement;

    enum OptionName
    {
        RepeaterTaskCountToUnlock,
        RepeaterUseCount,
        RepeaterExtendSeconds,
        RepeaterRevealJudgement,
    }

    private readonly int taskCountToUnlock;
    private readonly int maxUseCount;
    private readonly int extendMeetingSeconds;
    private readonly bool revealJudgement;

    private int remainingUses;
    private bool isArmedThisMeeting;

    static void SetupOptionItem()
    {
        OptionTaskCountToUnlock = IntegerOptionItem.Create(RoleInfo, OptionName.RepeaterTaskCountToUnlock,
            new(0, 255, 1), 5, false)
            .SetValueFormat(OptionFormat.Pieces);
        OptionUseCount = IntegerOptionItem.Create(RoleInfo, OptionName.RepeaterUseCount,
            new(1, 100, 1), 1, false)
            .SetValueFormat(OptionFormat.Times);
        OptionExtendSeconds = IntegerOptionItem.Create(RoleInfo, OptionName.RepeaterExtendSeconds,
            new(10, 300, 5), 30, false)
            .SetValueFormat(OptionFormat.Seconds);
        OptionRevealJudgement = BooleanOptionItem.Create(RoleInfo, OptionName.RepeaterRevealJudgement, true, false);
    }

    private bool CanUseAbility()
        => Player.IsAlive() && remainingUses > 0
        && MyTaskState.HasCompletedEnoughCountOfTasks(taskCountToUnlock);

    GavelState IGavelUser.Gavel => new(CanUseAbility() && !isArmedThisMeeting, taskCountToUnlock, isArmedThisMeeting ? 1 : remainingUses, isArmedThisMeeting);
    bool IGavelUser.OnGavel(PlayerControl target) => GavelAbility.VoteSelf(this);
    public override bool CheckAnyVote(byte votedForId, PlayerControl voter)
    {
        if (!Is(voter) || !Canuseability() || !CanUseAbility()) return true;

        if (CheckSelfVoteMode(Player, votedForId, out var status))
        {
            if (status is VoteStatus.Self && isArmedThisMeeting)
            {
                SetMode(Player, false);
                return false;
            }
            if (status is VoteStatus.Self)
            {
                isArmedThisMeeting = true;
                remainingUses--;
                Utils.SendMessage(GetString("Repeater.Armed"), Player.PlayerId);

                if (revealJudgement)
                {
                    Utils.SendMessage(string.Format(GetString("Repeater.JudgementRevealed"), Player.ColoredName()));
                }

                Utils.AddGameLog("Repeater",
                    string.Format(GetString("RepeaterActivateLog"), Player.ColoredName()));

                SetMode(Player, false);
                return false;
            }
        }

        return true;
    }

    public override void OnStartMeeting()
    {
        isArmedThisMeeting = false;
    }

    public override bool VotingResults(ref NetworkedPlayerInfo Exiled, ref bool IsTie, System.Collections.Generic.Dictionary<byte, int> vote, byte[] mostVotedPlayers, bool ClearAndExile)
    {
        if (!isArmedThisMeeting) return false;

        Exiled = null;
        IsTie = false;

        Utils.SendMessage(GetString("Repeater.ForceSkip"));

        Utils.AddGameLog("Repeater",
            string.Format(GetString("RepeaterForceSkipLog"), Player.ColoredName()));

        _ = After(() =>
        {
            var state = PlayerState.GetByPlayerId(Player.PlayerId);
            var buttonsBefore = state?.NumberOfRemainingButtons ?? -1;

            ReportDeadBodyPatch.ExReportDeadBody(Player, null, false);

            if (state != null && buttonsBefore >= 0)
            {
                state.NumberOfRemainingButtons = buttonsBefore;
            }
        }, (float)extendMeetingSeconds, "Repeater.ReOpenMeeting", LateTaskUntil.Death);

        return true;
    }

    public override string GetLowerText(PlayerControl seer, PlayerControl seen = null, bool isForMeeting = false, bool isForHud = false)
    {
        seen ??= seer;
        if (!isForMeeting || !Is(seer) || seer.PlayerId != seen.PlayerId || !Player.IsAlive() || !TownOfHostL.Modules.SelfVoteManager.Canuseability()) return "";

        var prefix = isForHud ? "" : "<size=60%>";
        var c = RoleInfo.RoleColorCode;

        if (!CanUseAbility() && remainingUses <= 0)
            return $"{prefix}<color={c}>{GetString("RepeaterLowerNoUses")}</color>";

        if (!MyTaskState.HasCompletedEnoughCountOfTasks(taskCountToUnlock))
            return $"{prefix}<color={c}>{GetString("RepeaterLowerLocked")}</color>";

        var stateText = GetString(isArmedThisMeeting ? "RepeaterLowerArmed" : "RepeaterLowerSelfVote");
        return $"{prefix}<color={c}>{string.Format(GetString("RepeaterLowerUses"), stateText, remainingUses)}</color>";
    }

}
