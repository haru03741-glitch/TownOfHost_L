using HarmonyLib;

namespace TownOfHostL.Patches;

#if !ANDROID
[HarmonyPatch(typeof(LobbyBehaviour), nameof(LobbyBehaviour.HandleLobbyTimerExtensionRequest))]
[TownOfHostL.Core.Modes.PatchBundle(TownOfHostL.Core.Modes.PatchBundles.Core)]
#endif
internal static class LobbyTimerPatch
{
    private static int lastExtensionId = int.MinValue;

    public static void Postfix(LobbyBehaviour __instance, int timeRemainingSeconds, bool isExtensionAvailable, int extensionId, int extendedTimeSeconds)
    {
        GameStartManagerPatch.SyncTimer(timeRemainingSeconds);
        var client = AmongUsClient.Instance;
        if (client == null || !client.AmHost || !isExtensionAvailable || __instance == null) return;
        if (extensionId == lastExtensionId) return;
        lastExtensionId = extensionId;
        Logger.Info($"ロビーの時間切れが近い ({timeRemainingSeconds}秒) ので延長する", "LobbyTimer");
        __instance.RpcExtendLobbyTimer();
        GameStartManagerPatch.SyncTimer(timeRemainingSeconds + extendedTimeSeconds);
    }

#if ANDROID
    // Android の本編の HandleLobbyTimerExtensionRequest は残りの秒数しか読まず、受信処理は延長の可否・番号・秒数を読み捨てる
    // (しかも this を入れずに末尾呼び出しで呼ぶ)。延長に要る値は、this の渡る受信処理 (HandleRpc) で RPC を複製して読む。
    // RPC 60 の中身: 残りの秒数 (packed int)・延長できるか (bool)・できる時だけ ホスト・延長の番号・延長する秒数 (packed int)
    const byte LobbyTimerRpc = 60;

    [HarmonyPatch(typeof(LobbyBehaviour), nameof(LobbyBehaviour.HandleRpc))]
    [TownOfHostL.Core.Modes.PatchBundle(TownOfHostL.Core.Modes.PatchBundles.Core)]
    static class AndroidRpcPatch
    {
        public static void Postfix(LobbyBehaviour __instance, [HarmonyArgument(0)] byte callId, [HarmonyArgument(1)] Hazel.MessageReader reader)
        {
            if (callId != LobbyTimerRpc || reader == null) return;
            int remaining, extensionId = 0, extendedSeconds = 0;
            bool available;
            var r = Hazel.MessageReader.Get(reader);
            try
            {
                remaining = r.ReadPackedInt32();
                available = r.ReadBoolean();
                if (available)
                {
                    r.ReadPackedInt32();
                    extensionId = r.ReadPackedInt32();
                    extendedSeconds = r.ReadPackedInt32();
                }
            }
            catch (System.Exception ex)
            {
                Logger.Warn($"ロビーの時間の RPC を読めない: {ex.Message}", "LobbyTimer");
                return;
            }
            finally { r.Recycle(); }
            LobbyTimerPatch.Postfix(__instance, remaining, available, extensionId, extendedSeconds);
        }
    }
#endif
}
