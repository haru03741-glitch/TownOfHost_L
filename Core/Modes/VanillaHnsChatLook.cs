using HarmonyLib;
using TownOfHostL.Patches;

namespace TownOfHostL.Core.Modes;

/// <summary>
/// 本編のかくれんぼの間も、ホストの名前をチャットの吹き出し・知らせ・ホストの欄で 1 行に直す。
/// ロビーのホストの名前は開発者タグと部屋の行が付いて 3 行になり、吹き出しの本文に重なる。
/// 通常モードの物 (Patches/ChatBubblePatch.cs など) は通常モードの束にあるので、同じ処理をこちらの束にも当てる。
/// 客のモード (TOHL のホストの部屋に入った時) では当てない (試合中の名前の行を削ってしまう)
/// </summary>
[PatchBundle(PatchBundles.VanillaHideAndSeek)]
internal static class VanillaHnsChatLook
{
    [HarmonyPatch(typeof(ChatBubble), nameof(ChatBubble.SetRight))]
    private static class BubbleRightPatch
    {
        public static void Postfix(ChatBubble __instance) => ChatBubbleSetRightPatch.Postfix(__instance);
    }

    [HarmonyPatch(typeof(ChatBubble), nameof(ChatBubble.SetName))]
    private static class BubbleNamePatch
    {
        public static void Postfix(ChatBubble __instance) => ChatBubbleSetNamePatch.Postfix(__instance);
    }

    [HarmonyPatch(typeof(ChatNotification), nameof(ChatNotification.SetUp))]
    private static class NotificationSetUpPatch
    {
        public static void Postfix(ChatNotification __instance, [HarmonyArgument(0)] PlayerControl sender)
            => ChatNotificationPatch.SetUpPatch.Postfix(__instance, sender);
    }

    [HarmonyPatch(typeof(ChatNotification), nameof(ChatNotification.Update))]
    private static class NotificationUpdatePatch
    {
        public static void Postfix(ChatNotification __instance) => ChatNotificationPatch.UpdatePatch.Postfix(__instance);
    }

    [HarmonyPatch(typeof(HostInfoPanel), nameof(HostInfoPanel.Update))]
    private static class HostInfoPatch
    {
        public static void Postfix(HostInfoPanel __instance) => HostInfoPanelPatch.Postfix(__instance);
    }
}
