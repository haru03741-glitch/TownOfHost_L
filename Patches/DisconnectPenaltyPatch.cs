using AmongUs.Data;
using HarmonyLib;

namespace TownOfHostL;

// Based on https://github.com/Rabek009/MoreGamemodes (Patches/ClientPatch.cs CheckOnlinePermissionsPatch, GPL-3.0)
[HarmonyPatch]
[TownOfHostL.Core.Modes.PatchBundle(TownOfHostL.Core.Modes.PatchBundles.Core)]
static class DisconnectPenaltyPatch
{
    [HarmonyPatch(typeof(AmongUsClient), nameof(AmongUsClient.CheckOnlinePermissions)), HarmonyPrefix]
    public static void BeforeOnlineCheck() => Clear();

    [HarmonyPatch(typeof(MainMenuManager), nameof(MainMenuManager.OpenCreateGame)), HarmonyPrefix]
    public static void BeforeOpenCreateGame() => Clear();

    [HarmonyPatch(typeof(CreateGameOptions), nameof(CreateGameOptions.Show)), HarmonyPrefix]
    public static void BeforeShowCreateGame() => Clear();

    [HarmonyPatch(typeof(HostLocalGameButton), nameof(HostLocalGameButton.OnClick)), HarmonyPrefix]
    public static void BeforeHostLocal() => Clear();

    private static void Clear() => DataManager.Player.Ban.banPoints = 0f;
}
