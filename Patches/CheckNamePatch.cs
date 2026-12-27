using System.Text.RegularExpressions;
using HarmonyLib;

namespace TownOfHostL;

[TownOfHostL.Core.Modes.PatchBundle(TownOfHostL.Core.Modes.PatchBundles.Core)]
[HarmonyPatch(typeof(PlayerControl), nameof(PlayerControl.CheckName))]
class CheckNamePatch
{
    private const int MaxNameLength = 10;
    private static readonly Regex TagPattern = new("<[^>]*>", RegexOptions.Compiled);

    public static void Prefix(PlayerControl __instance, [HarmonyArgument(0)] ref string name)
    {
        if (!AmongUsClient.Instance.AmHost || __instance.AmOwner || name == null) return;
        var cleaned = Sanitize(name);
        Modules.GuestRename.Restore(__instance, ref cleaned);
        if (cleaned == name) return;
        Logger.Info($"名前を整えました: \"{name}\" → \"{cleaned}\" (client {__instance.OwnerId})", "CheckName");
        name = cleaned;
    }

    public static string Sanitize(string name)
    {
        var cleaned = TagPattern.Replace(name, "");
        cleaned = cleaned.Replace("<", "").Replace(">", "")
            .Replace("\r", "").Replace("\n", "").Replace("\t", "").Trim();
        if (cleaned.Length > MaxNameLength)
        {
            int cut = MaxNameLength;
            if (char.IsHighSurrogate(cleaned[cut - 1])) cut--;
            cleaned = cleaned[..cut];
        }
        return cleaned.Length > 0 ? cleaned : "Player";
    }
}
