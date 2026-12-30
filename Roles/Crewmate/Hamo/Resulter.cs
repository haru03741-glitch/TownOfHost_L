using AmongUs.GameOptions;

using TownOfHostL.Modules;
using TownOfHostL.Roles.Core;
using TownOfHostL.Roles.Core.Interfaces;
using static TownOfHostL.Modules.SelfVoteManager;

namespace TownOfHostL.Roles.Crewmate;

public sealed class Resulter : PortedRole, ISelfVoter, IGavelUser
{
    public static readonly SimpleRoleInfo RoleInfo =
        SimpleRoleInfo.Create(
            typeof(Resulter),
            player => new Resulter(player),
            CustomRoles.Resulter,
            () => RoleTypes.Crewmate,
            CustomRoleTypes.Crewmate,
            (int)Options.offsetId.Hamo + 96200,
            SetupOptionItem,
            "Rst",
            "#F5A623"
        );

    public Resulter(PlayerControl player) : base(RoleInfo, player)
    {
        maxUseCount = OptionUseCount.GetInt();
        taskCountToUnlock = OptionTaskCountToUnlock.GetInt();
        taskCountToSelfAware = OptionTaskCountToSelfAware.GetInt();
        consumeOnSkip = OptionConsumeOnSkip.GetBool();

        remainingUses = maxUseCount;
        isArmedThisMeeting = false;
    }

    static OptionItem OptionUseCount;
    static OptionItem OptionTaskCountToUnlock;
    static OptionItem OptionTaskCountToSelfAware;
    static OptionItem OptionConsumeOnSkip;

    enum OptionName
    {
        ResulterUseCount,
        ResulterTaskCountToUnlock,
        ResulterTaskCountToSelfAware,
        ResulterConsumeOnSkip,
    }

    private readonly int maxUseCount;
    private readonly int taskCountToUnlock;
    private readonly int taskCountToSelfAware;
    private readonly bool consumeOnSkip;

    private int remainingUses;
    private bool isArmedThisMeeting;

    static void SetupOptionItem()
    {
        OptionUseCount = IntegerOptionItem.Create(RoleInfo, OptionName.ResulterUseCount,
            new(1, 99, 1), 3, false)
            .SetValueFormat(OptionFormat.Times);
        OptionTaskCountToUnlock = IntegerOptionItem.Create(RoleInfo, OptionName.ResulterTaskCountToUnlock,
            new(0, 255, 1), 5, false)
            .SetValueFormat(OptionFormat.Pieces);
        OptionTaskCountToSelfAware = IntegerOptionItem.Create(RoleInfo, OptionName.ResulterTaskCountToSelfAware,
            new(0, 255, 1), 3, false)
            .SetValueFormat(OptionFormat.Pieces);
        OptionConsumeOnSkip = BooleanOptionItem.Create(RoleInfo, OptionName.ResulterConsumeOnSkip, true, false);
    }

    bool ISelfVoter.CanUseVoted() => false;

    private bool CanUseAbility()
    {
        if (!Player.IsAlive() || remainingUses <= 0) return false;
        if (taskCountToSelfAware > 0 && MyTaskState.CompletedTasksCount < taskCountToSelfAware) return false;
        if (taskCountToUnlock > 0 && MyTaskState.CompletedTasksCount < taskCountToUnlock) return false;
        return true;
    }

    GavelState IGavelUser.Gavel => new(CanUseAbility() && !isArmedThisMeeting, System.Math.Max(taskCountToSelfAware, taskCountToUnlock), remainingUses, isArmedThisMeeting);
    bool IGavelUser.OnGavel(PlayerControl target) => GavelAbility.VoteSelf(this);
    public override bool CheckAnyVote(byte votedForId, PlayerControl voter)
    {
        if (!Is(voter) || !Canuseability() || !CanUseAbility()) return true;

        if (CheckSelfVoteMode(Player, votedForId, out var status))
        {
            if (status is VoteStatus.Self)
            {
                isArmedThisMeeting = true;
                Utils.SendMessage(GetString("Resulter.Ready"), Player.PlayerId);
                SetMode(Player, false);
                return false;
            }

            if (status is VoteStatus.Skip)
            {
                isArmedThisMeeting = false;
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

    public override void OnExileWrapUp(NetworkedPlayerInfo exiled, ref bool DecidedWinner)
    {
        if (!isArmedThisMeeting) return;
        isArmedThisMeeting = false;

        if (exiled is null || exiled.PlayerId == byte.MaxValue)
        {
            if (consumeOnSkip) remainingUses--;
            return;
        }

        remainingUses--;

        var roleName = Utils.GetRoleName(exiled.GetCustomRole());
        Utils.SendMessage(string.Format(GetString("Resulter.RevealResult"), exiled.PlayerName, roleName));

        Utils.AddGameLog("Resulter",
            string.Format(GetString("Resulter.LogReveal"), Player.ColoredName(), exiled.PlayerName, roleName));
    }

    public override string GetLowerText(PlayerControl seer, PlayerControl seen = null, bool isForMeeting = false, bool isForHud = false)
    {
        seen ??= seer;
        if (!isForMeeting || !Is(seer) || seer.PlayerId != seen.PlayerId || !Player.IsAlive()) return "";

        if (taskCountToSelfAware > 0 && MyTaskState.CompletedTasksCount < taskCountToSelfAware) return "";

        var prefix = isForHud ? "" : "<size=60%>";
        var c = RoleInfo.RoleColorCode;

        if (!CanUseAbility() && remainingUses <= 0)
            return $"{prefix}<color={c}>{GetString("Resulter.NoUses")}</color>";

        if (taskCountToUnlock > 0 && MyTaskState.CompletedTasksCount < taskCountToUnlock)
            return $"{prefix}<color={c}>{GetString("Resulter.Locked")}</color>";

        var stateText = isArmedThisMeeting ? GetString("Resulter.Ready") : GetString("Resulter.HowTo");
        return $"{prefix}<color={c}>{string.Format(GetString("Resulter.Uses"), stateText, remainingUses)}</color>";
    }

}
