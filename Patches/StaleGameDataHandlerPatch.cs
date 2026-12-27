using System;
using HarmonyLib;

namespace TownOfHostL.Patches
{
    [TownOfHostL.Core.Modes.PatchBundle(TownOfHostL.Core.Modes.PatchBundles.Core)]
    [HarmonyPatch(typeof(AmongUsClient), nameof(AmongUsClient.CoStartGame))]
    internal static class StaleGameDataHandlerPatch
    {
        public static void Prefix(AmongUsClient __instance)
        {
            try
            {
                var handlers = __instance.DisconnectHandlers;
                if (handlers == null) return;
                if (!GameData.Instance) return;
                IntPtr current = GameData.Instance.Pointer;
                int removed = 0;
                for (int i = handlers.Count - 1; i >= 0; i--)
                {
                    var h = handlers[i];
                    if (h == null) continue;
                    var obj = h.TryCast<Il2CppSystem.Object>();
                    if (obj == null || obj.Pointer == current) continue;
                    if (obj.GetIl2CppType().Name != nameof(GameData)) continue;
                    handlers.RemoveAt(i);
                    removed++;
                }
                if (removed > 0) Logger.Info($"removed {removed} stale GameData from the disconnect handlers", "StaleGameDataHandler");
            }
            catch (Exception ex)
            {
                Logger.Warn($"stale GameData prune failed: {ex.Message}", "StaleGameDataHandler");
            }
        }
    }
}
