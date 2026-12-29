using HarmonyLib;

namespace TownOfHostL.Patches
{
    [HarmonyPatch(typeof(ChatBubble), nameof(ChatBubble.SetRight))]
    [TownOfHostL.Core.Modes.PatchBundle(TownOfHostL.Core.Modes.PatchBundles.Host)]
    class ChatBubbleSetRightPatch
    {
        public static void Postfix(ChatBubble __instance)
        {
            if (Main.isChatCommand || ChatUpdatePatch.AddingSystem) __instance.SetLeft();
        }
    }
    [HarmonyPatch(typeof(ChatBubble), nameof(ChatBubble.SetName))]
    [TownOfHostL.Core.Modes.PatchBundle(TownOfHostL.Core.Modes.PatchBundles.Host)]
    class ChatBubbleSetNamePatch
    {
        public static void Postfix(ChatBubble __instance)
        {
            if (!GameStates.IsInGame && __instance.NameText != null
                && !__instance.NameText.text.StartsWith(Utils.FORMAT_TAG_START, System.StringComparison.Ordinal))
            {
                var text = __instance.NameText.text;
                var stripped = Utils.LobbyChatName(text);
                if (stripped != text) __instance.NameText.text = stripped;
            }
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
            if (!GameStates.IsInGame || __instance.NameText == null) return;
            var text = __instance.NameText.text;
            if (string.IsNullOrEmpty(text) || text.StartsWith(Utils.FORMAT_TAG_START, System.StringComparison.Ordinal)) return;
            const string WhiteOpen = "<color=#ffffff>";
            if (text.StartsWith(WhiteOpen, System.StringComparison.OrdinalIgnoreCase) && text.EndsWith("</color>", System.StringComparison.Ordinal))
            {
                text = text[WhiteOpen.Length..^"</color>".Length];
                __instance.NameText.text = text;
            }
            if (text.IndexOfAny(new[] { '\r', '\n' }) >= 0 || text.Contains("<br>"))
                __instance.NameText.text = text = System.Text.RegularExpressions.Regex.Replace(text, @"\s*(\r\n|\r|\n|<br>)\s*", " ").Trim();
            if (!GameStates.IsMeeting || ChatUpdatePatch.AddingSystem || __instance.playerInfo == null) return;
            var tag = CoLog.Tag(__instance.playerInfo.PlayerId);
            if (tag != "" && text.RemoveHtmlTags().Trim() == Utils.GetPlayerById(__instance.playerInfo.PlayerId)?.GetRealName(isMeeting: true)?.RemoveHtmlTags().Trim())
                __instance.NameText.text = text + tag;
        }
    }
}