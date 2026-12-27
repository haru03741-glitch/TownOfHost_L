using HarmonyLib;

namespace TownOfHostL
{
    [TownOfHostL.Core.Modes.PatchBundle(TownOfHostL.Core.Modes.PatchBundles.Core)]
    [HarmonyPatch(typeof(ChatController), nameof(ChatController.Toggle))]
    class CancelBanMenuStuckPatch
    {
        public static void Prefix(ChatController __instance)
        {
            if (__instance.IsOpenOrOpening && !__instance.IsAnimating)
            {
                __instance.banButton.SetVisible(false);
            }
        }
    }
}