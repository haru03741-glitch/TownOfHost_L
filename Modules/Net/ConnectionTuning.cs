// Based on TownOfHost-hamo Modules/ConnectionTuning.cs
using System;
using HarmonyLib;
using Hazel.Udp;
using InnerNet;
using UnityEngine;

namespace TownOfHostL.Modules.Net;

/// 鯖との接続が少し止まっただけで切れないよう、切断と決めるまでの待ちを延ばす (TownOfHost-hamo と同じ)。
public static class ConnectionTuning
{
    const string Tag = "ConnectionTuning";
    const int MissingPingsUntilDisconnect = 20;
    const int DisconnectTimeoutMs = 20000;

    static IntPtr lastTuned;
    static float nextCheckAt;

    public static void Apply()
    {
        try
        {
            var conn = AmongUsClient.Instance ? AmongUsClient.Instance.connection : null;
            if (conn == null) return;
            var udp = conn.TryCast<UdpConnection>();
            if (udp == null) return;
            if (lastTuned == udp.Pointer
                && udp._MissingPingsUntilDisconnect_k__BackingField >= MissingPingsUntilDisconnect
                && udp.DisconnectTimeoutMs >= DisconnectTimeoutMs) return;
            if (udp._MissingPingsUntilDisconnect_k__BackingField < MissingPingsUntilDisconnect)
                udp._MissingPingsUntilDisconnect_k__BackingField = MissingPingsUntilDisconnect;
            if (udp.DisconnectTimeoutMs < DisconnectTimeoutMs)
                udp.DisconnectTimeoutMs = DisconnectTimeoutMs;
            lastTuned = udp.Pointer;
            Logger.Info($"切断までの待ちを延ばしました (生存確認 {MissingPingsUntilDisconnect} 回・返事待ち {DisconnectTimeoutMs / 1000} 秒)", Tag);
        }
        catch (Exception e)
        {
            Logger.Warn($"接続の設定を変えられない: {e.Message}", Tag);
        }
    }

    [TownOfHostL.Core.Modes.PatchBundle(TownOfHostL.Core.Modes.PatchBundles.Core)]
    [HarmonyPatch(typeof(AmongUsClient), nameof(AmongUsClient.OnGameJoined))]
    static class GameJoinedPatch
    {
        public static void Postfix() => Apply();
    }

    [TownOfHostL.Core.Modes.PatchBundle(TownOfHostL.Core.Modes.PatchBundles.Core)]
    [HarmonyPatch(typeof(InnerNetClient), nameof(InnerNetClient.FixedUpdate))]
    static class FixedUpdatePatch
    {
        public static void Postfix()
        {
            if (Time.realtimeSinceStartup < nextCheckAt) return;
            nextCheckAt = Time.realtimeSinceStartup + 2f;
            Apply();
        }
    }
}
