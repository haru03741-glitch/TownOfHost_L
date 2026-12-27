using AmongUs.GameOptions;
using TownOfHostL.Roles.Core;

namespace TownOfHostL.Roles.Crewmate;

public sealed class Staff : PortedRole
{
    public static readonly SimpleRoleInfo RoleInfo =
        SimpleRoleInfo.Create(
            typeof(Staff),
            player => new Staff(player),
            CustomRoles.Staff,
            () => CanUseVent.GetBool() ? RoleTypes.Engineer : RoleTypes.Crewmate,
            CustomRoleTypes.Crewmate,
            (int)Options.offsetId.Hamo + 35600,
            SetupOptionItem,
            "sf",
            "#00ffff"
        );
    public Staff(PlayerControl player)
    : base(
        RoleInfo,
        player,
        () => HasTask.ForRecompute
    )
    {
        EndedTaskInAlive = false;
        Awakened = !OptAwakening.GetBool() || OptAwakeningTask.GetInt() < 1;
    }

    public bool EndedTaskInAlive = false;
    /// <summary>生きている間に仕事を終えないと、クルーが勝っても勝てない</summary>
    public override bool WinsWithBaseTeam => EndedTaskInAlive;
    static OptionItem CanUseVent;
    static OptionItem OptAwakening;
    static OptionItem OptAwakeningTask;
    bool Awakened;
    private static void SetupOptionItem()
    {
        CanUseVent = BooleanOptionItem.Create(RoleInfo, GeneralOption.CanVent, true, false);
        OptAwakening = BooleanOptionItem.Create(RoleInfo, GeneralOption.TaskAwakening, false, false);
        OptAwakeningTask = IntegerOptionItem.Create(RoleInfo, GeneralOption.AwakeningTaskcount, new(1, 255, 1), 5, false, OptAwakening);
        Options.OverrideTasksData.Create(RoleInfo);
    }

    public override CustomRoles Misidentify() => Awakened ? CustomRoles.NotAssigned : (CanUseVent.GetBool() ? CustomRoles.Engineer : CustomRoles.Crewmate);
    public override bool OnCompleteTask()
    {
        if (IsTaskFinished && Player.IsAlive())
        {
            EndedTaskInAlive = true;
        }
        //これはFinの外にしないとタスク数での覚醒上手くいないゼ。
        if (MyTaskState.HasCompletedEnoughCountOfTasks(OptAwakeningTask.GetInt()))
        {
            if (Awakened == false)
                SendRoleInfoNextMeeting(Player.PlayerId);
            Awakened = true;
        }

        return true;
    }
}
