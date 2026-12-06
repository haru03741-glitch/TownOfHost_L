using HarmonyLib;

namespace TownOfHostL.Patches
{
    [HarmonyPatch(typeof(ChatBubble), nameof(ChatBubble.SetRight))]
    [TownOfHostL.Core.Modes.PatchBundle(TownOfHostL.Core.Modes.PatchBundles.Host)]
    class ChatBubbleSetRightPatch
    {
        public static void Postfix(ChatBubble __instance)
        {
            // コマンドの返事も、ホストが普通に話した後に流れるシステムメッセージも、ホストの吹き出し (右) にしない
            if (Main.isChatCommand || ChatUpdatePatch.AddingSystem) __instance.SetLeft();
        }
    }
    [HarmonyPatch(typeof(ChatBubble), nameof(ChatBubble.SetName))]
    [TownOfHostL.Core.Modes.PatchBundle(TownOfHostL.Core.Modes.PatchBundles.Host)]
    class ChatBubbleSetNamePatch
    {
        public static void Postfix(ChatBubble __instance)
        {
            // ロビーの TOHL のホストの名前は、上にモードの行・下に版の行が付いて 2 行以上になり、チャットの文に重なる。チャットでは 1 行にする
            // システムメッセージ (コマンドの返事など) は本文を名前の欄に入れて出すので、切ると 2 行目から先が消える
            if (!GameStates.IsInGame && __instance.NameText != null
                && !__instance.NameText.text.StartsWith(Utils.FORMAT_TAG_START, System.StringComparison.Ordinal))
            {
                var text = __instance.NameText.text;
                var stripped = Utils.LobbyChatName(text);
                if (stripped != text) __instance.NameText.text = stripped;
            }
            // 自分の役職の色は通常モードの役職の物 (本編のかくれんぼの間は本編の色のまま)
            if (GameStates.IsInGame && TownOfHostL.Core.Modes.PatchBundleSet.StandardLive && __instance.playerInfo.PlayerId == PlayerControl.LocalPlayer.PlayerId)
                __instance.NameText.color = PlayerControl.LocalPlayer.GetRoleColor(true);
        }
    }
}