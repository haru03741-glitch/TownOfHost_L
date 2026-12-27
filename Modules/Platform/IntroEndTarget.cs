using System.Reflection;
using HarmonyLib;

namespace TownOfHostL.Platform;

public static class IntroEndTarget
{
#if ANDROID
    public static readonly MethodBase Method = AccessTools.Method(typeof(HudManager), nameof(HudManager.OnGameStart));
#else
    public static readonly MethodBase Method = AccessTools.Method(typeof(IntroCutscene), nameof(IntroCutscene.OnDestroy));
#endif
}
