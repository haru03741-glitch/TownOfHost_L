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
    static int saved = -1;

    [PluginModuleInitializer]
    public static void Init()
    {
        On = Main.Instance.Config.Bind("Client Options", "Save CPU In Background", true,
            "Lower the frame rate to 30 while the game window is not focused.");
    }

    static void Tick()
    {
        bool want = On != null && On.Value && !Application.isFocused;
        if (want && saved < 0)
        {
            saved = Application.targetFrameRate;
            if (saved <= 0 || saved > Cap) Application.targetFrameRate = Cap;
            else saved = -1; // もともと 30 以下なら何もしない
        }
        else if (!want && saved >= 0)
        {
            if (Application.targetFrameRate == Cap) Application.targetFrameRate = saved;
            saved = -1;
        }
    }

    [PatchBundle(PatchBundles.Core)]
    [HarmonyPatch(typeof(ModManager), nameof(ModManager.LateUpdate))]
    static class DrivePatch
    {
        static void Postfix() => Tick();
    }
}
