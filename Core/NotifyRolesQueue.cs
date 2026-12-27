using System;
using System.Collections.Generic;
using HarmonyLib;

using TownOfHostL;

namespace TownOfHostL.Core;

public static class NotifyRolesQueue
{
    [Flags]
    private enum Mode : byte
    {
        Requested = 1,
        NoCache = 2,
        ForceLoop = 4,
    }

    private static Mode all;
    private static readonly Dictionary<byte, Mode> bySeer = new();
    private static readonly List<(byte seer, Mode mode)> flushBuffer = new();
    private static bool flushing;

    public static bool HasPending => all != 0 || bySeer.Count != 0;

    public static void Enqueue(PlayerControl seer, bool noCache, bool forceLoop)
    {
        var mode = Mode.Requested | (noCache ? Mode.NoCache : 0) | (forceLoop ? Mode.ForceLoop : 0);
        if (seer == null)
        {
            all |= mode;
            return;
        }
        bySeer.TryGetValue(seer.PlayerId, out var current);
        bySeer[seer.PlayerId] = current | mode;
    }

    public static void Flush()
    {
        if (flushing || !HasPending) return;
        flushing = true;
        try
        {
            var allMode = all;
            all = 0;
            flushBuffer.Clear();
            foreach (var (seer, mode) in bySeer)
            {
                if (allMode != 0 && (mode & ~allMode) == 0) continue;
                flushBuffer.Add((seer, mode));
            }
            bySeer.Clear();

            if (allMode != 0)
                Run(null, allMode);
            foreach (var (seerId, mode) in flushBuffer)
            {
                var seer = Players.ById(seerId);
                if (seer == null) continue;
                Run(seer, mode);
            }
        }
        finally
        {
            flushBuffer.Clear();
            flushing = false;
        }
    }

    private static void Run(PlayerControl seer, Mode mode)
    {
        try
        {
            Utils.NotifyRolesNow(false, seer, mode.HasFlag(Mode.NoCache), mode.HasFlag(Mode.ForceLoop));
        }
        catch (Exception ex)
        {
            TownOfHostL.Logger.Exception(ex, "NotifyRolesQueue");
        }
    }

    public static void Clear()
    {
        all = 0;
        bySeer.Clear();
    }

    [HarmonyPatch(typeof(PlayerControl), nameof(PlayerControl.StartMeeting))]
    [TownOfHostL.Core.Modes.PatchBundle(TownOfHostL.Core.Modes.PatchBundles.Standard)]
    private static class StartMeetingPatch
    {
        [HarmonyPriority(Priority.First)]
        public static void Prefix() => Flush();
    }

    [HarmonyPatch(typeof(AmongUsClient), nameof(AmongUsClient.OnGameEnd))]
    [TownOfHostL.Core.Modes.PatchBundle(TownOfHostL.Core.Modes.PatchBundles.Standard)]
    private static class GameEndPatch
    {
        [HarmonyPriority(Priority.First)]
        public static void Prefix() => Flush();
    }
}
