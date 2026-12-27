using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using UnityEngine;
using Hazel;
using TownOfHostL.Roles.Core;
using TownOfHostL.Roles.Crewmate;
using TownOfHostL.Roles.Neutral;

using TownOfHostL.Core.Modes;

namespace TownOfHostL
{
    [HarmonyPatch(typeof(ShipStatus), nameof(ShipStatus.FixedUpdate))]
    [PatchBundle(PatchBundles.Standard)]
    class ShipFixedUpdatePatch
    {
        public static void Postfix(ShipStatus __instance)
        {
            if (!AmongUsClient.Instance.AmHost) return;
        }
    }

    [HarmonyPatch(typeof(ShipStatus), nameof(ShipStatus.UpdateSystem), typeof(SystemTypes), typeof(PlayerControl), typeof(byte))]
    [PatchBundle(PatchBundles.Standard)]
    class ShipStatusUpdateSystemPatch
    {
        public static void Prefix(ShipStatus __instance,
            [HarmonyArgument(0)] SystemTypes systemType,
            [HarmonyArgument(1)] PlayerControl player,
            [HarmonyArgument(2)] byte amount)
        {
            if (systemType != SystemTypes.Sabotage)
                Logger.Info("SystemType: " + systemType.ToString() + ", PlayerName: " + player.GetNameWithRole() + ", amount: " + amount, "UpdateSystem");

            if (RepairSender.enabled && AmongUsClient.Instance.NetworkMode != NetworkModes.OnlineGame)
            {
                Logger.SendInGame("SystemType: " + systemType.ToString() + ", PlayerName: " + player.GetNameWithRole() + ", amount: " + amount);
            }
        }
        public static void CheckAndOpenDoorsRange(ShipStatus __instance, byte amount, byte min, byte max)
        {
            var Ids = new List<byte>();
            for (var i = min; i <= max; i++)
            {
                Ids.Add(i);
            }
            CheckAndOpenDoors(__instance, amount, Ids.ToArray());
        }
        private static void CheckAndOpenDoors(ShipStatus __instance, byte amount, params byte[] DoorIds)
        {
            if (DoorIds.Contains(amount)) foreach (var id in DoorIds)
                {
                    __instance.RpcUpdateSystem(SystemTypes.Doors, id);
                }
        }
        public static bool OnSabotage(PlayerControl player, SystemTypes systemType, byte amount)
        {
            return true;
        }
    }
    [HarmonyPatch(typeof(ShipStatus), nameof(ShipStatus.CloseDoorsOfType))]
    [PatchBundle(PatchBundles.Standard)]
    class CloseDoorsPatch
    {
        public static bool Prefix(ShipStatus __instance)
        {
            return ModeCatalog.Current.AllowsDoorSabotage && !Options.DisableSabotageDoors.GetBool() && !Modules.DoorSabotageHold.InGrace;
        }
    }
    [HarmonyPatch(typeof(ShipStatus), nameof(ShipStatus.Start))]
    [PatchBundle(PatchBundles.Standard)]
    class StartPatch
    {
        public static void Postfix()
        {
            Logger.CurrentMethod();
            Logger.Info("-----------ゲーム開始-----------", "Phase");

            Utils.CountAlivePlayers(true);
        }
    }
    [HarmonyPatch(typeof(ShipStatus), nameof(ShipStatus.StartMeeting))]
    [PatchBundle(PatchBundles.Standard)]
    class StartMeetingPatch
    {
        public static void Prefix(ShipStatus __instance, PlayerControl reporter, NetworkedPlayerInfo target)
        {
            MeetingStates.ReportTarget = target;
            MeetingStates.DeadBodies = System.Linq.Enumerable.ToArray(System.Linq.Enumerable.Where(UnityEngine.Object.FindObjectsOfType<DeadBody>(), Modules.DeadBodyState.IsPresent));
            if (AmongUsClient.Instance.AmHost) Modules.GameLog.OnMeetingStart(reporter?.Data, target);
        }
    }
    [HarmonyPatch(typeof(ShipStatus), nameof(ShipStatus.Begin))]
    [PatchBundle(PatchBundles.Standard)]
    class BeginPatch
    {
        public static void Postfix()
        {
            Logger.CurrentMethod();

        }
    }
    [HarmonyPatch(typeof(GameManager), nameof(GameManager.CheckTaskCompletion))]
    [PatchBundle(PatchBundles.Standard)]
    class CheckTaskCompletionPatch
    {
        public static bool Prefix(ref bool __result)
        {
            __result = false;
            return false;
        }
    }
    [HarmonyPatch(typeof(GameManager), nameof(GameManager.CheckEndGameViaTasks))]
    [PatchBundle(PatchBundles.Standard)]
    class CheckEndGameViaTasksPatch
    {
        public static bool Prefix(ref bool __result)
        {
            __result = false;
            return false;
        }
    }
}