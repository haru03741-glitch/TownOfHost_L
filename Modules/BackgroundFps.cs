using BepInEx.Configuration;
using HarmonyLib;
using TownOfHostL.Attributes;
using TownOfHostL.Core.Modes;
using UnityEngine;

namespace TownOfHostL.Modules;

// ゲームの窓を見ていない時 (ほかの窓を触っている・裏に回した) はフレームの数を 30 に落とす。
// 窓に戻ると元に戻る。CPU と GPU の仕事がほぼ半分になる (ゲームの進み・通信はそのまま)
static class BackgroundFps
{
    public const int Cap = 30;
    public static ConfigEntry<bool> On;
    static bool lowered;
    static int saved; // 下げる前の上限 (-1 = 上限なし)

    [PluginModuleInitializer]
    public static void Init()
    {
        On = Main.Instance.Config.Bind("Client Options", "Save CPU In Background", true,
            "Lower the frame rate to 30 while the game window is not focused.");
    }

    static void Tick()
    {
        bool want = On != null && On.Value && !Application.isFocused && !Recording.ScreenRecorder.Recording; // 録画中は下げない (録画がかくつく)
        if (want && !lowered)
        {
            int now = Application.targetFrameRate;
            if (now > 0 && now <= Cap) return; // もともと 30 以下なら何もしない
            saved = now;
            lowered = true;
            Application.targetFrameRate = Cap;
        }
        else if (!want && lowered)
        {
            if (Application.targetFrameRate == Cap) Application.targetFrameRate = saved;
            lowered = false;
        }
    }

    [PatchBundle(PatchBundles.Core)]
    [HarmonyPatch(typeof(ModManager), nameof(ModManager.LateUpdate))]
    static class DrivePatch
    {
        static void Postfix() => Tick();
    }
}
