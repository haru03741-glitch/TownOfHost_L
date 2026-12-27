using System;
using HarmonyLib;
using TownOfHostL.Core.Modes;
using UnityEngine;

namespace TownOfHostL.Modules;

[HarmonyPatch(typeof(PlayerControl), nameof(PlayerControl.FixedUpdate))]
[PatchBundle(PatchBundles.Host)]
static class HostNameTick
{
    private static float timer;

    public static void Postfix(PlayerControl __instance)
    {
        if (!AmongUsClient.Instance || !AmongUsClient.Instance.AmHost || !__instance || !__instance.AmOwner) return;
        timer -= Time.fixedDeltaTime;
        if (timer > 0f) return;
        timer = 0.5f;
        try
        {
            ReadyCheck.Update();
            LobbyShapeshift.Update();
            if (!PatchBundleSet.StandardLive && (!GameStates.IsLobby || AmongUsClient.Instance.IsGameStarted)) return;
            Utils.ApplySuffix();
            DevTag.UpdateGuests();
        }
        catch (Exception ex) { Logger.Exception(ex, nameof(HostNameTick)); }
    }
}
