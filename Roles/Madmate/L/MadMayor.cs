using AmongUs.GameOptions;
using TownOfHostL.Roles.Core;

namespace TownOfHostL.Roles.Madmate;

// マッドメイヤー: 独裁政治。決めた数のタスクを終えると、自分の票が決めた数だけ増える。
public sealed class MadMayor : RoleBase
{
    public static readonly SimpleRoleInfo RoleInfo =
        SimpleRoleInfo.Create(
            typeof(MadMayor),
            player => new MadMayor(player),
            CustomRoles.MadMayor,
            () => OptionCanVent.GetBool() ? RoleTypes.Engineer : RoleTypes.Crewmate,
            CustomRoleTypes.Madmate,
            (int)Options.offsetId.MadL + 300,
            SetupOptionItem,
            "mmy",
            introSound: () => GetIntroSound(RoleTypes.Impostor),
            flags: RoleFlags.DontSelectLoyalty
        );
    public override string GetRoleKey(bool infoLong) => Madmate.TaskMadmateRoleKey(Player, infoLong);

    public MadMayor(PlayerControl player)
    : base(RoleInfo, player, () => HasTask.ForRecompute)
    {
        taskTrigger = OptionTaskTrigger.GetInt();
        additionalVotes = OptionAdditionalVotes.GetInt();
    }

    private static OptionItem OptionCanVent;
    private static OptionItem OptionTaskTrigger;
    private static OptionItem OptionAdditionalVotes;
    private static Options.OverrideTasksData Tasks;
    private enum OptionName
    {
        MadMayorTaskTrigger,
        MadMayorAdditionalVotes,
    }

    private static int taskTrigger;
    private static int additionalVotes;

    private static void SetupOptionItem()
    {
        OptionCanVent = BooleanOptionItem.Create(RoleInfo, GeneralOption.CanVent, false, false);
        OptionTaskTrigger = IntegerOptionItem.Create(RoleInfo, OptionName.MadMayorTaskTrigger, new(0, 99, 1), 6, false)
            .SetValueFormat(OptionFormat.Pieces);
        OptionAdditionalVotes = IntegerOptionItem.Create(RoleInfo, OptionName.MadMayorAdditionalVotes, new(0, 99, 1), 2, false)
            .SetValueFormat(OptionFormat.Votes);
        Tasks = Options.OverrideTasksData.Create(RoleInfo);
        Options.SetUpAddOnOptions(RoleInfo.RoleName, RoleInfo.Tab);
    }

    public override CustomRoles TellResults(PlayerControl player) => Options.MadTellOpt();

    private bool Dictating => MyTaskState.HasCompletedEnoughCountOfTasks(taskTrigger);

    public override (byte? votedForId, int? numVotes, bool doVote) ModifyVote(byte voterId, byte sourceVotedForId, bool isIntentional)
    {
        var (votedForId, numVotes, doVote) = base.ModifyVote(voterId, sourceVotedForId, isIntentional);
        if (voterId == Player.PlayerId && Dictating) numVotes = (numVotes ?? 1) + additionalVotes;
        return (votedForId, numVotes, doVote);
    }
}
