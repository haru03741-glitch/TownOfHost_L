using AmongUs.GameOptions;

using TownOfHostL.Roles.Core;
using Hazel;
using TownOfHostL.Roles.Core.Interfaces;

namespace TownOfHostL.Roles.Crewmate;

public sealed class Walker : PortedRole, IRoomTasker
{
    public static readonly SimpleRoleInfo RoleInfo =
        SimpleRoleInfo.Create(
            typeof(Walker),
            player => new Walker(player),
            CustomRoles.Walker,
            () => RoleTypes.Crewmate,
            CustomRoleTypes.Crewmate,
            (int)Options.offsetId.Hamo + 36800,
            SetupOptionItem,
            "wa",
            "#057a2c"
        );
    public Walker(PlayerControl player)
    : base(
        RoleInfo,
        player
    )
    {
        completeroom = 0;
    }
    enum OptionName
    {
        WalkerWalkTaskCount
    }
    int completeroom;
    public static OptionItem WalkTaskCount;
    static void SetupOptionItem()
    {
        WalkTaskCount = IntegerOptionItem.Create(RoleInfo, OptionName.WalkerWalkTaskCount, (1, 99, 1), 5, false);
        TownOfHostL.Modules.ArtStyles.AddMark(RoleInfo);
        Options.OverrideTasksData.Create(RoleInfo, RoleInfo.RoleName, tasks: (true, 1, 0, 0));
    }
    int? IRoomTasker.GetMaxTaskCount() => WalkTaskCount.GetInt();
    bool IRoomTasker.IsAssignRoomTask() => completeroom != WalkTaskCount.GetInt();
    void CheckFin()
    {
        if (MyTaskState.CompletedTasksCount < MyTaskState.AllTasksCount) return;
        Utils.AddGameLog("Task", string.Format(Translator.GetString("Taskfin"), Player.ColoredName()));
    }
    void IRoomTasker.OnComplete(int completeroom)
    {
        this.completeroom = completeroom;
        CheckFin();
        MyTaskState.Update(Player);
    }
    void IRoomTasker.ChangeRoom(PlainShipRoom TaskRoom)
    {
    }
    public override string GetLowerText(PlayerControl seer, PlayerControl seen = null, bool isForMeeting = false, bool isForHud = false)
    {
        seen ??= seer;
        if (isForMeeting || seer != seen) return "";
        return (seer.GetRoleClass() as IRoomTasker)?.GetLowerText(seer, RoleInfo.RoleColorCode) ?? "";
    }

    enum RPC_Types
    {
        ChengeRoom,
        CompleteRoom
    }
}
