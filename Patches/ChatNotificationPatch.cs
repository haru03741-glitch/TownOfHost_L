using System;
using System.Text.RegularExpressions;
using HarmonyLib;

namespace TownOfHostL.Patches;

/// <summary>
/// チャット欄を閉じている時に画面の上に出る知らせ (本編の ChatNotification) の名前を直す。
/// 本編は名前の 1 行目だけを色を付けて出す。ロビーのホストの名前には部屋の行や開発者の印の行が付くので、
/// 本当の名前が隠れることがあった。ロビーでは 1 行の名前 (Utils.LobbyChatName)、試合中は本当の名前にする。
/// 本編は SetUp の後に名前を入れ直すので、出ている間は Update の後で合わせる
/// </summary>
static class ChatNotificationPatch
{
    static string wantName;
    static readonly Regex LeadingColor = new(@"^<color=#[0-9A-Fa-f]{6,8}>");

    [HarmonyPatch(typeof(ChatNotification), nameof(ChatNotification.SetUp))]
    [TownOfHostL.Core.Modes.PatchBundle(TownOfHostL.Core.Modes.PatchBundles.Standard)]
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
    [TownOfHostL.Core.Modes.PatchBundle(TownOfHostL.Core.Modes.PatchBundles.Standard)]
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
        // 試合中は、今の名前が本当の名前に行を足した物の時だけ本当の名前にする。
        // ホストが見出しへ名前を替えて送る知らせや、変身・迷彩の名前はそのまま出す (本当の名前を出すと見出しが消え、変身も見抜ける)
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
