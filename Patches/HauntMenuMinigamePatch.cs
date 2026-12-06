using HarmonyLib;

namespace TownOfHostL.Patches;

[HarmonyPatch(typeof(HauntMenuMinigame), nameof(HauntMenuMinigame.SetFilterText))]
[TownOfHostL.Core.Modes.PatchBundle(TownOfHostL.Core.Modes.PatchBundles.Standard)]
public static class HauntMenuMinigameSetFilterTextPatch
{
    public static bool Prefix(HauntMenuMinigame __instance)
    {
        if (__instance.HauntTarget != null && Options.GhostCantSeeOtherRoles.GetBool())
        {
            // 役職表示をカスタムロール名で上書き
            __instance.FilterText.text = RoleText.GetDisplayRoleName(false, PlayerControl.LocalPlayer, __instance.HauntTarget);
            return false;
        }
        return true;
    }
}