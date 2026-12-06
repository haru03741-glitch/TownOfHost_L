using System;
using HarmonyLib;

namespace TownOfHostL.Patches
{
    // 本編の GameData は Awake で AmongUsClient.DisconnectHandlers に自分を足し、外す処理を持たない。
    // ロビーに戻るたびに GameData は作り直されるので、破棄済みの GameData が 1 試合に 1 個ずつ一覧に残り、
    // その先の il2cpp のオブジェクトごと回収されなくなる。試合の開始の時に、今の GameData 以外の GameData を外す
    // (破棄済みの殻は型の変換が効かないので、il2cpp の型の名前で見分ける)。
    // 手元の一覧だけを触るので、TOHL 入りの客でもどのモードでも当てる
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
                // 今の GameData が分からない時は、どれが古いか決められないので触らない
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
