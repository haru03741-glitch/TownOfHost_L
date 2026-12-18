using System;
using HarmonyLib;
using InnerNet;
using TownOfHostL.Core.Modes;
using TownOfHostL.Modules.Net;
using UnityEngine;

namespace TownOfHostL.Modules;

/// <summary>
/// ホストがロビーで自分で抜ける時の後始末。部屋は本編の客の誰かが引き継ぐが、その人は TOHL が客へ送った仮の状態を知らず戻せない。
/// 抜ける前に戻しを送る: コマンド隠し (他の人の PlayerInfo)・ロビーの変身。
/// 戻しは普段と同じ間引きで出し (全員分を同じフレームに出すと 15 人で 20KB ほどの山になる)、出し終わって 1 秒待ってから抜ける
/// (送った直後に切ると後ろの送信が届かない。2026-12-18 手元の鯖で 10 台: 2 台は誰も戻らず、4 台は 1 人欠けた)。
/// AU を閉じる時 (Destroy) は待てないので、今すぐ全部送るだけ。落ちた時は送れない。名前の目印は見た目だけなので外さない
/// </summary>
public static class HostLobbyExit
{
    const string Tag = "HostLobbyExit";
    // 出し終わってから抜けるまでの間
    const float Settle = 1f;
    // 送りすぎの秒が続いても、これより長くは待たせない
    const float MaxWait = 8f;
    const float Poll = 0.25f;
    // 待ちの終わり。LateTask がまとめて捨てられても印が残り続けないよう、時刻で持つ
    static float pendingUntil = -1f;
    /// <summary>戻しを送って抜けるのを待っている (この間は仮の状態をかけ直さない)</summary>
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
