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

public sealed partial class DecoyClone
{
    private const float FallTimeout = 30f;

    public enum ReportReply
    {
        Ignore,
        Erase,
        Open,
    }

    public sealed class FallenBody
    {
        internal byte OwnerId;
        internal byte AltId = byte.MaxValue;
        internal CustomNetObject Cno;
        internal Body Body;
        internal float Deadline;

        public Vector2 Position { get; internal set; }
        public bool IsDown => Body != null;
        public bool IsGone { get; internal set; }
        public Func<PlayerControl, ReportReply> Reported { get; set; }

        public void Remove()
        {
            if (IsGone) return;
            IsGone = true;
            falls.Remove(this);
            if (!IsDown) { Cno.Despawn(); return; }
            var body = Body;
            float wait = BodySettle - (Time.realtimeSinceStartup - body.At);
            if (wait > 0f) new LateTask(() => Erase(body), wait, "DecoyBodyErase");
            else Erase(body);
        }

        private readonly HashSet<byte> reporters = new();
        internal bool CanReport(byte playerId) => !IsGone && !reporters.Contains(playerId);

        internal ReportReply Answer(PlayerControl reporter)
            => IsGone || !reporters.Add(reporter.PlayerId) || Reported == null ? ReportReply.Ignore : Reported(reporter);
    }

    private static readonly List<FallenBody> falls = new();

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

    private static bool HasOther(Body body, byte id, byte viewer)
        => bodies.Any(b => b != body && b.Local && (b.Owner == viewer ? b.Fallen?.AltId ?? byte.MaxValue : b.Owner) == id)
           || UnityEngine.Object.FindObjectsOfType<DeadBody>().Any(b => b != null && b.gameObject.activeSelf && b.ParentId == id);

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
            var from = me.GetTruePosition();
            float d = Vector2.Distance(from, fall.Position);
            if (UnityEngine.Object.FindObjectsOfType<DeadBody>().Any(b => b != null && b.gameObject.activeSelf && Vector2.Distance(from, b.TruePosition) < d)) return true;
            var target = Utils.GetPlayerById(me.PlayerId == fall.OwnerId ? fall.AltId : fall.OwnerId);
            if (target != null && target.Data != null) me.CmdReportDeadBody(target.Data);
            return false;
        }
    }
}
