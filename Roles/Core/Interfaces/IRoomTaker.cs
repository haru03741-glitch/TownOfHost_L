using System.Linq;
using Hazel;
using TownOfHostL.Modules;

namespace TownOfHostL.Roles.Core.Interfaces;

public interface IRoomTasker
{
    public void AddRoomTaker(byte playerid)
    {
        if (RoomTaskAssign.AllRoomTasker.TryAdd(playerid, new(playerid)) is false)
        {
            RoomTaskAssign.AllRoomTasker[playerid] = new(playerid);
        }
    }
    public RoomTaskAssign GetMyRoomData(byte playerid)
        => RoomTaskAssign.AllRoomTasker.TryGetValue(playerid, out var data) ? data : null;

    public bool IsAssignRoomTask() => false;
    public void OnComplete(int completeroom) { }

    public void ChangeRoom(PlainShipRoom TaskPSR) { }
    public string GetLowerText(PlayerControl seer, string colorcode = "#ffffff") => GetMyRoomData(seer.PlayerId)?.GetLowerText(seer, colorcode);

    public int? GetMaxTaskCount() => null;

}
