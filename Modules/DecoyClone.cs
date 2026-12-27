using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using Hazel;
using InnerNet;
using TownOfHostL.Attributes;
using TownOfHostL.Core;
using TownOfHostL.Core.Modes;
using TownOfHostL.Modules.Net;
using TownOfHostL.Roles.Core;
using TownOfHostL.Roles.Core.Interfaces;
using UnityEngine;

namespace TownOfHostL.Modules;

public sealed partial class DecoyClone
{
    private const string Tag = nameof(DecoyClone);

    private const float PinRange = 3.2f;
    private const float EarlyPinRange = 5f;
    private const float UnpinRange = 6f;
    private const float FarRange = 9f;
    private const float MustReleaseRange = 2.9f;
    private const float FaceFrom = 10.5f;
    private const float FaceTo = 14f;
    private const float FaceInterval = 1f;
    private const float FaceStep = 0.05f;
    private const float SwitchMargin = 0.7f;
    private const float NearMargin = 0.4f;
    private const float SwitchLockout = 0.5f;
    private const float TraceSample = 1f / 30f;
    private const float TraceInterval = 0.1f;
    private const float TraceJump = 1.5f;
    private const ushort CloneSidStep = 20;
    private const float PinReserve = 10f;
    private const float SwapCooldown = 1f;
    private const float RideRange = 2f;
    private const float BusySettle = 2f;
    private const ushort PinSidStep = WrapStep;
    private const short PinSidMargin = 24;
    private const ushort WrapStep = 20000;
    private const float SettleWindow = 0.6f;
    private const float PinCheckInterval = 0.1f;
    private const float MaxKillDistance = 4.5f;
    private const float LateKillWindow = 2f;
    private const float DespawnAfterKill = 0.6f;
    private const float RestoreDelay = 0.17f;
    private const float StuntRange = 6f;
    private const float StuntLenderRange = 11f;
    private const float StuntKeepRange = 9f;
    private static readonly Vector2 StuntSpot = new(50f, 50f);
    private const float BodySettle = 2.5f;
    private const float WalkInterval = 0.2f;
    private const int WalkPoints = 6;
    private const int MaxWalking = 2;
    private const float DecoyBodySlack = 1f;

    private sealed class Pin
    {
        public DecoyClone Clone;
        public ushort Sid;
        public float At;
        public readonly List<Vector2> Points = new();
        public Vector2 Last;
        public float SampledAt;
        public float SentAt;
        public bool Moving;
        public bool BodyFlip;
    }

    private sealed class Settle
    {
        public byte Killer;
        public byte Owner;
        public float Until;
        public bool Again;
        public ushort? WalkingSid;
    }

    internal sealed class Body
    {
        public byte Owner;
        public FallenBody Fallen;
        public Vector2 Pos;
        public float At;
        public GameObject Local;
    }

    private static readonly List<DecoyClone> all = new();
    private static readonly Dictionary<byte, Pin> pins = new();
    private static readonly List<Settle> settles = new();
    private static readonly Dictionary<(byte Killer, byte Owner), float> released = new();
    private static readonly List<Body> bodies = new();
    private static readonly Dictionary<(byte Who, byte Viewer), float> restores = new();
    private static float nextPinCheckAt;
    private static readonly Dictionary<byte, float> busyAt = new();
    private static List<Vector2> rides;

    public byte OwnerId { get; }
    private readonly CustomNetObject cno;
    private Vector2 pos;
    private CustomNetObject stunt;
    private byte lenderId = byte.MaxValue;
    private bool stuntHidden;
    private bool killed;
    private bool removed;
    private readonly Dictionary<int, ushort> sentSids = new();
    private bool flip;
    private bool faced;
    private readonly Dictionary<byte, bool> flips = new();
    private readonly Dictionary<byte, float> facedAt = new();
    private readonly List<Vector2> path;
    private int pathIndex;
    private int pathStep = -1;
    private float lastWalkAt;

    public Action Killed { get; set; }

    public bool IsGone => removed || killed || cno.IsGone;

    [GameModuleInitializer]
    public static void Init()
    {
        all.Clear();
        pins.Clear();
        settles.Clear();
        released.Clear();
        foreach (var body in bodies)
            if (body.Local) UnityEngine.Object.Destroy(body.Local);
        bodies.Clear();
        falls.Clear();
        nextPinCheckAt = 0f;
        rides = null;
        busyAt.Clear();
        restores.Clear();
    }

    private DecoyClone(PlayerControl owner, Vector2 position, List<Vector2> path, CustomNetObject cno)
    {
        OwnerId = owner.PlayerId;
        pos = position;
        this.path = path;
        this.cno = cno;
        flip = owner.MyPhysics.FlipX;
        if (path != null) pathIndex = path.Count - 1;
    }

    public static DecoyClone Create(PlayerControl owner, Vector2 position, List<Vector2> path = null)
    {
        if (!AmongUsClient.Instance.AmHost || GameStates.InMeetingUntilRevert || !owner.IsAlive()) return null;
        var cno = CustomNetObject.CreateClone(owner, position);
        if (cno == null) return null;
        var clone = new DecoyClone(owner, position, path is { Count: > 1 } ? path : null, cno);
        all.Add(clone);
        CustomRoleManager.OnFixedUpdateOthers.Add(OnFixedUpdate);
        return clone;
    }

    public void Remove()
    {
        if (removed || killed) return;
        removed = true;
        ReleaseClone(this);
        all.Remove(this);
        cno.Despawn();
        stunt?.Despawn();
    }

    private static void OnFixedUpdate(PlayerControl player)
    {
        if (!player.AmOwner || !AmongUsClient.Instance.AmHost) return;
        if (!GameStates.IsInTask || GameStates.InMeetingUntilRevert || AmongUsClient.Instance.IsGameOver) return;
        float now = Time.realtimeSinceStartup;
        try { SendRestores(now); }
        catch (Exception ex) { Logger.Exception(ex, Tag); }
        try
        {
            StepFalls(now);
            LightHostButton(player);
        }
        catch (Exception ex) { Logger.Exception(ex, Tag); }
        int walking = 0;
        for (int i = all.Count - 1; i >= 0; i--)
        {
            var clone = all[i];
            var owner = Utils.GetPlayerById(clone.OwnerId);
            if (owner == null || !owner.IsAlive() || owner.Data == null || owner.Data.Disconnected || (!clone.killed && clone.cno.IsGone))
            {
                clone.Remove();
                continue;
            }
            if (IsBusy(owner)) busyAt[clone.OwnerId] = now;
            if (clone.path != null && !clone.IsGone && clone.cno.IsLive && walking++ < MaxWalking) clone.Walk(now, owner);
        }
        try
        {
            foreach (var (killerId, pin) in pins) Trace(killerId, pin, now);
        }
        catch (Exception ex) { Logger.Exception(ex, Tag); }
        if (now < nextPinCheckAt) return;
        nextPinCheckAt = now + PinCheckInterval;
        foreach (var clone in all)
        {
            try
            {
                clone.CheckStunt();
                clone.CheckFacing(Utils.GetPlayerById(clone.OwnerId));
            }
            catch (Exception ex) { Logger.Exception(ex, Tag); }
        }
        CheckPins();
        StepSettles(now);
    }

    private void Walk(float now, PlayerControl owner)
    {
        if (now - lastWalkAt < WalkInterval) return;
        float dt = Mathf.Min(now - lastWalkAt, WalkInterval * 2f);
        lastWalkAt = now;
        foreach (var pin in pins.Values)
            if (pin.Clone == this) return;
        float step = AURoleOptions.PlayerSpeedMod * owner.MyPhysics.Speed * dt / WalkPoints;
        var points = new Vector2[WalkPoints];
        var from = pos;
        for (int i = 0; i < WalkPoints; i++)
        {
            float left = step;
            for (int n = 0; n <= path.Count && left > 0f; n++)
            {
                var to = path[pathIndex];
                float d = Vector2.Distance(pos, to);
                if (d > left)
                {
                    pos = Vector2.MoveTowards(pos, to, left);
                    break;
                }
                pos = to;
                left -= d;
                if (pathIndex + pathStep < 0 || pathIndex + pathStep >= path.Count) pathStep = -pathStep;
                pathIndex += pathStep;
            }
            float dx = pos.x - (i == 0 ? from.x : points[i - 1].x);
            if (Mathf.Abs(dx) > 0.001f) flip = dx < 0f;
            points[i] = pos;
        }
        flips.Clear();
        cno.WalkAlong(points);
    }

    private static bool CanBeStandIn(PlayerControl owner)
        => owner != null && owner.IsAlive() && owner.Data != null && !owner.Data.Disconnected
           && !owner.petting && !IsBusy(owner) && !(busyAt.TryGetValue(owner.PlayerId, out float at) && Time.realtimeSinceStartup - at < BusySettle)
           && !TempGhost.IsGhost(owner) && !NearRide(LatestPosition(owner));

    private static bool IsBusy(PlayerControl pc)
        => pc.inVent || pc.walkingToVent || pc.onLadder || pc.inMovingPlat || pc.MyPhysics.Animations.IsPlayingEnterVentAnimation();

    private static bool NearRide(Vector2 at)
    {
        if (rides == null)
        {
            if (!ShipStatus.Instance) return false;
            rides = new();
            foreach (var x in UnityEngine.Object.FindObjectsOfType<Ladder>()) rides.Add(x.transform.position);
            foreach (var x in UnityEngine.Object.FindObjectsOfType<PlatformConsole>()) rides.Add(x.transform.position);
            foreach (var x in UnityEngine.Object.FindObjectsOfType<ZiplineConsole>()) rides.Add(x.transform.position);
        }
        foreach (var ride in rides)
            if (Vector2.Distance(at, ride) < RideRange) return true;
        return false;
    }

    private static bool CanKillNow(PlayerControl pc)
        => pc != null && pc.IsAlive() && pc.Data != null && !pc.Data.Disconnected && pc.CanUseKillButton()
           && !pc.inVent && !TempGhost.IsGhost(pc);

    private static bool CanReceive(PlayerControl pc)
        => pc != null && !pc.AmOwner && pc.Data != null && !pc.Data.Disconnected && pc.GetClientId() >= 0;

    private static bool Nearer(PlayerControl killer, DecoyClone clone, PlayerControl owner, float margin)
        => Vector2.Distance(killer.transform.position, clone.pos) + margin < Vector2.Distance(killer.transform.position, LatestPosition(owner));

    private static void CheckPins()
    {
        foreach (var killerId in pins.Keys.ToArray())
        {
            var killer = Utils.GetPlayerById(killerId);
            var pin = pins[killerId];
            var owner = Utils.GetPlayerById(pin.Clone.OwnerId);
            if (!pin.Clone.IsGone && CanKillNow(killer) && CanBeStandIn(owner) && KeepsPin(killer, pin, owner))
            {
                var near = NearestFor(killer);
                bool moved = near != null && near != pin.Clone && near.OwnerId == pin.Clone.OwnerId
                    && Vector2.Distance(killer.transform.position, near.pos) + SwitchMargin < Vector2.Distance(killer.transform.position, pin.Clone.pos);
                if (moved && SnapToBudget.HasHeadroom(PinReserve * 2f))
                {
                    Release(killerId);
                    Begin(killer, near);
                }
                else if ((short)(pin.Sid - owner.NetTransform.lastSequenceId) <= PinSidMargin) RefreshPin(killer, owner, pin);
                continue;
            }
            Release(killerId);
        }
        if (all.Count == 0) return;
        foreach (var killer in Main.AllAlivePlayerControls)
        {
            if (!CanReceive(killer) || pins.ContainsKey(killer.PlayerId) || !CanKillNow(killer)) continue;
            var best = NearestFor(killer);
            if (best == null || !MayBegin(killer, best)) continue;
            if (released.TryGetValue((killer.PlayerId, best.OwnerId), out float at) && Time.realtimeSinceStartup - at < SwapCooldown) continue;
            Begin(killer, best);
        }
    }

    private static bool KeepsPin(PlayerControl killer, Pin pin, PlayerControl owner)
    {
        float d = Vector2.Distance(killer.transform.position, pin.Clone.pos);
        if (d <= UnpinRange && Nearer(killer, pin.Clone, owner, -NearMargin)) return true;
        return d <= FarRange && !IsWalking(owner) && owner.MyPhysics.FlipX != pin.BodyFlip
            && Vector2.Distance(killer.transform.position, owner.transform.position) > MustReleaseRange;
    }

    private static bool MayBegin(PlayerControl killer, DecoyClone clone)
        => Vector2.Distance(killer.transform.position, clone.pos) <= PinRange
           || Utils.GetPlayerById(clone.OwnerId).MyPhysics.FlipX == clone.FlipFor(killer.PlayerId);

    private static bool IsWalking(PlayerControl pc) => pc.MyPhysics.body.velocity.sqrMagnitude > 0.05f;

    private bool FlipFor(byte viewer) => flips.TryGetValue(viewer, out bool f) ? f : flip;

    private void CheckFacing(PlayerControl owner)
    {
        if (IsGone || !cno.IsLive) return;
        if (!faced)
        {
            faced = true;
            if (path == null && flip) cno.WalkAlong(FacePoints(pos, flip));
            return;
        }
        if (path != null) return;
        foreach (var pc in Main.AllAlivePlayerControls)
        {
            if (!CanReceive(pc) || pc.PlayerId == OwnerId || pins.ContainsKey(pc.PlayerId) || !CanKillNow(pc) || cno.IsHiddenFrom(pc.OwnerId)) continue;
            float d = Vector2.Distance(pc.transform.position, pos);
            bool want = owner.MyPhysics.FlipX;
            if (d < FaceFrom || d > FaceTo || FlipFor(pc.PlayerId) == want) continue;
            if (facedAt.TryGetValue(pc.PlayerId, out float last) && Time.realtimeSinceStartup - last < FaceInterval) continue;
            facedAt[pc.PlayerId] = Time.realtimeSinceStartup;
            flips[pc.PlayerId] = want;
            SendFacing(pc, pos, want);
        }
    }

    private static Vector2[] FacePoints(Vector2 at, bool left) => new[] { at + new Vector2(left ? FaceStep : -FaceStep, 0f), at };

    private void SendFacing(PlayerControl viewer, Vector2 at, bool left)
    {
        ushort first = NextSid(viewer, CloneSidStep, 2);
        Send(viewer, SendOption.Reliable, m => WritePoints(m, cno.NetTransform, first, FacePoints(at, left)));
        RaiseSid(viewer);
    }

    private void RaiseSid(PlayerControl viewer)
    {
        ushort sid = sentSids[viewer.OwnerId];
        if ((short)(sid - cno.NetTransform.lastSequenceId) > 0) cno.NetTransform.lastSequenceId = sid;
    }

    private static void WritePoints(MessageWriter m, CustomNetworkTransform nt, ushort first, IReadOnlyCollection<Vector2> points)
    {
        m.StartMessage(1);
        m.WritePacked(nt.NetId);
        m.Write(first);
        m.WritePacked(points.Count);
        foreach (var point in points) NetHelpers.WriteVector2(point, m);
        m.EndMessage();
    }

    private static DecoyClone NearestFor(PlayerControl killer)
    {
        DecoyClone best = null;
        float bestDistance = EarlyPinRange;
        foreach (var clone in all)
        {
            if (clone.IsGone || !clone.cno.IsLive || clone.OwnerId == killer.PlayerId) continue;
            float d = Vector2.Distance(killer.transform.position, clone.pos);
            if (d > bestDistance) continue;
            var owner = Utils.GetPlayerById(clone.OwnerId);
            if (!CanBeStandIn(owner) || clone.cno.IsHiddenFrom(killer.OwnerId) || !Nearer(killer, clone, owner, NearMargin)) continue;
            best = clone;
            bestDistance = d;
        }
        return best;
    }

    private static void Begin(PlayerControl killer, DecoyClone clone)
    {
        if (!SnapToBudget.HasHeadroom(PinReserve)) return;
        var owner = Utils.GetPlayerById(clone.OwnerId);
        Vector2 at = owner.transform.position;
        bool face = owner.MyPhysics.FlipX;
        var pin = new Pin { BodyFlip = face, Clone = clone, Sid = (ushort)(owner.NetTransform.lastSequenceId + PinSidStep), At = Time.realtimeSinceStartup, Last = at };
        ushort sid = clone.NextSid(killer, CloneSidStep, 3);
        bool turn = !IsWalking(owner) && clone.FlipFor(killer.PlayerId) != face;
        Send(killer, SendOption.Reliable, m =>
        {
            WriteSnap(m, owner.NetTransform, clone.pos, pin.Sid);
            WriteSnap(m, clone.cno.NetTransform, at, sid);
            if (turn) WritePoints(m, clone.cno.NetTransform, (ushort)(sid + 1), FacePoints(at, face));
        });
        settles.RemoveAll(t => t.Killer == killer.PlayerId && t.Owner == owner.PlayerId);
        pins[killer.PlayerId] = pin;
        Logger.Info($"{killer.PlayerId} の画面で {owner.PlayerId} の体を分身と入れ替えます", Tag);
    }

    private static void RefreshPin(PlayerControl killer, PlayerControl owner, Pin pin)
    {
        ushort ahead = (ushort)(owner.NetTransform.lastSequenceId + PinSidStep);
        pin.Sid = (short)(ahead - pin.Sid) > 0 ? ahead : (ushort)(pin.Sid + 1);
        SendSnap(killer, owner, pin.Clone.pos, pin.Sid);
    }

    private ushort NextSid(PlayerControl viewer, ushort lead, int count = 1)
    {
        ushort sid = (ushort)(cno.NetTransform.lastSequenceId + lead);
        if (sentSids.TryGetValue(viewer.OwnerId, out ushort last) && (short)(last + 1 - sid) > 0) sid = (ushort)(last + 1);
        sentSids[viewer.OwnerId] = (ushort)(sid + count - 1);
        return sid;
    }

    private static void Trace(byte killerId, Pin pin, float now)
    {
        var clone = pin.Clone;
        if (clone.IsGone || !clone.cno.IsLive) return;
        var killer = Utils.GetPlayerById(killerId);
        var owner = Utils.GetPlayerById(clone.OwnerId);
        if (!CanReceive(killer) || owner == null) return;
        if (now - pin.SampledAt >= TraceSample)
        {
            pin.SampledAt = now;
            Vector2 at = owner.transform.position;
            float d = Vector2.Distance(at, pin.Last);
            if (d > TraceJump && SnapToBudget.CanSend())
            {
                pin.Points.Clear();
                pin.Last = at;
                ushort sid = clone.NextSid(killer, 1);
                Send(killer, SendOption.Reliable, m => WriteSnap(m, clone.cno.NetTransform, at, sid));
                return;
            }
            if (d > 0.001f || pin.Points.Count > 0)
            {
                pin.Points.Add(at);
                pin.Last = at;
            }
        }
        if (now - pin.SentAt < TraceInterval) return;
        if (pin.Points.Count == 0)
        {
            if (!pin.Moving) return;
            pin.Moving = false;
            pin.Points.Add(pin.Last);
        }
        else pin.Moving = true;
        pin.SentAt = now;
        int count = pin.Points.Count;
        ushort first = clone.NextSid(killer, 1, count);
        Send(killer, pin.Moving ? SendOption.None : SendOption.Reliable, m =>
        {
            WritePoints(m, clone.cno.NetTransform, first, pin.Points);
        });
        pin.Points.Clear();
    }

    private static void Send(PlayerControl viewer, SendOption option, Action<MessageWriter> write)
    {
        var client = AmongUsClient.Instance;
        var m = MessageWriter.Get(option);
        m.StartMessage(6);
        m.Write(client.GameId);
        m.WritePacked(viewer.GetClientId());
        write(m);
        m.EndMessage();
        client.SendOrDisconnect(m);
        m.Recycle();
    }

    private static void WriteSnap(MessageWriter m, CustomNetworkTransform nt, Vector2 at, ushort sid)
    {
        m.StartMessage(2);
        m.WritePacked(nt.NetId);
        m.Write((byte)RpcCalls.SnapTo);
        NetHelpers.WriteVector2(at, m);
        m.Write(sid);
        m.EndMessage();
        SnapToBudget.Record();
    }

    private static void SendSnap(PlayerControl viewer, PlayerControl who, Vector2 at, params ushort[] sids)
        => Send(viewer, SendOption.Reliable, m =>
        {
            foreach (ushort sid in sids) WriteSnap(m, who.NetTransform, at, sid);
        });

    public static Vector2 LatestPosition(PlayerControl owner)
    {
        var queue = owner.AmOwner ? null : owner.NetTransform.incomingPosQueue;
        return queue is { Count: > 0 } ? queue.ToArray()[^1] : (Vector2)owner.transform.position;
    }

    private static void SendHome(PlayerControl viewer, PlayerControl owner, Vector2 at)
    {
        ushort now = owner.NetTransform.lastSequenceId;
        SendSnap(viewer, owner, at, (ushort)(now + WrapStep), (ushort)(now + WrapStep * 2), now);
    }

    private static void Release(byte killerId)
    {
        if (!pins.Remove(killerId, out var pin)) return;
        released[(killerId, pin.Clone.OwnerId)] = Time.realtimeSinceStartup;
        var killer = Utils.GetPlayerById(killerId);
        var owner = Utils.GetPlayerById(pin.Clone.OwnerId);
        if (!CanReceive(killer) || owner == null || owner.Data == null || owner.Data.Disconnected) return;
        var nt = pin.Clone.cno.NetTransform;
        if (!pin.Clone.cno.IsGone && nt)
        {
            var clone = pin.Clone;
            ushort sid = clone.NextSid(killer, 1, 3);
            bool face = clone.FlipFor(killerId);
            Send(killer, SendOption.Reliable, m =>
            {
                WriteSnap(m, nt, clone.pos, sid);
                if (owner.MyPhysics.FlipX != face) WritePoints(m, nt, (ushort)(sid + 1), FacePoints(clone.pos, face));
            });
            clone.RaiseSid(killer);
        }
        bool walking = IsWalking(owner) && !owner.AmOwner;
        if (walking) SendHome(killer, owner, owner.transform.position);
        else SendHome(killer, owner, LatestPosition(owner));
        settles.Add(new Settle
        {
            Killer = killerId, Owner = owner.PlayerId, Until = Time.realtimeSinceStartup + SettleWindow,
            WalkingSid = walking ? owner.NetTransform.lastSequenceId : null
        });
    }

    public static void ReleaseOwner(byte ownerId)
    {
        if (pins.Count == 0) return;
        foreach (var killerId in pins.Where(p => p.Value.Clone.OwnerId == ownerId).Select(p => p.Key).ToArray()) Release(killerId);
    }

    public static void ReleaseAll()
    {
        foreach (var killerId in pins.Keys.ToArray()) Release(killerId);
    }

    private static void ReleaseClone(DecoyClone clone)
    {
        foreach (var killerId in pins.Where(p => p.Value.Clone == clone).Select(p => p.Key).ToArray()) Release(killerId);
    }

    private static void StepSettles(float now)
    {
        for (int i = settles.Count - 1; i >= 0; i--)
        {
            var t = settles[i];
            var killer = Utils.GetPlayerById(t.Killer);
            var owner = Utils.GetPlayerById(t.Owner);
            if (!CanReceive(killer) || owner == null || owner.Data == null || owner.Data.Disconnected)
            {
                settles.RemoveAt(i);
                continue;
            }
            if (IsBusy(owner))
            {
                t.Again = true;
                t.Until = now + SettleWindow;
            }
            if (now < t.Until) continue;
            settles.RemoveAt(i);
            if (t.Again || t.WalkingSid == owner.NetTransform.lastSequenceId) SendHome(killer, owner, LatestPosition(owner));
        }
    }

    public static bool TryTakeKill(PlayerControl killer, PlayerControl target)
    {
        if ((all.Count == 0 && released.Count == 0) || killer == null || target == null) return false;
        DecoyClone clone;
        if (CustomNetObject.Is(target))
        {
            clone = all.FirstOrDefault(c => c.cno.NetId == target.NetId);
            if (clone == null) return false;
        }
        else
        {
            if (!pins.TryGetValue(killer.PlayerId, out var pin) || pin.Clone.OwnerId != target.PlayerId)
            {
                if (!released.TryGetValue((killer.PlayerId, target.PlayerId), out float at)) return false;
                float since = Time.realtimeSinceStartup - at;
                if (since > LateKillWindow) return false;
                if (since > SwitchLockout && Vector2.Distance(killer.transform.position, target.transform.position) <= MaxKillDistance) return false;
                Logger.Info($"{killer.PlayerId} の遅れて届いた分身へのキルを捨てます", Tag);
                Refuse(killer, target);
                return true;
            }
            if (Time.realtimeSinceStartup - pin.At < SwitchLockout)
            {
                Logger.Info($"{killer.PlayerId} の入れ替えた直後のキルを断ります", Tag);
                Refuse(killer, target);
                return true;
            }
            clone = pin.Clone;
        }
        if (clone.IsGone || !clone.cno.IsLive || GameStates.InMeetingUntilRevert || GameDataSerializePatch.DontTouch || !CanKillNow(killer)
            || Vector2.Distance(killer.transform.position, clone.pos) > MaxKillDistance)
        {
            Logger.Info($"{killer.PlayerId} の分身へのキルを捨てます", Tag);
            Refuse(killer, target);
            return true;
        }
        var owner = Utils.GetPlayerById(clone.OwnerId);
        if (owner != null && CustomRoleManager.AllowsDecoyKill(killer, owner)) clone.Kill(killer);
        else Refuse(killer, target);
        return true;
    }

    private static void Refuse(PlayerControl killer, PlayerControl target)
    {
        if (killer.AmOwner) killer.isKilling = false;
        if (!CustomNetObject.Is(target)) killer.RpcFailedMurderPlayer(target);
    }

    private void Kill(PlayerControl killer)
    {
        var owner = Utils.GetPlayerById(OwnerId);
        ReleaseClone(this);
        killed = true;
        Logger.Info($"{killer.GetNameWithRole()} が {OwnerId} の分身をキル", Tag);
        bool isKill = (killer.GetRoleClass() as IKiller)?.IsKiller ?? true;
        if (isKill && owner != null)
        {
            try { SendKill(killer, owner); }
            catch (Exception ex) { Logger.Exception(ex, Tag); }
            bodies.Add(new Body { Owner = OwnerId, Pos = pos, At = Time.realtimeSinceStartup, Local = MakeLocalBody(owner, pos) });
            new LateTask(Finish, DespawnAfterKill, "DecoyCloneDespawn");
            if (killer.AmOwner)
            {
                killer.isKilling = false;
                killer.NetTransform.SnapTo(pos);
                killer.SetKillCooldown(delay: false);
            }
            else
            {
                killer.NetTransform.SnapTo(pos);
                if (CanReceive(owner)) SendSnap(owner, killer, pos, killer.NetTransform.lastSequenceId);
            }
        }
        else
        {
            Finish();
            if (killer.AmOwner) killer.isKilling = false;
            killer.SetKillCooldown();
        }
        Killed?.Invoke();
    }

    private void Finish()
    {
        removed = true;
        all.Remove(this);
        cno.Despawn();
        stunt?.Despawn();
    }

    private bool CanSeeStunt(PlayerControl viewer, PlayerControl lender)
        => viewer.PlayerId != lender.PlayerId && Far(viewer, lender.transform.position) && !SeerCamouflage.IsActive(viewer.PlayerId);

    private static bool Far(PlayerControl pc, Vector2 at) => Vector2.Distance(pc.transform.position, at) > StuntLenderRange;

    private bool CanLend(PlayerControl pc, float range = StuntLenderRange)
        => pc != null && pc.PlayerId != OwnerId && pc.IsAlive() && pc.Data != null && !pc.Data.IsDead && !pc.Data.Disconnected
           && Vector2.Distance(pc.transform.position, pos) > range;

    private void CheckStunt()
    {
        if (IsGone || !cno.IsLive || GameDataSerializePatch.DontTouch) return;
        if (stunt != null && !stunt.IsGone && CanLend(Utils.GetPlayerById(lenderId), StuntKeepRange))
        {
            if (stunt.IsLive && !stuntHidden) HideStunt(Utils.GetPlayerById(lenderId));
            return;
        }
        bool wanted = false;
        foreach (var pc in Main.AllAlivePlayerControls)
            if (pc.PlayerId != OwnerId && CanKillNow(pc) && Vector2.Distance(pc.transform.position, pos) < StuntRange) wanted = true;
        if (!wanted) return;
        var lender = Main.AllAlivePlayerControls.Where(pc => CanLend(pc)).OrderByDescending(pc => Vector2.Distance(pc.transform.position, pos)).FirstOrDefault();
        if (lender == null) return;
        stunt?.Despawn();
        stunt = CustomNetObject.CreateClone(lender, StuntSpot);
        lenderId = lender.PlayerId;
        stuntHidden = false;
    }

    private void HideStunt(PlayerControl lender)
    {
        stuntHidden = true;
        foreach (var target in Main.AllPlayerControls)
        {
            if (!CanReceive(target) || target.PlayerId == OwnerId || stunt.IsHiddenFrom(target.OwnerId) || !CanSeeStunt(target, lender)) continue;
            MarkDead(lenderId, target.PlayerId);
            Send(target, SendOption.Reliable, m => WriteData(m, lender, dead: true));
        }
    }

    private void SendKill(PlayerControl killer, PlayerControl owner)
    {
        var client = AmongUsClient.Instance;
        var body = cno.Body;
        if (!body) return;
        if (!owner.AmOwner) cno.HideFromClient(owner.OwnerId);
        var lender = Utils.GetPlayerById(lenderId);
        var standIn = stunt is { IsLive: true, IsGone: false } && CanLend(lender, StuntKeepRange) ? stunt : null;
        foreach (var target in Main.AllPlayerControls)
        {
            if (!CanReceive(target) || target.PlayerId == OwnerId || cno.IsHiddenFrom(target.OwnerId)) continue;
            if (standIn != null && CanSeeStunt(target, lender) && !standIn.IsHiddenFrom(target.OwnerId))
            {
                MarkDead(lenderId, target.PlayerId);
                SendStuntKill(killer, target, standIn, lender);
                cno.HideFromClient(target.OwnerId);
                continue;
            }
            var m = MessageWriter.Get(SendOption.Reliable);
            m.StartMessage(6);
            m.Write(client.GameId);
            m.WritePacked(target.GetClientId());
            m.StartMessage(1);
            m.WritePacked(body.NetId);
            m.Write(OwnerId);
            m.EndMessage();
            m.StartMessage(2);
            m.WritePacked(killer.NetId);
            m.Write((byte)RpcCalls.MurderPlayer);
            m.WriteNetObject(body);
            m.Write((int)MurderResultFlags.Succeeded);
            m.EndMessage();
            m.StartMessage(1);
            m.WritePacked(body.NetId);
            m.Write(body.PlayerId);
            m.EndMessage();
            if (Far(target, pos)) WriteData(m, owner);
            else MarkDead(OwnerId, target.PlayerId);
            m.EndMessage();
            client.SendOrDisconnect(m);
            m.Recycle();
        }
    }

    private static void MarkDead(byte who, byte viewer) => restores[(who, viewer)] = Time.realtimeSinceStartup + RestoreDelay;

    private void SendStuntKill(PlayerControl killer, PlayerControl target, CustomNetObject body, PlayerControl lender)
        => Send(target, SendOption.Reliable, m =>
        {
            WriteData(m, lender, dead: true);
            var nt = body.NetTransform;
            WriteSnap(m, nt, pos, (ushort)(nt.lastSequenceId + CloneSidStep));
            m.StartMessage(1);
            m.WritePacked(body.NetId);
            m.Write(OwnerId);
            m.EndMessage();
            m.StartMessage(2);
            m.WritePacked(killer.NetId);
            m.Write((byte)RpcCalls.MurderPlayer);
            m.WriteNetObject(body.Body);
            m.Write((int)MurderResultFlags.Succeeded);
            m.EndMessage();
            m.StartMessage(1);
            m.WritePacked(body.NetId);
            m.Write(body.Body.PlayerId);
            m.EndMessage();
        });

    private static void WriteData(MessageWriter m, PlayerControl owner, bool dead = false)
    {
        m.StartMessage(1);
        m.WritePacked(owner.Data.NetId);
        uint dirty = owner.Data.DirtyBits;
        bool wasDead = owner.Data.IsDead;
        GameDataSerializePatch.SerializeMessageCount++;
        if (dead) owner.Data.IsDead = true;
        try { owner.Data.Serialize(m, false); }
        finally
        {
            GameDataSerializePatch.SerializeMessageCount--;
            owner.Data.IsDead = wasDead;
            owner.Data.DirtyBits = dirty;
        }
        m.EndMessage();
    }

    private static void SendRestores(float now)
    {
        if (restores.Count == 0) return;
        foreach (var key in restores.Where(x => x.Value <= now).Select(x => x.Key).ToArray())
        {
            restores.Remove(key);
            var who = Utils.GetPlayerById(key.Who);
            var viewer = Utils.GetPlayerById(key.Viewer);
            if (who != null && who.Data != null && CanReceive(viewer)) Send(viewer, SendOption.Reliable, m => WriteData(m, who));
        }
    }

    private static GameObject MakeLocalBody(PlayerControl owner, Vector2 at)
    {
        try
        {
            var body = UnityEngine.Object.Instantiate(GameManager.Instance.deadBodyPrefab[0]);
            foreach (var r in body.bodyRenderers) owner.SetPlayerMaterialColors(r);
            owner.SetPlayerMaterialColors(body.bloodSplatter);
            var v = (Vector3)at + owner.KillAnimations[0].BodyOffset;
            v.z = v.y / 1000f;
            body.transform.position = v;
            var go = body.gameObject;
            go.tag = "Untagged";
            foreach (var c in go.GetComponentsInChildren<Collider2D>()) c.enabled = false;
            UnityEngine.Object.DestroyImmediate(body);
            return go;
        }
        catch (Exception ex)
        {
            Logger.Exception(ex, Tag);
            return null;
        }
    }

    public static bool AllowsReport(PlayerControl reporter, NetworkedPlayerInfo target)
    {
        if (bodies.Count == 0 || reporter == null || target == null) return true;
        var from = reporter.GetTruePosition();
        float nearest = float.PositiveInfinity;
        FallenBody fallen = null;
        bool fresh = false;
        foreach (var b in bodies)
        {
            byte seen = b.Fallen != null && b.Owner == reporter.PlayerId ? b.Fallen.AltId : b.Owner;
            float d = Vector2.Distance(from, b.Pos);
            if (seen != target.PlayerId) continue;
            bool can = b.Fallen == null || b.Fallen.CanReport(reporter.PlayerId);
            if (can == fresh ? d >= nearest : fresh) continue;
            nearest = d;
            fresh = can;
            fallen = b.Fallen;
        }
        if (float.IsPositiveInfinity(nearest)) return true;
        if (!Utils.GetPlayerById(target.PlayerId).IsAlive())
        {
            var real = UnityEngine.Object.FindObjectsOfType<DeadBody>().FirstOrDefault(b => b != null && b.gameObject.activeSelf && b.ParentId == target.PlayerId);
            if (real != null && Vector2.Distance(from, real.TruePosition) <= nearest) return true;
            if (nearest > reporter.MaxReportDistance + DecoyBodySlack) return true;
        }
        if (fallen != null)
        {
            var reply = fallen.Answer(reporter);
            Logger.Info($"{reporter.PlayerId} が {target.PlayerId} の死体に見える物を通報: {reply}", Tag);
            if (reply == ReportReply.Erase) fallen.Remove();
            return reply == ReportReply.Open;
        }
        Logger.Info($"{reporter.PlayerId} の通報は {target.PlayerId} の分身の死体なので捨てます", Tag);
        EraseBodies(target.PlayerId);
        return false;
    }

    private static void EraseBodies(byte ownerId)
    {
        foreach (var body in bodies.Where(b => b.Owner == ownerId && b.Fallen == null).ToArray())
        {
            float wait = BodySettle - (Time.realtimeSinceStartup - body.At);
            if (wait > 0f) new LateTask(() => Erase(body), wait, "DecoyBodyErase");
            else Erase(body);
        }
    }

    private static void Erase(Body body)
    {
        if (!bodies.Contains(body) || GameStates.InMeetingUntilRevert) return;
        if (body.Local) UnityEngine.Object.Destroy(body.Local);
        EraseOnPeers(body);
        ClientBodySync.Request();
    }

    public static void OnReportDeadBody()
    {
        ReleaseAll();
        SendRestores(float.PositiveInfinity);
        foreach (var clone in all.ToArray()) clone.Remove();
        foreach (var fall in falls.ToArray()) fall.Remove();
        foreach (var body in bodies)
            if (body.Local) UnityEngine.Object.Destroy(body.Local);
        bodies.Clear();
    }

    private static PlayerControl HostTarget(PlayerControl killer, float killDistance, PlayerControl current)
    {
        PlayerControl best = null;
        var from = killer.GetTruePosition();
        float bestDistance = current ? Mathf.Min(killDistance, Vector2.Distance(from, current.GetTruePosition())) : killDistance;
        foreach (var clone in all)
        {
            var body = clone.cno.Body;
            if (clone.IsGone || !clone.cno.IsLive || clone.OwnerId == killer.PlayerId || !body) continue;
            var owner = Utils.GetPlayerById(clone.OwnerId);
            if (!CanBeStandIn(owner)) continue;
            var at = body.GetTruePosition();
            float d = Vector2.Distance(from, at);
            if (d > bestDistance || PhysicsHelpers.AnythingBetween(from, at, Constants.ShipAndObjectsMask, false)) continue;
            best = body;
            bestDistance = d;
        }
        return best;
    }

    [PatchBundle(PatchBundles.Core)]
    [HarmonyPatch(typeof(ImpostorRole), nameof(ImpostorRole.FindClosestTarget))]
    private static class HostTargetPatch
    {
        public static void Postfix(ImpostorRole __instance, ref PlayerControl __result)
        {
            if (all.Count == 0 || !AmongUsClient.Instance.AmHost || GameManagerWindow.InWindow) return;
            var player = __instance.Player;
            if (!player || !player.AmOwner || !CanKillNow(player)) return;
            var clone = HostTarget(player, __instance.GetAbilityDistance(), __result);
            if (clone) __result = clone;
        }
    }
}
