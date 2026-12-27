using HarmonyLib;

namespace TownOfHostL
{
    [HarmonyPatch(typeof(LogicGameFlowNormal), nameof(LogicGameFlowNormal.IsGameOverDueToDeath))]
    [TownOfHostL.Core.Modes.PatchBundle(TownOfHostL.Core.Modes.PatchBundles.Core)]
    class DontBlackoutPatch
    {
        public static void Postfix(ref bool __result)
        {
            var client = AmongUsClient.Instance;
            if (!client || client.AmHost || Modules.Net.ModClientSync.IsLinked && !Modules.Net.BlackoutWatch.AsVanilla) __result = false;
        }
    }
}