using System;
using System.Text.RegularExpressions;
using HarmonyLib;

namespace TownOfHostL.Patches;

static class ChatNotificationPatch
{
    static string wantName;
    static readonly Regex LeadingColor = new(@"^<color=#[0-9A-Fa-f]{6,8}>");

    [HarmonyPatch(typeof(ChatNotification), nameof(ChatNotification.SetUp))]
    [TownOfHostL.Core.Modes.PatchBundle(TownOfHostL.Core.Modes.PatchBundles.Host)]
    internal static class SetUpPatch
    {
        public static void Postfix(ChatNotification __instance, [HarmonyArgument(0)] PlayerControl sender)
        {
            try
            {
                wantName = NameFor(sender);
                Fix(__instance);
            }
            catch (Exception e) { Logger.Exception(e, "ChatNotificationPatch"); }
        }
    }

    [HarmonyPatch(typeof(ChatNotification), nameof(ChatNotification.Update))]
    [TownOfHostL.Core.Modes.PatchBundle(TownOfHostL.Core.Modes.PatchBundles.Host)]
    internal static class UpdatePatch
    {
        public static void Postfix(ChatNotification __instance)
        {
            if (wantName == null) return;
            try { Fix(__instance); }
            catch (Exception e) { Logger.Exception(e, "ChatNotificationPatch"); wantName = null; }
        }
    }

    static string NameFor(PlayerControl sender)
    {
        if (sender == null || sender.Data == null) return null;
        if (!GameStates.IsInGame) return Utils.LobbyChatName(sender.Data.PlayerName);
        var now = sender.Data.PlayerName;
        return Main.AllPlayerNames.TryGetValue(sender.PlayerId, out var real) && !string.IsNullOrEmpty(real)
            && now != null && now.Contains(real, StringComparison.Ordinal) ? real : null;
    }

    static void Fix(ChatNotification n)
    {
        if (n == null || !n.gameObject.activeInHierarchy) return;
        var text = n.playerNameText;
        if (wantName == null || text == null) return;
        var now = text.text ?? "";
        var color = LeadingColor.Match(now);
        var want = color.Success ? color.Value + wantName : wantName;
        if (now != want) text.text = want;
    }
}
