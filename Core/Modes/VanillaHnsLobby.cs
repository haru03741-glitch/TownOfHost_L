using HarmonyLib;
using InnerNet;

namespace TownOfHostL.Core.Modes;

/// <summary>
/// 本編のかくれんぼの間も、ホストのロビーに要る物だけを当てておく。
/// 通常モードのロビーの処理 (GameStartManagerPatch) は休んでいる間は外れている。
/// 本編の最低人数 (4 人) を外すには、開始ボタンの人数と鬼の数の絞り (VanillaHnsRules) の両方を外す。
/// </summary>
[PatchBundle(PatchBundles.VanillaHideAndSeek)]
public static class VanillaHnsLobby
{
    // かくれんぼの部屋を作った時や試合後に作り直されたロビーでは、本編の最低人数 (4 人) に戻ってしまう
    [HarmonyPatch(typeof(GameStartManager), nameof(GameStartManager.Start))]
    private static class StartPatch
    {
        public static void Postfix(GameStartManager __instance)
        {
            if (__instance) __instance.MinPlayers = 1;
        }
    }
}
