using HarmonyLib;
using TownOfHostL.Core.Modes;

namespace TownOfHostL;

[HarmonyPatch(typeof(AbilityButton), nameof(AbilityButton.SetFromSettings)), PatchBundle(PatchBundles.Core)]
public static class AbilityButtonGuardPatch
{
    public static bool Prefix(AbilityButtonSettings settings) => settings != null;
}
