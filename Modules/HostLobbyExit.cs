using System;
using HarmonyLib;
using InnerNet;
using TownOfHostL.Core.Modes;
using TownOfHostL.Modules.Net;

namespace TownOfHostL.Modules;

/// <summary>
/// ホストがロビーで自分で抜ける時の後始末。部屋は本編の客の誰かが引き継ぐが、その人は TOHL が客へ送った仮の状態を知らず戻せない。
/// 抜ける前に戻しを送る: コマンド隠し (他の人の PlayerInfo)・ロビーの変身・名前の目印。
/// 送った直後に切ると後ろの送信が届かない (2026-12-18 手元の鯖で 10 台: 2 台は誰も戻らず、4 台は 1 人欠けた) ので、
/// 抜けるボタンの時は 1 秒待ってから抜ける。AU を閉じる時 (Destroy) は待てないので送るだけ。落ちた時は送れない
/// </summary>
public static class HostLobbyExit
{
    const string Tag = "HostLobbyExit";
    const float Delay = 1f;
    /// <summary>戻しを送って抜けるのを待っている (この間は仮の状態をかけ直さない)</summary>
    public static bool Pending { get; private set; }

    static bool SendRestores()
    {
        if (!AmongUsClient.Instance || !AmongUsClient.Instance.AmHost || !GameStates.IsLobby || AmongUsClient.Instance.IsGameStarted) return false;
        var sent = false;
        try { sent |= ChatShield.SendRestoreForExit(); } catch (Exception ex) { Logger.Exception(ex, Tag); }
        try { sent |= LobbyShapeshift.RevertAllForExit(); } catch (Exception ex) { Logger.Exception(ex, Tag); }
        try
        {
            // 名前の目印は送った数が分からないので、戻しを送った時だけ待ちに乗せる (目印だけなら待たない)
            DevTag.RemoveAll();
        }
        catch (Exception ex) { Logger.Exception(ex, Tag); }
        return sent;
    }

    [PatchBundle(PatchBundles.Core)]
    [HarmonyPatch(typeof(AmongUsClient), nameof(AmongUsClient.ExitGame))]
    static class ExitPatch
    {
        public static bool Prefix([HarmonyArgument(0)] DisconnectReasons reason)
        {
            if (Pending) return true;
            try
            {
                if (!SendRestores()) return true;
                Pending = true;
                Logger.Info($"抜ける前に戻しを送った。{Delay} 秒後に抜ける", Tag);
                _ = new LateTask(() =>
                {
                    try { if (AmongUsClient.Instance && AmongUsClient.Instance.GameState != InnerNetClient.GameStates.NotJoined) AmongUsClient.Instance.ExitGame(reason); }
                    finally { Pending = false; }
                }, Delay, "HostLobbyExit.ExitAfterRestore", true);
                return false;
            }
            catch (Exception ex)
            {
                Logger.Exception(ex, Tag);
                Pending = false;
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
            try { if (reason is DisconnectReasons.ExitGame or DisconnectReasons.Destroy) SendRestores(); }
            catch (Exception ex) { Logger.Exception(ex, Tag); }
        }
    }
}
