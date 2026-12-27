using System.Collections.Generic;
using HarmonyLib;

namespace TownOfHostL.Modules;

public static class DoorSabotageHold
{
    static readonly Dictionary<SystemTypes, float> until = new();
    static readonly Dictionary<SystemTypes, float> lastClose = new();
    const float AutoOpenSeconds = 10f;
    const float ResendInterval = 4f;

    static float turnStartedAt;
    public static bool InGrace => Options.DoorSabotageGrace.GetFloat() is > 0f and var grace && UnityEngine.Time.time - turnStartedAt < grace;

    static void Record(SystemTypes room)
    {
        if (!AmongUsClient.Instance.AmHost) return;
        var duration = Options.DoorSabotageDuration.GetFloat();
        if (duration <= AutoOpenSeconds || GetAutoDoors() == null) return;
        var now = UnityEngine.Time.time;
        until[room] = now + duration;
        lastClose[room] = now;
    }

    static AutoDoorsSystemType GetAutoDoors()
    {
        var ship = ShipStatus.Instance;
        if (ship == null || !ship.Systems.TryGetValue(SystemTypes.Doors, out var sys)) return null;
        return sys.TryCast<AutoDoorsSystemType>();
    }

    static bool AnyOpen(ShipStatus ship, SystemTypes room)
    {
        foreach (var door in ship.AllDoors)
            if (door != null && door.Room == room && door.IsOpen) return true;
        return false;
    }

    static void Tick()
    {
        var auto = GetAutoDoors();
        if (auto == null) { Clear(); return; }
        var ship = ShipStatus.Instance;
        var now = UnityEngine.Time.time;
        List<SystemTypes> done = null;
        foreach (var (room, end) in until)
        {
            var finalAt = end - AutoOpenSeconds;
            if (now < System.Math.Min(lastClose[room] + ResendInterval, finalAt)) continue;
            if (!AnyOpen(ship, room)) auto.CloseDoorsOfType(room);
            else finalAt = now;
            lastClose[room] = now;
            if (now >= finalAt) (done ??= new()).Add(room);
        }
        if (done != null)
            foreach (var room in done) { until.Remove(room); lastClose.Remove(room); }
    }

    static void Clear()
    {
        until.Clear();
        lastClose.Clear();
    }

    [HarmonyPatch(typeof(ShipStatus), nameof(ShipStatus.CloseDoorsOfType))]
    [TownOfHostL.Core.Modes.PatchBundle(TownOfHostL.Core.Modes.PatchBundles.Standard)]
    static class RecordPatch
    {
        public static void Postfix([HarmonyArgument(0)] SystemTypes room, bool __runOriginal)
        {
            if (__runOriginal) Record(room);
        }
    }

    [HarmonyPatch(typeof(ShipStatus), nameof(ShipStatus.Start))]
    [TownOfHostL.Core.Modes.PatchBundle(TownOfHostL.Core.Modes.PatchBundles.Standard)]
    static class ResetPatch
    {
        public static void Postfix()
        {
            Clear();
            turnStartedAt = UnityEngine.Time.time;
            RandomSpawn.ForgetPlan();
        }
    }

    [HarmonyPatch(typeof(MeetingHud), nameof(MeetingHud.Start))]
    [TownOfHostL.Core.Modes.PatchBundle(TownOfHostL.Core.Modes.PatchBundles.Standard)]
    static class MeetingPatch
    {
        public static void Postfix() => Clear();
    }

    [HarmonyPatch(typeof(PlayerControl), nameof(PlayerControl.FixedUpdate))]
    [TownOfHostL.Core.Modes.PatchBundle(TownOfHostL.Core.Modes.PatchBundles.Standard)]
    static class TickPatch
    {
        public static void Postfix(PlayerControl __instance)
        {
            if (__instance != PlayerControl.LocalPlayer || !AmongUsClient.Instance.AmHost) return;
            if (GameStates.Intro || MeetingHud.Instance || ExileController.Instance) turnStartedAt = UnityEngine.Time.time;
            if (until.Count == 0) return;
            Tick();
        }
    }
}
