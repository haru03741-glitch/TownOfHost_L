using HarmonyLib;

namespace TownOfHostL.Patches
{
    [HarmonyPatch(typeof(ChatBubble), nameof(ChatBubble.SetRight))]
    class ChatBubbleSetRightPatch
    {
        public static void Postfix(ChatBubble __instance)
        {
            if (Main.isChatCommand) __instance.SetLeft();
        }
    }
    [HarmonyPatch(typeof(ChatBubble), nameof(ChatBubble.SetName))]
    class ChatBubbleSetNamePatch
    {
        public static void Postfix(ChatBubble __instance)
        {
            // ロビーの TOHL のホストの名前は、上にモードの行・下に版の行が付いて 2 行以上になり、チャットの文に重なる。チャットでは 1 行にする
            if (!GameStates.IsInGame && __instance.NameText != null)
            {
                var text = __instance.NameText.text;
                var stripped = Utils.LobbyChatName(text);
                if (stripped != text) __instance.NameText.text = stripped;
            }
            if (GameStates.IsInGame && __instance.playerInfo.PlayerId == PlayerControl.LocalPlayer.PlayerId)
                __instance.NameText.color = PlayerControl.LocalPlayer.GetRoleColor(true);
        }
    }
}