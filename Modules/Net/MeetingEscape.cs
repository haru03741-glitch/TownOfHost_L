using System;
using System.Collections.Generic;
using HarmonyLib;
using Hazel;
using InnerNet;
using TownOfHostL.Attributes;
using UnityEngine;

namespace TownOfHostL.Modules.Net;

/// <summary>
/// 会議の途中で、1 人だけを会議から抜けさせて船内へ戻す (本編の客にも効く)。
///
/// 本人の手元の会議の画面に CloseMeeting を送ると、本人だけ「誰も追放されなかった」の演出を経てタスクの場面へ戻り、
/// 会議が続いている間も歩いてタスクをこなせる (ホストは完了を普通に受ける)。
/// 抜けた人は本当の会議の終わりを見ないので、ホストが後から次の 3 つを本人と周りへ合わせる。
///  - 通報の暗転 (視界 0) を本人だけ解く。演出が終わってから送る
///  - 追放された人の死 (本編は各自の手元で追放の演出の終わりに死なせる) を本人へ送る
///  - 会議明けの配置は各自の手元で行うので、周りの画面で本人がテーブル脇に置かれる。本人が動いていなければ元の位置へ戻す
/// 演出の間 (閉じてから約 10 秒) に本人へ SnapTo を送ると、本人の画面が黒いまま戻らなくなる (2026-11-29 実機)。
/// </summary>
public static class MeetingEscape
{
    // 閉じてから追放の演出が終わるまで (実機で約 10 秒) より少し長く待つ
    private const float CutsceneSeconds = 11f;

    private sealed class Escaper
    {
        public Vector2 LastPos;
        public ushort LastSeq;
        public bool HasPos;
    }

    private static readonly Dictionary<byte, Escaper> escapers = new();
    private static NetworkedPlayerInfo exiledThisMeeting;
    private static int escapeSerial = -1;

    [GameModuleInitializer]
    public static void Init()
    {
        escapers.Clear();
        exiledThisMeeting = null;
        escapeSerial = -1;
    }

    public static bool HasEscaped(byte playerId) => escapers.ContainsKey(playerId);

    /// <summary>抜けさせられるか (ホスト自身・切断した人・CNO は不可)</summary>
    public static bool CanEscape(PlayerControl pc)
        => AmongUsClient.Instance.AmHost && MeetingHud.Instance && pc && !pc.AmOwner && pc.Data != null && !pc.Data.Disconnected
           && !TownOfHostL.Core.CustomNetObject.Is(pc) && pc.GetClientId() >= 0 && !escapers.ContainsKey(pc.PlayerId);

    public static bool Escape(PlayerControl pc)
    {
        // 天秤会議のように、その日の終わりの処理を通らずに次の会議が開いた時は、前の会議の記録を捨てる
        if (escapeSerial != MeetingStates.Serial)
        {
            escapers.Clear();
            exiledThisMeeting = null;
            escapeSerial = MeetingStates.Serial;
        }
        if (!CanEscape(pc)) return false;
        var meeting = MeetingHud.Instance;
        int clientId = pc.GetClientId();
        var client = AmongUsClient.Instance;
        var w = client.StartRpcImmediately(meeting.NetId, (byte)RpcCalls.CloseMeeting, SendOption.Reliable, clientId);
        client.FinishRpcImmediately(w);
        escapers[pc.PlayerId] = new Escaper();
        Logger.Info($"{pc.GetNameWithRole()} を会議から抜けさせる", nameof(MeetingEscape));

        byte id = pc.PlayerId;
        _ = new LateTask(() =>
        {
            if (!escapers.ContainsKey(id) || !GameStates.IsMeeting) return;
            var p = Utils.GetPlayerById(id);
            if (p == null || !p.IsAlive()) return;
            PlayerState.GetByPlayerId(id).IsBlackOut = false;
            p.MarkDirtySettings();
        }, CutsceneSeconds, "MeetingEscape.Vision");
        return true;
    }

    // 会議の画面がある間 (本人の歩きはホストへ届き続ける)、ホストの手元の位置と歩きの番号を控える。
    // 会議の画面が消えた後はホストの手元でも会議明けの配置で位置が書き換わるので、ここの値を使う
    [HarmonyPatch(typeof(MeetingHud), nameof(MeetingHud.Update))]
    private static class TrackPatch
    {
        public static void Postfix()
        {
            if (escapers.Count == 0 || !AmongUsClient.Instance.AmHost) return;
            foreach (var (id, e) in escapers)
            {
                var pc = Utils.GetPlayerById(id);
                if (pc == null || pc.NetTransform == null) continue;
                e.LastPos = pc.transform.position;
                e.LastSeq = pc.NetTransform.lastSequenceId;
                e.HasPos = true;
            }
        }
    }

    [HarmonyPatch(typeof(MeetingHud), nameof(MeetingHud.VotingComplete))]
    private static class ExiledPatch
    {
        public static void Postfix([HarmonyArgument(1)] NetworkedPlayerInfo exiled)
        {
            if (AmongUsClient.Instance.AmHost) exiledThisMeeting = exiled;
        }
    }

    // 追放の演出の終わりは客ごとに少しずれる。遅い客の会議明けの配置が済んでから位置を戻す
    private const float AfterExileDelay = 1.5f;

    /// <summary>追放の演出の終わり (ホストの会議明けの配置の後) に呼ぶ</summary>
    public static void AfterExile()
    {
        if (!AmongUsClient.Instance.AmHost) return;
        if (escapers.Count == 0) { exiledThisMeeting = null; return; }
        var list = new List<(byte id, Escaper e)>();
        foreach (var (id, e) in escapers) list.Add((id, e));
        var exiled = exiledThisMeeting;
        escapers.Clear();
        exiledThisMeeting = null;

        // 追放の死の書き換え (暗転対策の身代わり) を戻した後に送る
        _ = new LateTask(() => AntiBlackout.RunAfterRevert(() =>
        {
            foreach (var (id, e) in list)
            {
                try { Fix(id, e, exiled); }
                catch (Exception ex) { Logger.Exception(ex, nameof(MeetingEscape)); }
            }
        }), AfterExileDelay, "MeetingEscape.AfterExile");
    }

    private static void Fix(byte id, Escaper e, NetworkedPlayerInfo exiled)
    {
        var pc = Utils.GetPlayerById(id);
        if (pc == null || pc.Data == null || pc.Data.Disconnected) return;
        int clientId = pc.GetClientId();
        if (clientId < 0) return;
        var client = AmongUsClient.Instance;

        // 追放された人を、本人の手元でも死なせる (本人が追放された時は本人が幽霊になる)
        var exiledPc = exiled != null ? exiled.Object : null;
        if (exiledPc != null)
        {
            var w = client.StartRpcImmediately(exiledPc.NetId, (byte)RpcCalls.Exiled, SendOption.Reliable, clientId);
            client.FinishRpcImmediately(w);
        }

        // 会議の後に本人が一度も歩いていなければ、周りの画面とホストの手元で本人が会議明けの場所に置かれたまま。
        // 本人の位置 (会議の画面が消える直前の値) へ戻す。歩いていれば、その歩きの電文で周りも合っている
        bool snap = e.HasPos && pc.IsAlive() && pc.NetTransform != null && pc.NetTransform.lastSequenceId == e.LastSeq;
        if (snap) ExtendedPlayerControl.SendSnapTo(pc.NetTransform, e.LastPos);
        Logger.Info($"{pc.GetNameWithRole()} の会議明けを合わせる (追放: {exiledPc?.GetNameWithRole() ?? "なし"}・位置の戻し: {snap})", nameof(MeetingEscape));
    }
}
