using AmongUs.GameOptions;
using HarmonyLib;

namespace TownOfHostL.Patches
{
    [HarmonyPatch(typeof(LogicOptions), nameof(LogicOptions.GetKillDistance))]
    [TownOfHostL.Core.Modes.PatchBundle(TownOfHostL.Core.Modes.PatchBundles.Standard)]
    internal class KillDistancePatch
    {
        public static bool Prefix(LogicOptions __instance, ref float __result)
        {
            if (__instance == null)
            {
                __result = 0.5f;
                return false;
            }
            return true;
        }
    }

    [HarmonyPatch(typeof(GameOptionsFactory), nameof(GameOptionsFactory.ToBytes))]
    [TownOfHostL.Core.Modes.PatchBundle(TownOfHostL.Core.Modes.PatchBundles.Standard)]
    internal class SerializeGameOptionsPatch
    {
        public static bool Prefix(ref IGameOptions data)
        {
            try
            {
                return true;
            }
            catch
            {
                return true;
            }
        }
    }
}
