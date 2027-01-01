using System;
using System.Collections.Generic;
using HarmonyLib;
using TownOfHostL.Modules.Net;
using TownOfHostL.Roles.Core;
using UnityEngine;

namespace TownOfHostL.Core.Modes;

[PatchBundle(PatchBundles.VanillaHideAndSeek)]
public static class VanillaHnsPortalMaker
{
    private static string PortalSprite => TownOfHostL.Modules.ArtStyles.PortalArt("#206", "#B4F", "#FBF", CustomRoles.HASPortalMaker);
    private const float MinPortalDistance = 4f;
    private const float EnterRange = 1f;
    private const float TeleportCooldown = 5f;
    private const float CheckInterval = 0.1f;

    private static readonly List<CustomNetObject> portals = new();
    private static readonly Dictionary<byte, float> lastTeleportAt = new();
    private static readonly HashSet<byte> mustStepOff = new();
    private static float nextCheckAt;

    public static void Reset()
    {
        portals.Clear();
        lastTeleportAt.Clear();
        mustStepOff.Clear();
    }

    internal static void OnPet(PlayerControl pc)
    {
        if (!pc || pc.Data == null || pc.Data.IsDead || CustomNetObject.Is(pc)) return;
        if (VanillaHideAndSeekRoles.RoleOf(pc.PlayerId) != CustomRoles.HASPortalMaker || VanillaHnsRoleSwap.IsSeeker(pc)) return;
        if (portals.Count >= 2) return;
        Vector2 pos = pc.GetTruePosition();
        if (portals.Count == 1 && Vector2.Distance(portals[0].Position, pos) < MinPortalDistance) return;
        var portal = CustomNetObject.Create(PortalSprite, pos, CustomNetObject.ColorPurple);
        if (portal == null) return;
        portals.Add(portal);
        mustStepOff.Add(pc.PlayerId);
        Logger.Info($"{pc.Data.PlayerName} が印 {portals.Count} を置きました: {pos}", "VanillaHnsPortalMaker");
    }

    private static void Check()
    {
        if (portals.Count < 2 || !portals[0].IsLive || !portals[1].IsLive) return;
        float now = Time.realtimeSinceStartup;
        if (now < nextCheckAt) return;
        nextCheckAt = now + CheckInterval;

        foreach (var pc in Players.All)
        {
            if (!pc || pc.Data == null || pc.Data.IsDead || pc.Data.Disconnected || CustomNetObject.Is(pc)) continue;
            if (pc.inVent || pc.onLadder || pc.inMovingPlat || VanillaHnsFreeze.IsFrozen(pc.PlayerId)) continue;

            Vector2 pos = pc.GetTruePosition();
            int near = Vector2.Distance(portals[0].Position, pos) <= EnterRange ? 0
                : Vector2.Distance(portals[1].Position, pos) <= EnterRange ? 1 : -1;
            if (near < 0)
            {
                mustStepOff.Remove(pc.PlayerId);
                continue;
            }
            if (mustStepOff.Contains(pc.PlayerId)) continue;
            if (lastTeleportAt.TryGetValue(pc.PlayerId, out var last) && now - last < TeleportCooldown) continue;

            if (!SnapToBudget.CanSend()) return;
            ExtendedPlayerControl.SendSnapTo(pc.NetTransform, portals[1 - near].Position);
            SnapToBudget.Record();
            lastTeleportAt[pc.PlayerId] = now;
            mustStepOff.Add(pc.PlayerId);
            Logger.Info($"{pc.Data.PlayerName} が印 {near + 1} から印 {2 - near} へ飛びました", "VanillaHnsPortalMaker");
        }
    }

    [HarmonyPatch(typeof(PlayerControl), nameof(PlayerControl.FixedUpdate))]
    private static class CheckPatch
    {
        public static void Postfix(PlayerControl __instance)
        {
            if (__instance != PlayerControl.LocalPlayer || !AmongUsClient.Instance.AmHost || GameSession.Current == null || VanillaHnsMeeting.Active) return;
            try { Check(); }
            catch (Exception ex) { Logger.Exception(ex, "VanillaHnsPortalMaker"); }
        }
    }
}
