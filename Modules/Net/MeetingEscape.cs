using System;
using System.Collections.Generic;
using HarmonyLib;
using Hazel;
using InnerNet;
using TownOfHostL.Attributes;
using AmongUs.GameOptions;
using TownOfHostL.Roles.Core;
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
/// 本人だけ追放の演出を先に終えるので、演出の終わりの試合終了の判定を本人の画面の頭数で通す (PrepareView)。
/// </summary>
public static class MeetingEscape
{
    // 閉じてから追放の演出が終わるまで (実機で約 10 秒)。視界はその後に戻す
    private const float CutsceneSeconds = 11f;

    private sealed class Escaper
    {
        public Vector2 LastPos;
        public ushort LastSeq;
        public bool HasPos;
        // 本人の画面で一時的に役職を変えて見せた人 (会議の後で生きている時の見え方へ戻す)
        public List<PlayerControl> Dummies = new();
    }

    private static readonly Dictionary<byte, Escaper> escapers = new();
    private static int escapeSerial = -1;

    [GameModuleInitializer]
    public static void Init()
    {
        escapers.Clear();
        escapeSerial = -1;
    }

    /// <summary>今の会議を抜けた人か (前の会議の記録が残っていても、今の会議の物でなければ数えない)</summary>
    public static bool HasEscaped(byte playerId) => escapeSerial == MeetingStates.Serial && escapers.ContainsKey(playerId);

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
            escapeSerial = MeetingStates.Serial;
        }
        if (!CanEscape(pc)) return false;
        var escaper = new Escaper();
        if (!PrepareView(pc, escaper.Dummies)) return false;
        var meeting = MeetingHud.Instance;
        int clientId = pc.GetClientId();
        var client = AmongUsClient.Instance;
        escapers[pc.PlayerId] = escaper;
        // コマンド隠しは本人の画面で他の人を死亡扱いにしている。そのまま演出の締めを迎えると、本人の画面の頭数で試合が終わったとみなされて
        // 画面が黒いまま残るので、閉じる前に本物の生死へ戻す (この会議の残りは隠しの相手から外れる)
        ChatShield.ReleaseForEscape(pc);
        FirstMeetingChatBlock.ReleaseForEscape(pc);
        var w = client.StartRpcImmediately(meeting.NetId, (byte)RpcCalls.CloseMeeting, SendOption.Reliable, clientId);
        client.FinishRpcImmediately(w);
        Logger.Info($"{pc.GetNameWithRole()} を会議から抜けさせる", nameof(MeetingEscape));

        byte id = pc.PlayerId;
        // 演出の間に誰かが撃たれる・抜けると頭数が崩れるので、終わりまで見張る
        SoloExile.Begin(pc, escaper.Dummies, new(), inMeeting: true);
        _ = new LateTask(() =>
        {
            SoloExile.End(id);
            if (!escapers.ContainsKey(id) || !GameStates.IsMeeting) return;
            var p = Utils.GetPlayerById(id);
            if (p == null || !p.IsAlive()) return;
            PlayerState.GetByPlayerId(id).IsBlackOut = false;
            p.MarkDirtySettings();
        }, CutsceneSeconds, "MeetingEscape.Vision");
        return true;
    }

    /// <summary>
    /// 本編は追放の演出の終わり (ExileController.WrapUp) で、本人の手元の頭数で死亡による試合終了 (IsGameOverDueToDeath:
    /// 生きたキル役が 0 人か、生きたクルー以下でない) と判定すると、操作と HUD を戻さずに試合の終わりを待つ (画面が黒いまま)。
    /// 会議の終わりなら暗転対策が身代わりを配るが、抜ける時は本人だけが先に演出を終えるので、本人の画面の頭数をここでそろえる。
    /// そろえられない (生きている人が少なすぎる) 時は false
    /// </summary>
    /// <param name="extraCrew">本人の画面でだけ生きているクルーに見せている人数 (死んだ人を一時的に生きて見せた分)</param>
    internal static bool PrepareView(PlayerControl pc, List<PlayerControl> dummies, int extraCrew = 0)
    {
        var alive = new List<PlayerControl>();
        foreach (var t in Main.AllAlivePlayerControls)
            // 一時の幽霊は、本編のクライアントの手元では死んだ人なので数えない (身代わりにもできない)
            if (t != null && t.Data != null && !t.Data.Disconnected && !TempGhost.IsGhost(t)) alive.Add(t);
        var killers = alive.FindAll(t => RoleView.IsKillerRole(RoleView.Screen(t, pc)));
        int crew = alive.Count - killers.Count + extraCrew;

        var plan = new List<(PlayerControl target, RoleTypes role)>();
        if (killers.Count == 0)
        {
            // 本当のインポスター陣営の人を優先して身代わりにする (会議の終わりの暗転対策と同じ選び方)
            var dummy = alive.Find(t => t.PlayerId != pc.PlayerId && t.Is(CustomRoleTypes.Impostor))
                        ?? alive.Find(t => t.PlayerId != pc.PlayerId);
            if (dummy == null) return false;
            plan.Add((dummy, RoleTypes.Impostor));
            killers.Add(dummy);
            crew--;
        }
        // キル役が生きたクルー以上に見えるなら、本人以外のキル役を 1 人だけ残してクルーに見せる
        foreach (var k in killers.ToArray())
        {
            if (killers.Count < crew) break;
            if (k.PlayerId == pc.PlayerId || killers.Count <= 1) continue;
            plan.Add((k, RoleTypes.Crewmate));
            killers.Remove(k);
            crew++;
        }
        if (killers.Count == 0 || killers.Count >= crew) return false;
        if (plan.Count == 0) return true;

        var sender = CustomRpcSender.Create("MeetingEscape.View", SendOption.Reliable);
        sender.StartMessage(pc.GetClientId());
        foreach (var (target, role) in plan)
        {
            sender.WriteSetRole(target, pc, role, transient: true);
            if (!dummies.Contains(target)) dummies.Add(target);
        }
        sender.EndMessage();
        sender.SendMessage();
        return true;
    }

    // 会議の画面がある間 (本人の歩きはホストへ届き続ける)、ホストの手元の位置と歩きの番号を控える。
    // 会議の画面が消えた後はホストの手元でも会議明けの配置で位置が書き換わるので、ここの値を使う
    [HarmonyPatch(typeof(MeetingHud), nameof(MeetingHud.Update))]
    [TownOfHostL.Core.Modes.PatchBundle(TownOfHostL.Core.Modes.PatchBundles.Standard)]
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

    // 追放の演出の終わりは客ごとに少しずれる。遅い客の会議明けの配置が済んでから位置を戻す
    private const float AfterExileDelay = 1.5f;

    /// <summary>追放の演出の終わり (ホストの会議明けの配置の後) に呼ぶ。exiled は暗転対策で伏せる前の本当の追放者</summary>
    public static void AfterExile(NetworkedPlayerInfo exiled)
    {
        if (!AmongUsClient.Instance.AmHost) return;
        if (escapers.Count == 0) return;
        var list = new List<(byte id, Escaper e)>();
        foreach (var (id, e) in escapers) list.Add((id, e));
        escapers.Clear();
        // 暗転対策で追放者を伏せた会議では、追放の締めで追放者の死を全員へ送り直すので、ここでは送らない
        if (AntiBlackout.OverrideExiledPlayer) exiled = null;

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
        if (pc == null || pc.Data == null || pc.Data.Disconnected || GameEndChecker.BlocksRoleSend) return;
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
        // 抜ける時に一時的に変えて見せた役職を、生きている時の見え方へ戻す (死んだ人は幽霊の役職が届いている)
        foreach (var t in e.Dummies)
        {
            if (t == null || t.Data == null || t.Data.Disconnected || !t.IsAlive()) continue;
            RoleView.SendIfChanged(t, pc, RoleView.Living(t, pc));
        }

        bool snap = e.HasPos && pc.IsAlive() && pc.NetTransform != null && pc.NetTransform.lastSequenceId == e.LastSeq;
        if (snap) ExtendedPlayerControl.SendSnapTo(pc.NetTransform, e.LastPos);
        Logger.Info($"{pc.GetNameWithRole()} の会議明けを合わせる (追放: {exiledPc?.GetNameWithRole() ?? "なし"}・位置の戻し: {snap})", nameof(MeetingEscape));
    }
}
