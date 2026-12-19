using HarmonyLib;
using TownOfHostL.Attributes;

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
    // Android の本編は RPC の受信処理からこの関数を this なしで (末尾呼び出しで) 呼ぶ。this を読まないフックで当て、
    // this はロビーの本体から取る。引数は x1 = 残りの秒数・x2 = 延長できるか・x3 = ホスト・x4 = 延長の番号・x5 = 延長する秒数
    [PluginModuleInitializer]
    public static void HookAndroid()
        => Platform.ThislessHook.AddPostfix(AccessTools.Method(typeof(LobbyBehaviour), nameof(LobbyBehaviour.HandleLobbyTimerExtensionRequest)), static (in Platform.ThislessHook.Args a, ref nint _) =>
        {
            if (!TownOfHostL.Core.Modes.PatchBundleSet.Live.HasFlag(TownOfHostL.Core.Modes.PatchBundles.Core)) return;
            Postfix(LobbyBehaviour.Instance, a.Int(1), a.Bool(2), a.Int(4), a.Int(5));
        });
#endif
}
