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
