using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using HarmonyLib;
using UnityEngine;

namespace TownOfHostL.Modules;

/// <summary>
/// 起動している間の重さの控え。「CPU や GPU が張り付いた」「メモリが大きい」という報告の log.zip から、
/// いつからどれだけ増えたか・FPS が上限なしで回っていなかったかを後から読めるようにする。
/// Interval ごとに 1 行: プロセスのメモリ (WS・Private)・il2cpp のヒープ・.NET のヒープ・その間の平均 FPS と一番重いフレーム・
/// VSync と FPS の上限・窓が手前か。
/// 毎フレームの経路は Stopwatch の差の足し算だけで、Unity と OS への問い合わせは行を書く時だけ。
/// </summary>
public static class HealthLog
{
    const float Interval = 300f;
    // 平均がこれを超えたら FPS の上限が無い (VSync が切れている・窓が隠れている) と見て、警告にする
    const double UncappedFps = 240;

#if ANDROID
    const string Il2CppLib = "il2cpp";
#else
    const string Il2CppLib = "GameAssembly";
#endif
    [DllImport(Il2CppLib, CallingConvention = CallingConvention.Cdecl)]
    static extern long il2cpp_gc_get_used_size();
    static bool il2cppHeapMissing;

    static readonly double MsPerTick = 1000.0 / Stopwatch.Frequency;
    static long lastTick;
    static float windowStart = -1f;
    static int frames;
    static double worstMs;
    static bool unfocused;

    public static void Update()
    {
        long now = Stopwatch.GetTimestamp();
        if (lastTick != 0)
        {
            double ms = (now - lastTick) * MsPerTick;
            if (ms > worstMs) worstMs = ms;
        }
        lastTick = now;
        frames++;

        float t = Time.realtimeSinceStartup;
        if (windowStart < 0f) { windowStart = t; return; }
        if (!Application.isFocused) unfocused = true;
        float span = t - windowStart;
        if (span < Interval) return;

        Write(span);
        windowStart = t;
        frames = 0;
        worstMs = 0;
        unfocused = false;
    }

    static void Write(float span)
    {
        double fps = frames / Math.Max(span, 0.001f);
        string mem;
        using (var proc = Process.GetCurrentProcess())
            mem = $"WS {proc.WorkingSet64 >> 20}MB・Private {proc.PrivateMemorySize64 >> 20}MB";
        long il2cpp = Il2CppHeap();
        string line = $"{mem}・il2cpp {(il2cpp < 0 ? "?" : $"{il2cpp >> 20}MB")}・.NET {GC.GetTotalMemory(false) >> 20}MB"
            + $"・平均 {fps:0} fps・一番重いフレーム {worstMs:0}ms"
#if !ANDROID
            + $"・VSync {QualitySettings.vSyncCount}"
#endif
            + $"・上限 {Application.targetFrameRate}"
            + (unfocused ? "・窓が手前でない時あり" : "")
            + $"・起動から {TimeSpan.FromSeconds(Time.realtimeSinceStartup):d\\.hh\\:mm}・{Scene()}";
        if (fps > UncappedFps) Logger.Warn($"FPS の上限なしで回っている: {line}", "HealthLog");
        else Logger.Info(line, "HealthLog");
    }

    static string Scene() => GameStates.IsMeeting ? "会議" : GameStates.IsInTask ? "タスク" : GameStates.IsLobby ? "ロビー" : "メニュー";

    static long Il2CppHeap()
    {
        if (il2cppHeapMissing) return -1;
        try { return il2cpp_gc_get_used_size(); }
        catch { il2cppHeapMissing = true; return -1; }
    }

    [HarmonyPatch(typeof(ModManager), nameof(ModManager.LateUpdate))]
    [Core.Modes.PatchBundle(Core.Modes.PatchBundles.Core)]
    static class LateUpdatePatch
    {
        static void Postfix()
        {
            try { Update(); } catch { }
        }
    }
}
