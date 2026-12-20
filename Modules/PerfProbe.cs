#if DEBUG
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Reflection;
using System.Text;
using HarmonyLib;
using UnityEngine;

namespace TownOfHostL.Modules;

// 毎フレームの重さを測る (デバッグ版だけ)。DevBridge の `perf start` / `perf stop` で使う。
// Update・FixedUpdate・LateUpdate などに当てた TOHL のパッチ (前・後) の 1 つずつへ、さらに時間と確保量を数えるパッチを当てる。
// フレームの時間は DevBridge.Prefix から毎フレーム Tick を呼んで数える。
static class PerfProbe
{
    sealed class Stat { public string Name; public long Calls, Ticks, Bytes; }

    private static readonly Harmony probeHarmony = new("tohl.perfprobe");
    private static readonly Dictionary<MethodBase, Stat> stats = new();
    private static readonly HashSet<MethodBase> probed = new();
    private static readonly List<float> frameMs = new(8192);
    private static bool active;
    private static long allocStart;
    private static int gen0Start, gen1Start, gen2Start;
    private static float startTime;

    public static void Start()
    {
        InstallProbes();
        foreach (var s in stats.Values) { s.Calls = 0; s.Ticks = 0; s.Bytes = 0; }
        frameMs.Clear();
        allocStart = GC.GetTotalAllocatedBytes(false);
        gen0Start = GC.CollectionCount(0); gen1Start = GC.CollectionCount(1); gen2Start = GC.CollectionCount(2);
        startTime = Time.unscaledTime;
        active = true;
    }

    public static void Tick()
    {
        if (active) frameMs.Add(Time.unscaledDeltaTime * 1000f);
    }

    public static string Stop()
    {
        active = false;
        var sb = new StringBuilder();
        var frames = Math.Max(1, frameMs.Count);
        var sorted = frameMs.OrderBy(x => x).ToArray();
        float P(float q) => sorted.Length == 0 ? 0 : sorted[Math.Min(sorted.Length - 1, (int)(sorted.Length * q))];
        var alloc = GC.GetTotalAllocatedBytes(false) - allocStart;
        var secs = Time.unscaledTime - startTime;
        sb.AppendLine($"PERF {secs:F1}s frames={frameMs.Count} avg={(sorted.Length == 0 ? 0 : sorted.Average()):F2}ms p50={P(0.5f):F2} p95={P(0.95f):F2} p99={P(0.99f):F2} max={(sorted.Length == 0 ? 0 : sorted[^1]):F2}");
        sb.AppendLine($"MANAGED alloc={alloc / 1024.0 / frames:F2}KB/frame ({alloc / 1024.0 / Math.Max(0.01f, secs):F1}KB/s) gc0={GC.CollectionCount(0) - gen0Start} gc1={GC.CollectionCount(1) - gen1Start} gc2={GC.CollectionCount(2) - gen2Start}");
        var totalTicks = stats.Values.Sum(s => s.Ticks);
        var totalBytes = stats.Values.Sum(s => s.Bytes);
        sb.AppendLine($"PATCHES probed={stats.Count} total={totalTicks * 1000.0 / Stopwatch.Frequency / frames:F3}ms/frame alloc={totalBytes / 1024.0 / frames:F2}KB/frame");
        foreach (var s in stats.Values.Where(s => s.Calls > 0).OrderByDescending(s => s.Ticks).Take(30))
            sb.AppendLine($"  {s.Ticks * 1000.0 / Stopwatch.Frequency / frames,7:F3}ms/f {s.Bytes / 1024.0 / frames,7:F2}KB/f calls/f={s.Calls / (double)frames,5:F1} {s.Name}");
        sb.AppendLine("TOP-ALLOC");
        foreach (var s in stats.Values.Where(s => s.Bytes > 0).OrderByDescending(s => s.Bytes).Take(15))
            sb.AppendLine($"  {s.Bytes / 1024.0 / frames,7:F2}KB/f {s.Ticks * 1000.0 / Stopwatch.Frequency / frames,7:F3}ms/f {s.Name}");
        return sb.ToString();
    }

    private static void InstallProbes()
    {
        var pre = new HarmonyMethod(typeof(PerfProbe).GetMethod(nameof(ProbePrefix), BindingFlags.Static | BindingFlags.NonPublic));
        var post = new HarmonyMethod(typeof(PerfProbe).GetMethod(nameof(ProbePostfix), BindingFlags.Static | BindingFlags.NonPublic));
        foreach (var orig in Harmony.GetAllPatchedMethods().ToArray())
        {
            if (!orig.Name.Contains("Update")) continue;
            var info = Harmony.GetPatchInfo(orig);
            if (info == null) continue;
            foreach (var p in info.Prefixes.Concat(info.Postfixes).Concat(info.Finalizers))
            {
                if (p.owner == probeHarmony.Id) continue;
                var m = p.PatchMethod;
                if (m == null || !probed.Add(m)) continue;
                stats[m] = new Stat { Name = $"{m.DeclaringType?.FullName?.Replace("TownOfHostL.", "")}.{m.Name} <- {orig.DeclaringType?.Name}.{orig.Name}" };
                try { probeHarmony.Patch(m, prefix: pre, postfix: post); }
                catch (Exception e) { Logger.Warn($"probe {m.DeclaringType?.Name}.{m.Name}: {e.Message}", "PerfProbe"); stats.Remove(m); }
            }
        }
    }

    private static void ProbePrefix(out (long t, long b) __state)
    {
        __state = active ? (Stopwatch.GetTimestamp(), GC.GetAllocatedBytesForCurrentThread()) : (0, 0);
    }

    private static void ProbePostfix((long t, long b) __state, MethodBase __originalMethod)
    {
        if (!active || __state.t == 0) return;
        if (!stats.TryGetValue(__originalMethod, out var s)) return;
        s.Calls++;
        s.Ticks += Stopwatch.GetTimestamp() - __state.t;
        s.Bytes += GC.GetAllocatedBytesForCurrentThread() - __state.b;
    }
}
#endif
