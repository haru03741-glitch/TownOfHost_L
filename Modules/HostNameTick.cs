using System;
using HarmonyLib;
using TownOfHostL.Core.Modes;
using UnityEngine;

namespace TownOfHostL.Modules;

/// <summary>
/// ホストが 0.5 秒ごとに名前を合わせる (準備OK の印・モデレーターの印・開発者の目印と、ホストの名前の部屋の行)。
/// 通常モードでは試合中も合わせる (名前の後ろの印)。本編のかくれんぼの試合中は名前に触らない
/// </summary>
[HarmonyPatch(typeof(PlayerControl), nameof(PlayerControl.FixedUpdate))]
[PatchBundle(PatchBundles.Host)]
static class HostNameTick
{
    private static float timer;

    public static void Postfix(PlayerControl __instance)
    {
        // 人数分呼ばれるので、軽い確認から先に見る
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
