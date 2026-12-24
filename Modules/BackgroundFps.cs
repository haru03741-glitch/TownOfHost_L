using System;
using System.Runtime.InteropServices;
using BepInEx.Configuration;
using HarmonyLib;
using TownOfHostL.Attributes;
using TownOfHostL.Core.Modes;
using UnityEngine;

namespace TownOfHostL.Modules;

// 見ていない・触っていない時だけフレームの数を落とす。CPU と GPU の仕事がほぼフレーム数に比例して減る (ゲームの進み・通信はそのまま)
//   ほかの窓を触っている時: 試合中は 30、ロビーとメニューは 20
//   ロビーとメニューで 1 分何も触っていない時: 30
// 窓に戻る・マウスやキーを触ると、その場で元に戻る
static class BackgroundFps
{
    const int MatchCap = 30, LobbyCap = 20, IdleCap = 30;
    const float IdleAfter = 60f;
    public static ConfigEntry<bool> On;
    static int cap;                    // 今かけている上限 (0 = かけていない)
    static int savedRate;              // かける前の値 (上限 -1 = なし)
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

    // Application.isFocused は、起動してから一度も手前に来ていない窓でも true のままになるので、手前の窓の持ち主を Windows に聞く
    static bool Focused()
    {
        if (!Application.isFocused) return focused = false;
        float now = Time.realtimeSinceStartup;
        if (focused && now < nextFocusCheck) return true;
        nextFocusCheck = now + 0.5f;
        try
        {
            GetWindowThreadProcessId(GetForegroundWindow(), out uint owner);
            // 窓の切り替えの途中は持ち主がいない (0) ので、その間は変えない
            if (owner != 0) focused = owner == (uint)Environment.ProcessId;
        }
        catch { focused = true; }
        return focused;
    }
#endif

    static int Want()
    {
        if (On == null || !On.Value || Recording.ScreenRecorder.Recording) return 0; // 録画中は下げない (録画がかくつく)
        bool room = AmongUsClient.Instance && AmongUsClient.Instance.AmConnected;
        bool match = room && AmongUsClient.Instance.IsGameStarted;
        bool starting = room && GameStates.IsCountDown;
        if (!Focused())
            // 配信のソフトは窓を見ていなくても映すので、配信用の機能が ON なら 30 に留める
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
                // かけている間に本編が変えていたら、そちらを残す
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

        // 本編は画面の切り替わり (メニュー → ロビー など) で上限と VSync を設定し直すので、かけている間は毎回見てかけ直す
        int rate = Application.targetFrameRate;
        if (rate != cap && (rate <= 0 || rate > cap))
        {
            savedRate = rate;
            Application.targetFrameRate = cap;
        }
#if !ANDROID
        // VSync が ON だと上限の数は無視されるので、かけている間だけ外す (スマホの本編には VSync の値を読む口が無い)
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
