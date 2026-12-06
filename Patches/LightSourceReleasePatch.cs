using System;
using HarmonyLib;

namespace TownOfHostL.Patches
{
    // 本編の LightSource は後片付けを持たず、影の描画役 (LightSourceGpuRenderer) の Dispose が呼ばれないまま捨てられる。
    // 描画役が作った影の Mesh・Material・RenderTexture はどこかに握られたまま残り、未使用の素材の解放でも消えず、
    // 人が作り直されるたび (試合ごと) に積み上がる。人が消える時に、本編の描画役の Dispose を呼んで手放させる。
    // 手元の描画だけを触るので、TOHL 入りの客でもどのモードでも当てる
    [TownOfHostL.Core.Modes.PatchBundle(TownOfHostL.Core.Modes.PatchBundles.Core)]
    [HarmonyPatch(typeof(PlayerControl), nameof(PlayerControl.OnDestroy))]
    internal static class LightSourceReleasePatch
    {
        private static bool logged;

        public static void Prefix(PlayerControl __instance)
        {
            try
            {
                var ls = __instance.lightSource;
                if (ls == null) return;
                var renderer = ls.renderer;
                if (renderer != null)
                {
                    renderer.Dispose();
                    ls.renderer = null;
                }
                // 視界の切り抜きの Material は人ごとに複製され、これも残る。
                // 実行中に作った物 (instance ID が負) だけを捨てる (正の物は本編の素材そのもの)
                var cutaway = ls.lightCutawayMaterial;
                DestroyRuntimeCopy(cutaway);
                if (ls.lightChild != null)
                {
                    var mr = ls.lightChild.GetComponent<UnityEngine.MeshRenderer>();
                    var shown = mr != null ? mr.sharedMaterial : null;
                    if (shown != null && (cutaway == null || shown.Pointer != cutaway.Pointer)) DestroyRuntimeCopy(shown);
                }
                if (!logged)
                {
                    logged = true;
                    Logger.Info("released the shadow renderer of a destroyed light source", "LightSourceRelease");
                }
            }
            catch (Exception ex)
            {
                Logger.Warn($"light source release failed: {ex.Message}", "LightSourceRelease");
            }
        }

        private static void DestroyRuntimeCopy(UnityEngine.Material m)
        {
            if (m == null || m.GetInstanceID() >= 0) return;
            UnityEngine.Object.Destroy(m);
        }
    }
}
