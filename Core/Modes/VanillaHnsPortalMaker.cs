using System;
using System.Collections.Generic;
using HarmonyLib;
using TownOfHostL.Modules.Net;
using TownOfHostL.Roles.Core;
using UnityEngine;

namespace TownOfHostL.Core.Modes;

/// <summary>
/// 本編のかくれんぼのポータルメーカー。ペットをかわいがった場所に印 (CNO) を置き、2 つ置くと印どうしがつながる。
/// 誰でも (鬼も) 片方の印に乗るともう片方へ飛ぶ。飛んだ人は、一度印から降りて、少し時間がたつまでもう一度は飛ばない
/// (降りるのを待たないと、着いた印の上に立っているだけで行き来させられる)。
/// 印は置き直さない (1 試合に 2 つまで)。
/// </summary>
[PatchBundle(PatchBundles.VanillaHideAndSeek)]
public static class VanillaHnsPortalMaker
{
    // 濃い紫の枠に桃色の扉 (4×6 マス)。
    // 絵は Endless Host Roles (Gurge44, GPL-3.0) の CustomNetObject.Portal から (Gurge44/EndlessHostRoles@97aa6333)
    private const string PortalSprite = "<size=70%><line-height=97%><cspace=0.16em><mark=#2b006b>WWWW</mark>\n<mark=#2b006b>W</mark><mark=#fa69ff>WW</mark><mark=#2b006b>W</mark>\n<mark=#2b006b>W</mark><mark=#fa69ff>WW</mark><mark=#2b006b>W</mark>\n<mark=#2b006b>W</mark><mark=#fa69ff>WW</mark><mark=#2b006b>W</mark>\n<mark=#2b006b>W</mark><mark=#fa69ff>WW</mark><mark=#2b006b>W</mark>\n<mark=#2b006b>WWWW";
    // 2 つ目の印は 1 つ目からこれより離す (近すぎると飛んだ先で踏み直す)
    private const float MinPortalDistance = 4f;
    private const float EnterRange = 1f;
    private const float TeleportCooldown = 5f;
    private const float CheckInterval = 0.1f;

    private static readonly List<CustomNetObject> portals = new();
    private static readonly Dictionary<byte, float> lastTeleportAt = new();
    // 印の上に立っていて、降りるまで飛ばさない人
    private static readonly HashSet<byte> mustStepOff = new();
    private static float nextCheckAt;

    public static void Reset()
    {
        // CNO は試合の終わりに CustomNetObject の側で消える。ここは参照を捨てるだけ
        portals.Clear();
        lastTeleportAt.Clear();
        mustStepOff.Clear();
    }

    /// <summary>ペットをかわいがった時 (ホストのみ)。入口と連打の間引きは Modules/PetAbility</summary>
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
        // 置いた人は印の上に立っているので、つながった瞬間に飛ばないよう降りるのを待つ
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

            // TOHL の通常の送信の数え口 (Standard の束) は休んでいるので、ここで払う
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
            // 1 フレームに 1 回だけ回す
            if (__instance != PlayerControl.LocalPlayer || !AmongUsClient.Instance.AmHost || GameSession.Current == null) return;
            try { Check(); }
            catch (Exception ex) { Logger.Exception(ex, "VanillaHnsPortalMaker"); }
        }
    }
}
