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
    [HarmonyPatch(typeof(ChatBubble), nameof(ChatBubble.SetName))]
    [TownOfHostL.Core.Modes.PatchBundle(TownOfHostL.Core.Modes.PatchBundles.Core)]
    class ChatBubbleOneLineInGamePatch
    {
        public static void Postfix(ChatBubble __instance)
        {
            // 試合中、MOD を入れた人の画面では名前の上にタスクの数や番号の行 ((2/11)[1] など) が付いて 2 行になり、
            // 吹き出しの名前が本文に重なって読めなかった (死んだ人のチャットで目立つ)。チャットでは 1 行に並べる
            if (!GameStates.IsInGame || __instance.NameText == null) return;
            var text = __instance.NameText.text;
            if (string.IsNullOrEmpty(text) || text.StartsWith(Utils.FORMAT_TAG_START, System.StringComparison.Ordinal)) return;
            // 会議の名前は本編の客の画面で赤くならないよう白の色で囲って送っている (NameColorManager.PlainMeetingName)。
            // 白い吹き出しの上では白い名前が見えなくなるので、吹き出しでは囲いを外して本編の名前の色で出す
            const string WhiteOpen = "<color=#ffffff>";
            if (text.StartsWith(WhiteOpen, System.StringComparison.OrdinalIgnoreCase) && text.EndsWith("</color>", System.StringComparison.Ordinal))
            {
                text = text[WhiteOpen.Length..^"</color>".Length];
                __instance.NameText.text = text;
            }
            if (text.IndexOfAny(new[] { '\r', '\n' }) < 0 && !text.Contains("<br>")) return;
            var one = System.Text.RegularExpressions.Regex.Replace(text, @"\s*(\r\n|\r|\n|<br>)\s*", " ").Trim();
            __instance.NameText.text = one;
        }
    }
}