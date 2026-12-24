using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using Hazel;
using InnerNet;
using TownOfHostL.Core;
using TownOfHostL.Core.Modes;
using TownOfHostL.Modules.Net;
using TownOfHostL.Roles.Core;
using UnityEngine;

namespace TownOfHostL.Modules;

// 分身をその場で倒れさせて、本物と同じ死体を残す (ホストだけが動かす)。
// 分身は地図の外で支度し、客ごとに 1 つの包みで「死体の所へ寄せる → PlayerId を姿を借りる人の物にする → 自分で自分をキル → 元へ戻す」を送るので、
// 立っている姿は映らず、誰がキルしたようにも見えない。通報は届いた時に Reported が決める。
public sealed partial class DecoyClone
{
    // 出せるまで待つ時間の上限 (イントロ・会議明けの待ちを含む)
    private const float FallTimeout = 30f;

    public enum ReportReply
    {
        /// <summary>何も起こさず、死体も残す</summary>
        Ignore,
        /// <summary>会議は開かず、死体を消す</summary>
        Erase,
        /// <summary>本物の死体と同じように会議を開く</summary>
        Open,
    }

    public sealed class FallenBody
    {
        internal byte OwnerId;
        // 姿を借りた本人の画面でだけ使う、別の人 (自分の死体は自分で通報できないため)。いなければ MaxValue
        internal byte AltId = byte.MaxValue;
        internal CustomNetObject Cno;
        internal Body Body;
        internal float Deadline;

        public Vector2 Position { get; internal set; }
        /// <summary>死体になった</summary>
        public bool IsDown => Body != null;
        public bool IsGone { get; internal set; }
        /// <summary>通報された時に、どうするかを返す</summary>
        public Func<PlayerControl, ReportReply> Reported { get; set; }

        /// <summary>消す。まだ倒れていなければ、出すのをやめる</summary>
        public void Remove()
        {
            if (IsGone) return;
            IsGone = true;
            falls.Remove(this);
            // 倒れた後の体は、演出が終わってから DropCno が消す
            if (!IsDown) { Cno.Despawn(); return; }
            var body = Body;
            float wait = BodySettle - (Time.realtimeSinceStartup - body.At);
            if (wait > 0f) new LateTask(() => Erase(body), wait, "DecoyBodyErase");
            else Erase(body);
        }

        // もう通報した人。本編の客の画面では、一度押した死体の通報ボタンは二度と光らない
        private readonly HashSet<byte> reporters = new();
        internal bool CanReport(byte playerId) => !IsGone && !reporters.Contains(playerId);

        internal ReportReply Answer(PlayerControl reporter)
            => IsGone || !reporters.Add(reporter.PlayerId) || Reported == null ? ReportReply.Ignore : Reported(reporter);
    }

    // 倒れるのを待っている物
    private static readonly List<FallenBody> falls = new();

    /// <summary>
    /// <paramref name="model"/> の死体に見える物を <paramref name="position"/> (立っている人の位置) に置く。
    /// <paramref name="forModel"/> は、本人の画面でだけ代わりに使う人。出せない時は null
    /// </summary>
    public static FallenBody DropBody(PlayerControl model, PlayerControl forModel, Vector2 position)
    {
        if (!AmongUsClient.Instance.AmHost || GameStates.InMeetingUntilRevert || model == null || model.Data == null) return null;
        var cno = CustomNetObject.CreateClone(model, StuntSpot);
        if (cno == null) return null;
        var fall = new FallenBody
        {
            OwnerId = model.PlayerId,
            AltId = forModel != null ? forModel.PlayerId : byte.MaxValue,
            Cno = cno,
            Position = position,
            Deadline = Time.realtimeSinceStartup + FallTimeout,
        };
        falls.Add(fall);
        CustomRoleManager.OnFixedUpdateOthers.Add(OnFixedUpdate);
        return fall;
    }

    private static void StepFalls(float now)
    {
        for (int i = falls.Count - 1; i >= 0; i--)
        {
            var fall = falls[i];
            var model = Utils.GetPlayerById(fall.OwnerId);
            if (model == null || model.Data == null || model.Data.Disconnected || fall.Cno.IsGone || now > fall.Deadline)
            {
                fall.Remove();
                continue;
            }
            if (!fall.Cno.IsLive || GameDataSerializePatch.DontTouch || !SnapToBudget.HasHeadroom(Main.AllPlayerControls.Count(CanReceive))) continue;
            falls.RemoveAt(i);
            Fall(fall, model, now);
        }
    }

    private static void Fall(FallenBody fall, PlayerControl model, float now)
    {
        var alt = Utils.GetPlayerById(fall.AltId);
        if (alt != null && (alt.Data == null || alt.Data.Disconnected)) alt = null;
        var local = PlayerControl.LocalPlayer.PlayerId == model.PlayerId ? alt : model;
        fall.Body = new Body { Owner = model.PlayerId, Pos = fall.Position, At = now, Fallen = fall, Local = local != null ? MakeLocalBody(local, fall.Position) : null };
        bodies.Add(fall.Body);
        var cno = fall.Cno;
        var stand = cno.Body;
        foreach (var target in Main.AllPlayerControls)
        {
            if (!CanReceive(target) || cno.IsHiddenFrom(target.OwnerId)) continue;
            var who = target.PlayerId == model.PlayerId ? alt : model;
            if (who == null) continue;
            bool far = Far(target, fall.Position);
            // 送る途中で例外が出ても死亡のまま残らないよう、先に取り消しを予約する
            MarkDead(who.PlayerId, target.PlayerId);
            Send(target, SendOption.Reliable, m =>
            {
                WriteSnap(m, cno.NetTransform, fall.Position, (ushort)(cno.NetTransform.lastSequenceId + CloneSidStep));
                WriteId(m, stand, who.PlayerId);
                m.StartMessage(2);
                m.WritePacked(stand.NetId);
                m.Write((byte)RpcCalls.MurderPlayer);
                m.WriteNetObject(stand);
                m.Write((int)MurderResultFlags.Succeeded);
                m.EndMessage();
                WriteId(m, stand, stand.PlayerId);
                // 死体の所が見えない人の画面では、借りた人の姿が一瞬も消えないよう、その場で取り消す
                if (far) WriteData(m, who);
            });
            if (far) restores.Remove((who.PlayerId, target.PlayerId));
        }
        new LateTask(cno.Despawn, DespawnAfterKill, "DecoyBodyCno");
        Logger.Info($"{model.PlayerId} の死体に見える物を ({fall.Position.x:F2}, {fall.Position.y:F2}) に置きました", Tag);
    }

    private static void WriteId(MessageWriter m, PlayerControl body, byte id)
    {
        m.StartMessage(1);
        m.WritePacked(body.NetId);
        m.Write(id);
        m.EndMessage();
    }

    // 同じ版の TOHL の客には、死体の合わせ直し (ClientBodySync) を送らず、消す人を知らせる。
    // その人の死体は全部消えるので、消さない物が残っている間は送らない (会議まで残る)
    private static void EraseOnPeers(Body body)
    {
        foreach (var pc in Main.AllPlayerControls)
        {
            if (!CanReceive(pc) || !ModClientSync.IsPeer(pc.OwnerId)) continue;
            byte id = body.Owner != pc.PlayerId ? body.Owner : body.Fallen?.AltId ?? byte.MaxValue;
            if (id == byte.MaxValue || HasOther(body, id, pc.PlayerId)) continue;
            ModClientSync.SendBodyEraseTo(pc.OwnerId, id);
        }
    }

    // この人の画面に、同じ人の死体に見える物がほかにあるか
    private static bool HasOther(Body body, byte id, byte viewer)
        => bodies.Any(b => b != body && b.Local && (b.Owner == viewer ? b.Fallen?.AltId ?? byte.MaxValue : b.Owner) == id)
           || UnityEngine.Object.FindObjectsOfType<DeadBody>().Any(b => b != null && b.gameObject.activeSelf && b.ParentId == id);

    // ---- ホストの通報ボタン (手元の絵は DeadBody ではないので、本編のボタンが光らない) ----

    private static FallenBody HostNear(PlayerControl me)
    {
        if (bodies.Count == 0 || !me || me.Data == null || me.Data.IsDead || me.inVent) return null;
        var from = me.GetTruePosition();
        FallenBody best = null;
        float bestDistance = me.MaxReportDistance;
        foreach (var b in bodies)
        {
            if (b.Fallen == null || !b.Fallen.CanReport(me.PlayerId) || !b.Local) continue;
            float d = Vector2.Distance(from, b.Pos);
            if (d > bestDistance || PhysicsHelpers.AnythingBetween(from, b.Pos, Constants.ShipOnlyMask, false)) continue;
            best = b.Fallen;
            bestDistance = d;
        }
        return best;
    }

    private static void LightHostButton(PlayerControl me)
    {
        if (HudManager.InstanceExists && HostNear(me) != null) HudManager.Instance.ReportButton.SetActive(true);
    }

    [PatchBundle(PatchBundles.Core)]
    [HarmonyPatch(typeof(ReportButton), nameof(ReportButton.DoClick))]
    private static class HostReportPatch
    {
        public static bool Prefix()
        {
            if (bodies.Count == 0 || !AmongUsClient.Instance.AmHost || !GameStates.IsInTask || GameStates.InMeetingUntilRevert) return true;
            var me = PlayerControl.LocalPlayer;
            if (HostNear(me) is not { } fall) return true;
            // 本物の死体の方が近ければ、本編に任せる
            var from = me.GetTruePosition();
            float d = Vector2.Distance(from, fall.Position);
            if (UnityEngine.Object.FindObjectsOfType<DeadBody>().Any(b => b != null && b.gameObject.activeSelf && Vector2.Distance(from, b.TruePosition) < d)) return true;
            var target = Utils.GetPlayerById(me.PlayerId == fall.OwnerId ? fall.AltId : fall.OwnerId);
            if (target != null && target.Data != null) me.CmdReportDeadBody(target.Data);
            return false;
        }
    }
}
