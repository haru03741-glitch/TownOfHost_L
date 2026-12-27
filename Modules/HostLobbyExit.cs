using System;
using HarmonyLib;
using InnerNet;
using TownOfHostL.Core.Modes;
using TownOfHostL.Modules.Net;
using UnityEngine;

namespace TownOfHostL.Modules;

public static class HostLobbyExit
{
    const string Tag = "HostLobbyExit";
    const float Settle = 1f;
    const float MaxWait = 8f;
    const float Poll = 0.25f;
    static float pendingUntil = -1f;
    public static bool Pending => pendingUntil >= 0f && Time.realtimeSinceStartup < pendingUntil;

    static bool CanRestore() => AmongUsClient.Instance && AmongUsClient.Instance.AmHost && GameStates.IsLobby && !AmongUsClient.Instance.IsGameStarted;

    [PatchBundle(PatchBundles.Core)]
    [HarmonyPatch(typeof(AmongUsClient), nameof(AmongUsClient.ExitGame))]
    static class ExitPatch
    {
        public static bool Prefix([HarmonyArgument(0)] DisconnectReasons reason)
        {
            if (Pending) return true;
            try
            {
                if (!CanRestore()) return true;
                var sent = ChatShield.SendRestoreForExit(wait: true);
                sent |= LobbyShapeshift.RevertAllForExit(wait: true, out _);
                if (!sent) return true;
                var start = Time.realtimeSinceStartup;
                pendingUntil = start + MaxWait + Settle + 1f;
                Logger.Info("抜ける前に戻しを送る。出し終わってから抜ける", Tag);
                void Check()
                {
                    var waited = Time.realtimeSinceStartup - start;
                    if ((ChatShield.HasPendingShows || LobbyShapeshift.HasPending) && waited < MaxWait)
                    {
                        _ = new LateTask(Check, Poll, "", true);
                        return;
                    }
                    _ = new LateTask(() =>
                    {
                        try
                        {
                            Logger.Info($"戻しを出し終えた ({waited:0.0} 秒)。抜ける", Tag);
                            if (AmongUsClient.Instance && AmongUsClient.Instance.GameState != InnerNetClient.GameStates.NotJoined) AmongUsClient.Instance.ExitGame(reason);
                        }
                        finally { pendingUntil = -1f; }
                    }, Settle, "HostLobbyExit.ExitAfterRestore", true);
                }
                _ = new LateTask(Check, Poll, "", true);
                return false;
            }
            catch (Exception ex)
            {
                Logger.Exception(ex, Tag);
                pendingUntil = -1f;
                return true;
            }
        }
    }

    [PatchBundle(PatchBundles.Core)]
    [HarmonyPatch(typeof(InnerNetClient), nameof(InnerNetClient.DisconnectInternal))]
    static class QuitPatch
    {
        public static void Prefix([HarmonyArgument(0)] DisconnectReasons reason)
        {
            try
            {
                if (reason is not (DisconnectReasons.ExitGame or DisconnectReasons.Destroy) || !CanRestore()) return;
                ChatShield.SendRestoreForExit(wait: false);
                LobbyShapeshift.RevertAllForExit(wait: false, out _);
            }
            catch (Exception ex) { Logger.Exception(ex, Tag); }
        }
    }
}
