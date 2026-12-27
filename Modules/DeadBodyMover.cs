using System.Collections.Generic;
using System.Linq;
using Hazel;
using InnerNet;
using UnityEngine;
using TownOfHostL.Attributes;
using TownOfHostL.Core;
using TownOfHostL.Modules.Net;

namespace TownOfHostL.Modules;

public static class DeadBodyMover
{
    private const string Tag = nameof(DeadBodyMover);
    private static readonly Vector2 KillerPark = new(40f, 40f);
    private const float KillerHold = 0.6f;
    private const float SpawnTimeout = 30f;
    private const float ReportSlack = 1f;
    private const uint SnapSequenceStep = 32;
    private const int CnoSnapCost = 4;

    private sealed class Move
    {
        public byte ParentId;
        public Vector2 StandPos;
        public CustomNetObject Killer;
        public HashSet<int> ModClients;
        public float Deadline;
    }

    private static readonly HashSet<byte> movedParents = new();
    private static readonly List<CustomNetObject> covers = new();
    private static readonly Dictionary<byte, Move> inFlight = new();

    [GameModuleInitializer]
    public static void Init()
    {
        movedParents.Clear();
        covers.Clear();
        inFlight.Clear();
    }

    public static bool IsBusy => inFlight.Count > 0;

    public static void HideCoversFrom(int clientId)
    {
        foreach (var c in covers) c?.HideFromClient(clientId);
    }

    public static void WriteRecreate(MessageWriter m, PlayerControl parent, Vector2 standPos, ushort seq, uint killerNetId)
    {
        m.StartMessage(2);
        m.WritePacked(parent.NetTransform.NetId);
        m.Write((byte)RpcCalls.SnapTo);
        NetHelpers.WriteVector2(standPos, m);
        m.Write(seq);
        m.EndMessage();
        m.StartMessage(2);
        m.WritePacked(killerNetId);
        m.Write((byte)RpcCalls.MurderPlayer);
        m.WriteNetObject(parent);
        m.Write((int)MurderResultFlags.Succeeded);
        m.EndMessage();
    }

    public static bool AllowsReport(PlayerControl reporter, NetworkedPlayerInfo target)
    {
        if (reporter == null || target == null || !movedParents.Contains(target.PlayerId)) return true;
        var body = FindBody(target.PlayerId);
        if (body == null) return true;
        var range = reporter.MaxReportDistance + ReportSlack;
        var ok = Vector2.Distance(reporter.GetTruePosition(), body.TruePosition) <= range;
        if (!ok) Logger.Info($"{reporter.PlayerId} の通報は動かす前の {target.PlayerId} の死体なので捨てます", Tag);
        return ok;
    }

    public static void OnReportDeadBody()
    {
        ClientBodySync.OnReportDeadBody();
        foreach (var c in covers) c?.Despawn();
        covers.Clear();
        foreach (var m in inFlight.Values) m.Killer?.Despawn();
        inFlight.Clear();
        movedParents.Clear();
    }

    public static void MoveOnClient(byte parentId, Vector2 standPos)
    {
        var body = FindBody(parentId);
        if (body == null)
        {
            Logger.Warn($"{parentId} の死体を動かすよう届きましたが、手元に死体がありません", Tag);
            return;
        }
        PlaceLocal(body, standPos);
    }

    private static DeadBody FindBody(byte parentId)
        => Object.FindObjectsOfType<DeadBody>().FirstOrDefault(b => b != null && b.gameObject.activeSelf && b.ParentId == parentId);

    private static void PlaceLocal(DeadBody body, Vector2 standPos)
    {
        var offset = PlayerControl.LocalPlayer ? PlayerControl.LocalPlayer.KillAnimations[0].BodyOffset : Vector3.zero;
        Vector3 v = (Vector3)standPos + offset;
        v.z = v.y / 1000f;
        body.transform.position = v;
    }

    private static void WaitLive(Move move)
    {
        new LateTask(() =>
        {
            if (!inFlight.TryGetValue(move.ParentId, out var cur) || cur != move) return;
            if (move.Killer.IsGone)
            {
                inFlight.Remove(move.ParentId);
                return;
            }
            if (!move.Killer.IsLive)
            {
                if (Time.realtimeSinceStartup > move.Deadline)
                {
                    Logger.Warn($"{move.ParentId} の死体の作り直しの CNO が出ないので止めます", Tag);
                    Finish(move);
                    return;
                }
                WaitLive(move);
                return;
            }
            Recreate(move);
        }, 0.1f, "");
    }

    private static void Finish(Move move)
    {
        move.Killer.Despawn();
        if (inFlight.TryGetValue(move.ParentId, out var cur) && cur == move) inFlight.Remove(move.ParentId);
    }

    private static void Recreate(Move move)
    {
        var client = AmongUsClient.Instance;
        var parent = Utils.GetPlayerById(move.ParentId);
        if (parent == null || parent.Data == null || !parent.Data.IsDead || parent.Data.Disconnected || move.Killer.NetId == 0)
        {
            Finish(move);
            return;
        }
        var targets = VanillaTargets(move.ParentId, move.ModClients);
        if (!SnapToBudget.HasHeadroom(targets.Count))
        {
            if (Time.realtimeSinceStartup > move.Deadline)
            {
                Logger.Warn($"{move.ParentId} の死体の作り直しは SnapTo が足りないので止めます", Tag);
                Finish(move);
                return;
            }
            WaitLive(move);
            return;
        }
        var nt = parent.NetTransform;
        var seq = (ushort)(nt.lastSequenceId + SnapSequenceStep);
        nt.lastSequenceId = seq;
        int sent = 0;
        foreach (var target in targets)
        {
            var m = MessageWriter.Get(SendOption.Reliable);
            m.StartMessage(6);
            m.Write(client.GameId);
            m.WritePacked(target.OwnerId);
            WriteRecreate(m, parent, move.StandPos, seq, move.Killer.NetId);
            m.EndMessage();
            client.SendOrDisconnect(m);
            m.Recycle();
            SnapToBudget.Record();
            sent++;
        }
        Logger.Info($"{move.ParentId} の死体を作り直しました (プレイヤー {sent})", Tag);
        new LateTask(() =>
        {
            Finish(move);
            ClientBodySync.Request();
        }, KillerHold, "");
    }

    private static List<PlayerControl> VanillaTargets(byte parentId, HashSet<int> modClients)
    {
        var list = new List<PlayerControl>();
        foreach (var target in PlayerControl.AllPlayerControls.ToArray())
        {
            if (!target || target.AmOwner || CustomNetObject.Is(target) || target.Data == null || target.Data.Disconnected) continue;
            if (target.PlayerId == parentId || (modClients != null && modClients.Contains(target.OwnerId))) continue;
            list.Add(target);
        }
        return list;
    }

    private static int VanillaTargetCount(byte parentId) => VanillaTargets(parentId, null).Count;
}
