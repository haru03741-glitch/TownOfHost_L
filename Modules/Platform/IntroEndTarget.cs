using System.Reflection;
using HarmonyLib;

namespace TownOfHostL.Platform;

/// <summary>
/// 「イントロが終わった」に当てるパッチの当て先。
/// PC の本編は <c>IntroCutscene.OnDestroy</c> を持つが、Android の本編にはこのメソッドが無い (中身が無いので削られている)。
/// Android ではイントロの後に本編が呼ぶ <c>HudManager.OnGameStart</c> を当て先にする。
/// 受け手は <c>[HarmonyPatch]</c> と <c>static MethodBase TargetMethod() =&gt; IntroEndTarget.Method;</c> で当てる。
/// </summary>
public static class IntroEndTarget
{
#if ANDROID
    public static readonly MethodBase Method = AccessTools.Method(typeof(HudManager), nameof(HudManager.OnGameStart));
#else
    public static readonly MethodBase Method = AccessTools.Method(typeof(IntroCutscene), nameof(IntroCutscene.OnDestroy));
#endif
}
