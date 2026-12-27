using HarmonyLib;

namespace TownOfHostL
{
    // 本編は追放の演出の終わりにこれが true だと、試合の終わりを待って画面を黒いままにする。
    // 勝ち負けはホストが決めて送るので、ホストの画面と、TOHL のホストの部屋にいる TOHL の客の画面では、いつも戻す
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