using System.Collections.Generic;
using HarmonyLib;

namespace TownOfHostL
{
    public class AirShipElectricalDoors
    {
        private static ElectricalDoors Instance
            => ShipStatus.Instance.Systems[SystemTypes.Decontamination].Cast<ElectricalDoors>();

        public static void Initialize()
        {
            if (!GameMap.IsAirship) return;
            Instance.Initialize();
        }
        public static byte[] GetClosedDoors()
        {
            List<byte> DoorsArray = new();
            if (Instance.Doors == null || Instance.Doors.Count == 0) return DoorsArray.ToArray();
            for (byte i = 0; i < Instance.Doors.Count; i++)
            {
                var door = Instance.Doors[i];
                if (door != null && !door.IsOpen)
                    DoorsArray.Add(i);
            }
            return DoorsArray?.ToArray();
        }
    }
    [HarmonyPatch(typeof(ElectricalDoors), nameof(ElectricalDoors.Initialize))]
    [TownOfHostL.Core.Modes.PatchBundle(TownOfHostL.Core.Modes.PatchBundles.EveryMode)]
    class ElectricalDoorsInitializePatch
    {
        public static void Postfix(ElectricalDoors __instance)
        {
            if (!GameStates.IsInGame) return;
            var closedoors = "";
            bool isFirst = true;
            foreach (var num in AirShipElectricalDoors.GetClosedDoors())
            {
                if (isFirst)
                {
                    isFirst = false;
                    closedoors += num.ToString();
                }
                else
                    closedoors += $", {num}";
            }
            Logger.Info($"ClosedDoors:{closedoors}", "ElectricalDoors Initialize");
        }
    }
}