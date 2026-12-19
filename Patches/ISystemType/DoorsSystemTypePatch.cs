using HarmonyLib;
using Hazel;
using System.Linq;
using TownOfHostL.Roles.Core;
using TownOfHostL.Roles.Core.Interfaces;

namespace TownOfHostL.Patches.ISystemType;

[HarmonyPatch(typeof(DoorsSystemType), nameof(DoorsSystemType.UpdateSystem))]
[TownOfHostL.Core.Modes.PatchBundle(TownOfHostL.Core.Modes.PatchBundles.Standard)]
public static class DoorsSystemTypeUpdateSystemPatch
{
    public static bool Prefix(DoorsSystemType __instance, [HarmonyArgument(0)] PlayerControl player, [HarmonyArgument(1)] MessageReader msgReader)
    {
        byte amount;
        {
            var newReader = MessageReader.Get(msgReader);
            amount = newReader.ReadByte();
            newReader.Recycle();
        }

        if (player.GetRoleClass() is ISystemTypeUpdateHook systemTypeUpdateHook && !systemTypeUpdateHook.UpdateDoorsSystem(__instance, amount))
        {
            return false;
        }
        if (AmongUsClient.Instance.AmHost && (amount & 64) != 0 && player.Is(CustomRoles.Opener)) OpenWholeRoom(amount);
        return true;
    }

    private static bool openingRoom;
    /// <summary>開けたドアと同じ部屋のドアを全部開ける (amount はドアを開ける操作の値)</summary>
    public static void OpenWholeRoom(byte amount)
    {
        if (openingRoom) return;
        int mapId = (int)GameMap.Base;
        if (AmongUsClient.Instance.NetworkMode == NetworkModes.FreePlay) mapId = AmongUsClient.Instance.TutorialMapId;
        var shipStatus = ShipStatus.Instance;

        openingRoom = true;
        try
        {
            if (mapId == 2)
            {
                //Polus
                ShipStatusUpdateSystemPatch.CheckAndOpenDoorsRange(shipStatus, amount, 71, 72);
                ShipStatusUpdateSystemPatch.CheckAndOpenDoorsRange(shipStatus, amount, 67, 68);
                ShipStatusUpdateSystemPatch.CheckAndOpenDoorsRange(shipStatus, amount, 64, 66);
                ShipStatusUpdateSystemPatch.CheckAndOpenDoorsRange(shipStatus, amount, 73, 74);
            }
            else if (mapId == 4)
            {
                //Airship
                ShipStatusUpdateSystemPatch.CheckAndOpenDoorsRange(shipStatus, amount, 64, 67);
                ShipStatusUpdateSystemPatch.CheckAndOpenDoorsRange(shipStatus, amount, 71, 73);
                ShipStatusUpdateSystemPatch.CheckAndOpenDoorsRange(shipStatus, amount, 74, 75);
                ShipStatusUpdateSystemPatch.CheckAndOpenDoorsRange(shipStatus, amount, 76, 78);
                ShipStatusUpdateSystemPatch.CheckAndOpenDoorsRange(shipStatus, amount, 68, 70);
                ShipStatusUpdateSystemPatch.CheckAndOpenDoorsRange(shipStatus, amount, 83, 84);
            }
            else if (mapId == 5)
            {
                // Fungle
                var openedDoorId = amount & DoorsSystemType.IdMask;
                var openedDoor = shipStatus.AllDoors.FirstOrDefault(door => door.Id == openedDoorId);
                if (openedDoor == null)
                {
                    Logger.Warn($"不明なドアが開けられました: {openedDoorId}", nameof(DoorsSystemTypeUpdateSystemPatch));
                }
                else
                {
                    // 同じ部屋のドアで，今から開けるドアではないものを全部開ける
                    var room = openedDoor.Room;
                    foreach (var door in shipStatus.AllDoors)
                    {
                        if (door.Id != openedDoorId && door.Room == room)
                        {
                            door.SetDoorway(true);
                        }
                    }
                }
            }
        }
        finally { openingRoom = false; }
    }
}
