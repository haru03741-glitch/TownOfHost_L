using System;
using System.Runtime.InteropServices;
using BepInEx.Configuration;
using HarmonyLib;
using TownOfHostL.Attributes;
using TownOfHostL.Core.Modes;
using UnityEngine;

namespace TownOfHostL.Modules;

// 読み込みの時に触っただけで、その後使っていないメモリを Windows へ返す (Discord などと同じやり方)。
// タスクマネージャーのメモリが 800MB ほど → 100〜300MB ほどに下がり、ほかのアプリがその分を使える。
// 返した分が後でいる時は Windows がすぐ戻すので、試合中は避け、止まっても困らない時だけ返す:
//   起動してメニューが落ち着いた時 / 試合が終わってロビーやメニューに戻った時 / 窓を裏に回してしばらく経った時 (試合の外)
static class MemoryTrim
{
    public static ConfigEntry<bool> On;

    [DllImport("kernel32.dll")] static extern IntPtr GetCurrentProcess();
    [DllImport("psapi.dll")] static extern bool EmptyWorkingSet(IntPtr h);

    static float dueAt = -1;
    static bool wasInMatch, bootTrimmed, bgTrimmed;
    static float unfocusedSince = -1;

    [PluginModuleInitializer]
    public static void Init()
    {
        On = Main.Instance.Config.Bind("Client Options", "Trim Memory", true,
            "Give unused memory back to Windows in the menu and lobby (not during a match).");
    }

    static bool InMatch => AmongUsClient.Instance && (AmongUsClient.Instance.IsGameStarted || GameStates.IsInGame);

    static void Schedule(float delay)
    {
        float at = Time.realtimeSinceStartup + delay;
        if (dueAt < 0 || at < dueAt) dueAt = at;
    }

    static void Tick()
    {
        if (On == null || !On.Value || !Application.isPlaying) return;
        float now = Time.realtimeSinceStartup;
        bool inMatch = InMatch;

        if (!bootTrimmed && now > 20f && !inMatch) { bootTrimmed = true; Schedule(0); }
        if (wasInMatch && !inMatch) Schedule(8f);
        wasInMatch = inMatch;

        // 裏に回して 30 秒経ったら 1 回 (試合の外だけ)
        if (Application.isFocused) { unfocusedSince = -1; bgTrimmed = false; }
        else
        {
            if (unfocusedSince < 0) unfocusedSince = now;
            if (!bgTrimmed && now - unfocusedSince > 30f && !inMatch) { bgTrimmed = true; Schedule(0); }
        }

        if (dueAt < 0 || now < dueAt) return;
        dueAt = -1;
        if (inMatch || GameStates.IsCountDown) return;
        Trim();
    }

    public static void Trim()
    {
        try
        {
            GC.Collect(2, GCCollectionMode.Optimized, false, true);
            EmptyWorkingSet(GetCurrentProcess());
        }
        catch { }
    }

    [PatchBundle(PatchBundles.Core)]
    [HarmonyPatch(typeof(ModManager), nameof(ModManager.LateUpdate))]
    static class DrivePatch
    {
        static void Postfix()
        {
            try { Tick(); } catch { }
        }
    }
}
