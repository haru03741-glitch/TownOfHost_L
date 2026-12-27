using System;
using HarmonyLib;

namespace TownOfHostL.Patches
{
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
