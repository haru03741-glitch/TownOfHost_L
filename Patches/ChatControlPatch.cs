using AmongUs.Data;
using HarmonyLib;
using TownOfHostL.Modules;

namespace TownOfHostL
{
    [TownOfHostL.Core.Modes.PatchBundle(TownOfHostL.Core.Modes.PatchBundles.Core)]
    [HarmonyPatch(typeof(InnerNet.InnerNetClient), nameof(InnerNet.InnerNetClient.Connect))]
    class HostGameChatModePatch
    {
        public static void Prefix([HarmonyArgument(0)] InnerNet.MatchMakerModes mode)
        {
            if (mode != InnerNet.MatchMakerModes.HostAndClient) return;
            if (DataManager.Settings.Multiplayer.ChatMode != InnerNet.QuickChatModes.QuickChatOnly) return;
            DataManager.Settings.Multiplayer.ChatMode = InnerNet.QuickChatModes.FreeChatOrQuickChat;
            Logger.Info("クイックチャット専用の設定をフリーチャットに直してから部屋を立てます", "HostGameChatMode");
        }
    }

    [TownOfHostL.Core.Modes.PatchBundle(TownOfHostL.Core.Modes.PatchBundles.Core)]
    [HarmonyPatch(typeof(ChatController), nameof(ChatController.Update))]
    class ChatControllerUpdatePatch
    {
        public static void Prefix()
        {
            if (AmongUsClient.Instance.AmHost && DataManager.Settings.Multiplayer.ChatMode == InnerNet.QuickChatModes.QuickChatOnly)
                DataManager.Settings.Multiplayer.ChatMode = InnerNet.QuickChatModes.FreeChatOrQuickChat;
        }
        public static void Postfix(ChatController __instance) => ChatInput.Tick(__instance);
    }
}