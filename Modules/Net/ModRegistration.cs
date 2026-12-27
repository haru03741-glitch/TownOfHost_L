using System;
using AmongUs.Matchmaking;
using HarmonyLib;
using InnerNet;
using TownOfHostL.Core.Modes;

namespace TownOfHostL.Modules.Net;

// 本編の Mod GUID 登録 (Among Us 18.0 以降)。https://github.com/Innersloth-LLC/AmongUsModdingInformation
// ykundesu/SuperNewRoles の Patches/ModRegistrationPatch.cs (GPL-3.0) を haru03741-glitch/More-Roles-Plus の src/Net/ModRegistration.cs (GPL-3.0) が
// 部屋探しの画面と中身の無い条件の掃除まで広げた物を元にした。
[HarmonyPatch, PatchBundle(PatchBundles.Core)]
public static class ModRegistration
{
    public const string Guid = "75e6fd86-d106-4e1f-b7c2-7adbee7ea4c7";

    private static void Set(bool on) => CurrentModRegistration.ModRegistrationGuidString = on ? Guid : string.Empty;

    [HarmonyPatch(typeof(InnerNetClient), nameof(InnerNetClient.HostGame)), HarmonyPrefix]
    private static void HostGamePrefix(InnerNetClient __instance)
    {
        var on = __instance.NetworkMode == NetworkModes.OnlineGame && OfficialServer.IsOfficialRegion;
        Set(on);
        Logger.Info($"部屋を立てる: Mod GUID {(on ? "付ける" : "付けない")}", "ModRegistration");
    }

    [HarmonyPatch(typeof(InnerNetClient), nameof(InnerNetClient.JoinGame)), HarmonyPrefix]
    private static void JoinGamePrefix(InnerNetClient __instance)
        => Set(__instance.NetworkMode == NetworkModes.OnlineGame && OfficialServer.IsOfficialRegion);

    [HarmonyPatch(typeof(InnerNetServer), nameof(InnerNetServer.StartAsLocalServer)), HarmonyPrefix]
    private static void StartAsLocalServerPrefix() => Set(false);

    private static void ForSearch() => Set(Main.OnlyTohlLobbies.Value && OfficialServer.IsOfficialRegion);

    [HarmonyPatch(typeof(FindAGameManager), nameof(FindAGameManager.Start)), HarmonyPrefix]
    private static void FindAGameStartPrefix() => ForSearch();

    [HarmonyPatch(typeof(CurrentModRegistration), nameof(CurrentModRegistration.UpdateFilterSetWithModRegistrationSettings))]
    private static class FilterSetPatch
    {
        private static void Prefix()
        {
            if (UnityEngine.Object.FindObjectOfType<FindAGameManager>() != null) ForSearch();
        }

        private static void Postfix(GameFilterSet __0)
        {
            try
            {
                var filters = __0?.Filters;
                if (filters == null) return;
                for (int i = filters.Count - 1; i >= 0; i--)
                {
                    var f = filters[i];
                    if (f != null && f.OptionType == GameFilter.FILTER_TYPE_MOD && f.SubFilter == null) filters.RemoveAt(i);
                }
            }
            catch (Exception e)
            {
                Logger.Warn($"mod の条件の掃除に失敗: {e.Message}", "ModRegistration");
            }
        }
    }
}
