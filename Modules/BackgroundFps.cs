using System;
using System.Runtime.InteropServices;
using BepInEx.Configuration;
using HarmonyLib;
using TownOfHostL.Attributes;
using TownOfHostL.Core.Modes;
using UnityEngine;

namespace TownOfHostL.Modules;

static class BackgroundFps
{
    const int MatchCap = 30, LobbyCap = 20, IdleCap = 30;
    const float IdleAfter = 60f;
    public static ConfigEntry<bool> On;
    static int cap;
    static int savedRate;
#if !ANDROID
    static int savedVSync;
#endif
    static Vector3 lastMouse;
    static float touchedAt;

    [PluginModuleInitializer]
    public static void Init()
    {
        On = Main.Instance.Config.Bind("Client Options", "Save CPU In Background", true,
            "Lower the frame rate while the game window is not focused (30 in a match, 20 in the lobby and menu) or nobody touched the lobby or menu for a minute (30).");
    }

#if ANDROID
    static bool Focused() => Application.isFocused;
#else
    [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr window, out uint process);
    static bool focused = true;
    static float nextFocusCheck;

    static bool Focused()
    {
        if (!Application.isFocused) return focused = false;
        float now = Time.realtimeSinceStartup;
        if (focused && now < nextFocusCheck) return true;
        nextFocusCheck = now + 0.5f;
        try
        {
            GetWindowThreadProcessId(GetForegroundWindow(), out uint owner);
            if (owner != 0) focused = owner == (uint)Environment.ProcessId;
        }
        catch { focused = true; }
        return focused;
    }
#endif

    static int Want()
    {
        if (On == null || !On.Value || Recording.ScreenRecorder.Recording) return 0;
        bool room = AmongUsClient.Instance && AmongUsClient.Instance.AmConnected;
        bool match = room && AmongUsClient.Instance.IsGameStarted;
        bool starting = room && GameStates.IsCountDown;
        if (!Focused())
            return match || starting || Streaming.StreamHub.Wanted || ObsOutput.Enabled ? MatchCap : LobbyCap;

        float now = Time.realtimeSinceStartup;
        var mouse = Input.mousePosition;
        if (mouse != lastMouse || match || starting || Input.anyKey || Input.touchCount > 0 || Input.mouseScrollDelta.y != 0f)
        {
            lastMouse = mouse;
            touchedAt = now;
        }
        return now - touchedAt > IdleAfter ? IdleCap : 0;
    }

#if DEBUG
    public static string DevState() => $"want={Want()} cap={cap} unityFocus={Application.isFocused} recording={Recording.ScreenRecorder.Recording} idle={Time.realtimeSinceStartup - touchedAt:F0} vsync={QualitySettings.vSyncCount} savedVSync={savedVSync} savedRate={savedRate}";
#endif

    static void Tick()
    {
        int want = Want();
        if (want != cap)
        {
            if (cap > 0)
            {
                if (Application.targetFrameRate == cap) Application.targetFrameRate = savedRate;
#if !ANDROID
                if (savedVSync > 0 && QualitySettings.vSyncCount == 0) QualitySettings.vSyncCount = savedVSync;
                savedVSync = 0;
#endif
            }
            cap = want;
            if (cap > 0) savedRate = Application.targetFrameRate;
        }
        if (cap == 0) return;

        int rate = Application.targetFrameRate;
        if (rate != cap && (rate <= 0 || rate > cap))
        {
            savedRate = rate;
            Application.targetFrameRate = cap;
        }
#if !ANDROID
        int vsync = QualitySettings.vSyncCount;
        if (vsync > 0)
        {
            savedVSync = vsync;
            QualitySettings.vSyncCount = 0;
        }
#endif
    }

    [PatchBundle(PatchBundles.Core)]
    [HarmonyPatch(typeof(ModManager), nameof(ModManager.LateUpdate))]
    static class DrivePatch
    {
        static void Postfix() => Tick();
    }
}
