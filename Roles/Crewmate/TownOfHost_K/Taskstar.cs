using UnityEngine;
using AmongUs.GameOptions;

using TownOfHostL.Roles.Core;

namespace TownOfHostL.Roles.Crewmate;

public sealed class TaskStar : PortedRole
{
    public static readonly SimpleRoleInfo RoleInfo =
        SimpleRoleInfo.Create(
            typeof(TaskStar),
            player => new TaskStar(player),
            CustomRoles.TaskStar,
            () => RoleTypes.Crewmate,
            CustomRoleTypes.Crewmate,
            (int)Options.offsetId.Hamo + 35900,
            SetupOptionItem,
            "ts",
            "#FFD700"
        );
    public TaskStar(PlayerControl player)
    : base(
        RoleInfo,
        player
    )
    { }
    private static void SetupOptionItem()
    {
        Options.OverrideTasksData.Create(RoleInfo);
    }
    protected override void RoleNameAsSeen(PlayerControl seen, ref bool enabled, ref Color roleColor, ref string roleText, ref bool addon)
    {
        addon = false;
        if (IsTaskFinished)
            enabled = true;
    }
    public override bool OnCompleteTask()
    {
        if (IsTaskFinished)
        {
            //Player.MarkDirtySettings();
            Utils.NotifyRoles(ForceLoop: true);
        }

        return true;
    }
}
