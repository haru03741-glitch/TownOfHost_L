using System.Collections.Generic;
using Hazel;
using HarmonyLib;

namespace TownOfHostL.Modules;

public static class PersonalDoors
{
    static readonly Dictionary<byte, HashSet<int>> closedFor = new();
    static readonly HashSet<byte> taskLocked = new();
    static bool resendPending;
    static float nextKeepAlive;
    static float nextResendAllowed;
    static float followUpAt;
    const float KeepAliveInterval = 5f;
    const float MinResendInterval = 0.2f;
    const float FollowUpDelay = 0.05f;
    const int AutoDoorsMax = 32;

    public static bool HasAny => closedFor.Count > 0;

    public static int CloseRoomFor(PlayerControl target, SystemTypes room, bool lockAgainstTask = false)
    {
        var ship = ShipStatus.Instance;
        if (ship == null) return 0;
        List<int> doors = new();
        for (var i = 0; i < ship.AllDoors.Count; i++)
            if (ship.AllDoors[i] != null && ship.AllDoors[i].Room == room) doors.Add(i);
        return CloseFor(target, doors, lockAgainstTask);
    }

    public static int CloseFor(PlayerControl target, IEnumerable<int> doorIndexes, bool lockAgainstTask = false)
    {
        if (!CanSend(target)) return 0;
        var ship = ShipStatus.Instance;
        var max = IsAutoDoors(ship) ? System.Math.Min(ship.AllDoors.Count, AutoDoorsMax) : ship.AllDoors.Count;
        if (!closedFor.TryGetValue(target.PlayerId, out var set)) set = new();
        List<int> touched = new();
        foreach (var i in doorIndexes)
            if (i >= 0 && i < max && ship.AllDoors[i] != null && set.Add(i)) touched.Add(i);
        if (set.Count > 0)
        {
            closedFor[target.PlayerId] = set;
            if (lockAgainstTask) taskLocked.Add(target.PlayerId);
            else taskLocked.Remove(target.PlayerId);
        }
        if (touched.Count > 0) Send(target, touched);
        return touched.Count;
    }

    public static void ClearFor(PlayerControl target)
    {
        if (target == null) return;
        taskLocked.Remove(target.PlayerId);
        if (!closedFor.Remove(target.PlayerId, out var set) || set.Count == 0) return;
        if (CanSend(target)) Send(target, set);
    }

    public static bool IsClosedFor(byte playerId, int doorIndex) =>
        closedFor.TryGetValue(playerId, out var set) && set.Contains(doorIndex);

    public static void Reset()
    {
        closedFor.Clear();
        taskLocked.Clear();
        resendPending = false;
        followUpAt = 0f;
    }

    public static void RequestResend()
    {
        if (HasAny) resendPending = true;
    }

    static bool CanSend(PlayerControl target) =>
        AmongUsClient.Instance != null && AmongUsClient.Instance.AmHost && ShipStatus.Instance != null
        && target != null && !target.AmOwner && target.Data != null && !target.Data.Disconnected
        && ShipStatus.Instance.Systems.ContainsKey(SystemTypes.Doors);

    static bool IsAutoDoors(ShipStatus ship) =>
        ship.Systems.TryGetValue(SystemTypes.Doors, out var sys) && sys.TryCast<AutoDoorsSystemType>() != null;

    static void Send(PlayerControl target, IEnumerable<int> touched)
    {
        var ship = ShipStatus.Instance;
        if (!ship.Systems.TryGetValue(SystemTypes.Doors, out var sys)) return;
        var auto = sys.TryCast<AutoDoorsSystemType>();
        var doors = auto == null ? sys.TryCast<DoorsSystemType>() : null;
        if (auto == null && doors == null) return;
        closedFor.TryGetValue(target.PlayerId, out var set);
        bool OpenOf(int i) => (set == null || !set.Contains(i)) && (ship.AllDoors[i] == null || ship.AllDoors[i].IsOpen);

        var w = MessageWriter.Get(SendOption.Reliable);
        try
        {
            w.StartMessage(6);
            w.Write(AmongUsClient.Instance.GameId);
            w.WritePacked(target.OwnerId);
            w.StartMessage(1);
            w.WritePacked(ship.NetId);
            w.StartMessage((byte)SystemTypes.Doors);
            if (auto != null)
            {
                uint mask = 0;
                foreach (var i in touched) if (i < AutoDoorsMax) mask |= 1u << i;
                w.WritePacked(mask);
                for (var i = 0; i < ship.AllDoors.Count && i < AutoDoorsMax; i++)
                    if ((mask & (1u << i)) != 0) w.Write(OpenOf(i));
            }
            else
            {
                Dictionary<SystemTypes, float> timers = new();
                foreach (var kv in doors.timers) timers[kv.Key] = kv.Value;
                if (DoorButtonLock.Locks(target))
                    foreach (var door in ship.AllDoors)
                        if (door != null) timers[door.Room] = 30f;
                w.Write((byte)timers.Count);
                foreach (var (room, seconds) in timers)
                {
                    w.Write((byte)room);
                    w.Write(seconds);
                }
                for (var i = 0; i < ship.AllDoors.Count; i++) w.Write(OpenOf(i));
            }
            w.EndMessage();
            w.EndMessage();
            w.EndMessage();
            AmongUsClient.Instance.SendOrDisconnect(w);
        }
        finally
        {
            w.Recycle();
        }
    }

    public static void SendState(PlayerControl target)
    {
        if (CanSend(target)) Send(target, System.Array.Empty<int>());
    }

    static void ResendAll()
    {
        resendPending = false;
        if (ShipStatus.Instance == null) { Reset(); return; }
        foreach (var (id, set) in new List<KeyValuePair<byte, HashSet<int>>>(closedFor))
        {
            var pc = Utils.GetPlayerById(id);
            if (pc == null || pc.Data == null || pc.Data.Disconnected) { closedFor.Remove(id); taskLocked.Remove(id); continue; }
            if (!CanSend(pc)) continue;
            try { Send(pc, set); }
            catch (System.Exception e) { Logger.Warn($"人ごとのドアの送り直しでエラー ({id}): {e.Message}", nameof(PersonalDoors)); }
        }
    }

    [HarmonyPatch(typeof(ShipStatus), nameof(ShipStatus.Start))]
    [TownOfHostL.Core.Modes.PatchBundle(TownOfHostL.Core.Modes.PatchBundles.Standard)]
    static class ResetPatch
    {
        public static void Postfix() => Reset();
    }

    [HarmonyPatch(typeof(AutoDoorsSystemType), nameof(AutoDoorsSystemType.Serialize))]
    [TownOfHostL.Core.Modes.PatchBundle(TownOfHostL.Core.Modes.PatchBundles.Standard)]
    static class AutoSerializePatch
    {
        public static void Prefix(AutoDoorsSystemType __instance, bool initialState)
        {
            if (!HasAny || initialState) return;
            var dirty = __instance.dirtyBits;
            foreach (var set in closedFor.Values)
                foreach (var i in set)
                    if (i < AutoDoorsMax && (dirty & (1u << i)) != 0) { resendPending = true; return; }
        }
    }

    [HarmonyPatch(typeof(DoorsSystemType), nameof(DoorsSystemType.Serialize))]
    [TownOfHostL.Core.Modes.PatchBundle(TownOfHostL.Core.Modes.PatchBundles.Standard)]
    static class DoorsSerializePatch
    {
        public static void Postfix(bool initialState)
        {
            if (HasAny && !initialState) resendPending = true;
        }
    }

    [HarmonyPatch(typeof(DoorsSystemType), nameof(DoorsSystemType.UpdateSystem))]
    [TownOfHostL.Core.Modes.PatchBundle(TownOfHostL.Core.Modes.PatchBundles.Standard)]
    static class OpenByMinigamePatch
    {
        [HarmonyPriority(Priority.First)]
        public static bool Prefix([HarmonyArgument(0)] PlayerControl player, [HarmonyArgument(1)] MessageReader msgReader, out int __state)
        {
            __state = -1;
            if (!HasAny || player == null || msgReader == null || !closedFor.TryGetValue(player.PlayerId, out var set)) return true;
            var copy = MessageReader.Get(msgReader);
            __state = copy.ReadByte();
            copy.Recycle();
            if ((__state & DoorsSystemType.OpenDoor) == 0 || !taskLocked.Contains(player.PlayerId)) return true;
            if (FindDoor(__state & DoorsSystemType.IdMask, set) < 0) return true;
            __state = -1;
            return false;
        }

        public static void Postfix([HarmonyArgument(0)] PlayerControl player, int __state, bool __runOriginal)
        {
            if (__state < 0 || !__runOriginal || (__state & DoorsSystemType.OpenDoor) == 0) return;
            if (!closedFor.TryGetValue(player.PlayerId, out var set)) return;
            if (!taskLocked.Contains(player.PlayerId))
            {
                var doorId = __state & DoorsSystemType.IdMask;
                var ship = ShipStatus.Instance;
                for (var i = 0; i < ship.AllDoors.Count; i++)
                    if (ship.AllDoors[i] != null && ship.AllDoors[i].Id == doorId) set.Remove(i);
                if (set.Count == 0) closedFor.Remove(player.PlayerId);
            }
            resendPending = true;
        }

        static int FindDoor(int doorId, HashSet<int> set)
        {
            var ship = ShipStatus.Instance;
            foreach (var i in set)
                if (i < ship.AllDoors.Count && ship.AllDoors[i] != null && ship.AllDoors[i].Id == doorId) return i;
            return -1;
        }
    }

    [HarmonyPatch(typeof(InnerNet.InnerNetClient), nameof(InnerNet.InnerNetClient.SendAllStreamedObjects))]
    [TownOfHostL.Core.Modes.PatchBundle(TownOfHostL.Core.Modes.PatchBundles.Standard)]
    static class AfterStreamPatch
    {
        public static void Postfix()
        {
            if (!resendPending || !HasAny) return;
            var now = UnityEngine.Time.time;
            if (now < nextResendAllowed) return;
            nextKeepAlive = now + KeepAliveInterval;
            nextResendAllowed = now + MinResendInterval;
            followUpAt = now + FollowUpDelay;
            ResendAll();
        }
    }

    [HarmonyPatch(typeof(PlayerControl), nameof(PlayerControl.FixedUpdate))]
    [TownOfHostL.Core.Modes.PatchBundle(TownOfHostL.Core.Modes.PatchBundles.Standard)]
    static class ResendPatch
    {
        public static void Postfix(PlayerControl __instance)
        {
            if (!HasAny || __instance != PlayerControl.LocalPlayer) return;
            var now = UnityEngine.Time.time;
            var followUp = followUpAt > 0f && now >= followUpAt;
            if (!followUp && !(resendPending && now >= nextResendAllowed) && now < nextKeepAlive) return;
            followUpAt = 0f;
            nextKeepAlive = now + KeepAliveInterval;
            nextResendAllowed = now + MinResendInterval;
            ResendAll();
        }
    }
}
