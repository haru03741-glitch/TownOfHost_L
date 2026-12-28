using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using HarmonyLib;
using Hazel;
using InnerNet;
using TownOfHostL.Core.Modes;
using TownOfHostL.Modules.Net;
using UnityEngine;

namespace TownOfHostL.Core;

/// 謝辞: 名前で絵を描く CNO は MoreGamemodes (Rabek009, GPL-3.0) の AllObjects が元で、
/// 公式鯖で通る形 (空の spawn・開始と会議明けの待ち) は Endless Host Roles (Gurge44, GPL-3.0) の CustomNetObject に倣った。
/// PlayerId を 200〜253 で回して使う形は End K not に倣った。
[PatchBundle(PatchBundles.Core)]
public sealed class CustomNetObject
{
    private const string Tag = "CNO";
    public const string SpriteNamePrefix = "<size=14><br></size>";
    public const byte MinPlayerId = 100;
    private const byte MaxPlayerId = 251;
    public const byte ColorBlack = 6, ColorPurple = 8;
    private const float Lift = 18f;
    private const float BandBottom = 32f;
    private const float BandSlack = 31f;
    private const float ShiftPerEm = 0.0805f;
    private const float DefaultNameSize = 2.25f;
    private static readonly System.Text.RegularExpressions.Regex SizedVoffset = new(@"<size=(\d+(?:\.\d+)?)><voffset=(-?\d+(?:\.\d+)?)em>");
    private static string Lowered(string sprite, int level, float nameSize)
    {
        float lower = -level * Lift / ShiftPerEm;
        if (level != 0 && sprite.Contains("<voffset"))
        {
            var inv = System.Globalization.CultureInfo.InvariantCulture;
            sprite = SizedVoffset.Replace(sprite, m =>
            {
                float size = float.Parse(m.Groups[1].Value, inv);
                float off = float.Parse(m.Groups[2].Value, inv);
                if (size <= 0f) return m.Value;
                return FormattableString.Invariant($"<size={m.Groups[1].Value}><voffset={off + lower * nameSize / size:0.###}em>");
            });
        }
        return FormattableString.Invariant($"<voffset={lower:0.#}em>")
            + (sprite.Contains('\n') && !sprite.Contains("<line-height") ? "<line-height=100%>" : "") + sprite;
    }
    private const float MaxCoordinate = 50f;
    private static readonly Vector2 Hidden = new(50f, 50f);

    private const float AfterIntro = 13f;
    private const float AfterMeeting = 10f;
    // 1 体ずつ出す間隔。一度にたくさん出すと MOD なしの客が落ちると報告があったので、間を空ける (2026-12-12)
    private const float MinSpawnGap = 0.5f;
    private const float VisibilityPerSecond = 8f;
    private const int VisibilityTargetsPerEnvelope = 4;
    private const float VisibilityDelay = 0.1f;
    private const float SpriteDelay = 0.4f;
    private const float ResnapDelay = 0.3f;
    private const float SpritePacketGap = 0.2f;
    private const float SpriteBurst = 6000f, SpriteRefill = 1500f, SpriteReserve = 900f;
    private static float spriteTokens = SpriteBurst, spriteTokensAt;
    private static CustomNetObject spriteTurn;
    private const float MoveSendGap = 0.1f;
    private const float SettleDelay = 0.5f;
    private const int MaxSpriteBytes = 600;
    private const int MaxPacketBytes = 1000;
    // 1 つの包みで変身させる CNO の数。ノヴァのビーム (24 体) を 1 つで送った直後に、MOD なしの客が全員落ちたことがあるので、
    // 数体ずつに分けて SpritePacketGap おきに送る
    // (2026-12-12: 一度にたくさん変えると落ちると報告があったので 6 から 3 へ)
    private const int MaxShapeshiftsPerPacket = 3;
    // 同時に置ける CNO の数。客の画面では 1 体ずつがプレイヤーなので、数に比例して MOD なしの客の fps が落ちる
    private const int MaxObjects = 80;
    private const int BatchSize = 10;
    private const float SnapPacketGap = 0.05f, DespawnPacketGap = 0.1f;
    private const float RepairDelay = 2.5f, RepairSweepGap = 5f, RepairPacketGap = 0.1f, RepairSpriteDelay = 0.7f;
    private const int RepairBatch = 24;
    private const int BusyPending = 24, BusyMissedPings = 3, BusyBytes = 16 * 1024;
    private const float BusySpriteWait = 3f;
    private const float VisibilityEnvelopeGap = 0.05f;

    private const float SeatDelay = 4f;
    private const ushort SeatSidStep = 4;

    private enum State { Waiting, Spawned, Visible, Sprited, Live, Gone }

    private static readonly List<CustomNetObject> all = new();
    private static readonly HashSet<byte> usedIds = new();
    private static byte nextId = MaxPlayerId;
    private static float? introEndedAt;
    private static float lastMeetingAt = float.NegativeInfinity;
    private static float nextSpawnAt;
    private static float nextSpritePacketAt;
    private static bool inMeeting;
    private static float seatFixAt = float.PositiveInfinity;
    private static List<CustomNetObject> pendingGroup;
    private static float nextSnapPacketAt, nextDespawnPacketAt;
    private static List<CustomNetObject> repairing;
    private static List<PlayerControl> repairTargets;
    private static int repairIndex;
    private static float nextRepairAt;
    private static bool busy;
    private static float busyCheckAt;
    private static readonly Queue<uint> despawnQueue = new();

    private State state = State.Waiting;
    private PlayerControl pc;
    private byte playerId;
    private float stepAt;
    private string pendingSprite;
    private bool moved;
    private bool seated;
    private float lastSnapAt = float.NegativeInfinity;
    private float settleAt = float.PositiveInfinity;
    private int visibilitySent;
    private List<PlayerControl> visibilityTargets;
    private byte? onlyVisibleTo;
    private Func<PlayerControl, bool> hiddenFrom;
    private HashSet<int> hiddenClients;
    private HashSet<int> hideRequests;
    private float visibilityHold;
    private bool resendSprite;
    private float repairAt = float.PositiveInfinity;
    private bool repairSprite;
    private float lastSpriteAt = float.NegativeInfinity;

    public Vector2 Position { get; private set; }
    public string Sprite { get; private set; }
    private readonly byte bodyColorId;
    public bool IsLive => state == State.Live;
    public bool IsGone => state == State.Gone;
    public bool IsWaiting => state == State.Waiting;
    public static bool SerializingSprite { get; private set; }

    public uint NetId => pc ? pc.NetId : 0u;

    public Action<CustomNetObject> Spawned { get; set; }

    private PlayerControl cloneOf;

    public PlayerControl Body => pc ? pc : null;

    private readonly bool bodyAtSprite;
    private int liftLevel = 2;

    private bool ChooseLift() => ChooseLift(Position.y);

    private bool ChooseLift(float spriteY)
    {
        if (bodyAtSprite || spriteY >= BandBottom) return false;
        float y = spriteY + liftLevel * Lift;
        if (y >= BandSlack && y <= MaxCoordinate) return false;
        liftLevel = Mathf.CeilToInt((BandBottom - spriteY) / Lift);
        return true;
    }

    public Vector2 BodyPosition => WaitsOutside ? Hidden : bodyAtSprite || cloneOf is not null ? Position : new(Position.x, Mathf.Min(Position.y + liftLevel * Lift, MaxCoordinate));

    private bool WaitsOutside => !bodyAtSprite && state != State.Live && (onlyVisibleTo != null || hiddenFrom != null);

    private CustomNetObject(string sprite, Vector2 position, byte bodyColorId, bool bodyAtSprite)
    {
        this.bodyAtSprite = bodyAtSprite;
        Sprite = ClampSprite(sprite);
        Position = position;
        this.bodyColorId = bodyColorId;
        ChooseLift();
    }

    public static CustomNetObject Create(string sprite, Vector2 position, byte bodyColorId = ColorBlack, bool bodyAtSprite = false)
    {
        if (!AmongUsClient.Instance || !AmongUsClient.Instance.AmHost || GameSession.Current == null || !PlayerControl.LocalPlayer) return null;
        if (all.Count >= MaxObjects)
        {
            Log.Warn(Tag, $"CNO が多すぎるので作りません ({all.Count} 体)");
            return null;
        }
        var obj = new CustomNetObject(sprite, position, bodyColorId, bodyAtSprite);
        all.Add(obj);
        return obj;
    }

    public static CustomNetObject CreateClone(PlayerControl who, Vector2 position)
    {
        if (!who || who.Data == null) return null;
        var obj = Create("", position, bodyAtSprite: true);
        if (obj != null) obj.cloneOf = who;
        return obj;
    }

    private bool CloneReady => cloneOf && cloneOf.Data != null && !cloneOf.Data.IsDead && !cloneOf.Data.Disconnected;

    public void WalkAlong(Vector2[] points)
    {
        if (state != State.Live || !pc || points.Length == 0) return;
        var client = AmongUsClient.Instance;
        var nt = pc.NetTransform;
        ushort first = (ushort)(nt.lastSequenceId + 4);
        var w = MessageWriter.Get(SendOption.None);
        w.StartMessage(5);
        w.Write(client.GameId);
        w.StartMessage(1);
        w.WritePacked(nt.NetId);
        w.Write(first);
        w.WritePacked(points.Length);
        foreach (var p in points) NetHelpers.WriteVector2(p, w);
        w.EndMessage();
        w.EndMessage();
        client.SendOrDisconnect(w);
        w.Recycle();
        Position = points[^1];
        nt.SnapTo(Position, (ushort)(first + points.Length));
    }

    private void SendCloneLook(float now)
    {
        var client = AmongUsClient.Instance;
        var nt = pc.NetTransform;
        var w = MessageWriter.Get(SendOption.Reliable);
        w.StartMessage(5);
        w.Write(client.GameId);
        if (CloneReady)
        {
            try
            {
                pc.Shapeshift(cloneOf, false);
                pc.cosmetics.currentBodySprite.BodySprite.color = Color.white;
                pc.Visible = true;
            }
            catch (Exception ex)
            {
                Log.Warn(Tag, $"手元の変身: {ex.Message}");
            }
            w.StartMessage(2);
            w.WritePacked(pc.NetId);
            w.Write((byte)RpcCalls.Shapeshift);
            w.WriteNetObject(cloneOf);
            w.Write(false);
            w.EndMessage();
        }
        nt.SnapTo(Position);
        w.StartMessage(2);
        w.WritePacked(nt.NetId);
        w.Write((byte)RpcCalls.SnapTo);
        NetHelpers.WriteVector2(Position, w);
        w.Write(nt.lastSequenceId);
        w.EndMessage();
        w.EndMessage();
        client.SendOrDisconnect(w);
        w.Recycle();
        SnapToBudget.Record();
        nextSpritePacketAt = now + SpritePacketGap;
        state = State.Sprited;
        stepAt = now + ResnapDelay;
    }

    public static bool Is(PlayerControl pc) => pc && pc.PlayerId >= MinPlayerId;

    public void ShowOnlyTo(byte playerId)
    {
        if (state != State.Waiting) Log.Warn(Tag, "ShowOnlyTo は出す前に呼ぶ");
        onlyVisibleTo = playerId;
    }

    public void HideFrom(Func<PlayerControl, bool> who)
    {
        if (state != State.Waiting) Log.Warn(Tag, "HideFrom は出す前に呼ぶ");
        hiddenFrom = who;
    }

    public void HideFromClient(int clientId)
    {
        if (state == State.Gone || clientId < 0 || IsHiddenFrom(clientId)) return;
        if (state != State.Live)
        {
            (hideRequests ??= new()).Add(clientId);
            return;
        }
        if (!pc) return;
        var client = AmongUsClient.Instance;
        if (!client || client.GetClient(clientId) == null) return;
        SendDespawnTo(clientId);
    }

    public bool IsHiddenFrom(int clientId) => hiddenClients != null && hiddenClients.Contains(clientId);

    public void DelayVisibility(float seconds)
    {
        if (state != State.Waiting) Log.Warn(Tag, "DelayVisibility は出す前に呼ぶ");
        visibilityHold = Mathf.Max(0f, seconds);
    }

    public void ResendSprite()
    {
        if (state != State.Waiting) Log.Warn(Tag, "ResendSprite は出す前に呼ぶ");
        resendSprite = true;
    }

    public void RefreshSprite()
    {
        if (state == State.Live) pendingSprite = Sprite;
    }

    public CustomNetworkTransform NetTransform => pc ? pc.NetTransform : null;

    public static IEnumerable<CustomNetObject> Bodies
    {
        get
        {
            foreach (var obj in all)
                if (obj.state != State.Waiting && obj.state != State.Gone && obj.pc) yield return obj;
        }
    }

    public void MoveTo(Vector2 position)
    {
        if (state == State.Gone) return;
        Position = position;
        moved = true;
        if (ChooseLift() && state is (State.Sprited or State.Live)) pendingSprite = Sprite;
    }

    public void PrepareAt(Vector2 position)
    {
        if (state == State.Gone || Position.y < BandBottom) return;
        if (ChooseLift(position.y) && state is (State.Sprited or State.Live)) pendingSprite = Sprite;
    }

    public void ChangeSprite(string sprite)
    {
        if (state == State.Gone) return;
        sprite = ClampSprite(sprite);
        if (sprite == Sprite && pendingSprite == null) return;
        Sprite = sprite;
        if (state is State.Sprited or State.Live) pendingSprite = sprite;
    }

    public static void ChangeSpriteAll(IEnumerable<CustomNetObject> objs, string sprite)
    {
        sprite = ClampSprite(sprite);
        var live = new List<CustomNetObject>();
        foreach (var obj in objs)
        {
            if (obj == null || obj.state == State.Gone) continue;
            if (obj.state == State.Live && obj.Sprite != sprite)
            {
                obj.pendingSprite = null;
                live.Add(obj);
            }
            obj.Sprite = sprite;
        }
        if (live.Count == 0) return;
        if (pendingGroup != null)
        {
            pendingGroup.RemoveAll(live.Contains);
            foreach (var o in pendingGroup) if (o.state == State.Live) o.pendingSprite = o.Sprite;
            pendingGroup = null;
        }
        pendingGroup = live;
    }

    public void Despawn() => Despawn(sendToServer: true);

    private void Despawn(bool sendToServer)
    {
        if (state == State.Gone) return;
        var was = state;
        state = State.Gone;
        all.Remove(this);
        pendingGroup?.Remove(this);
        if (was == State.Waiting) return;
        try
        {
            if (pc)
            {
                uint netId = pc.NetId;
                var client = AmongUsClient.Instance;
                if (sendToServer && client && client.AmConnected) despawnQueue.Enqueue(netId);
                if (client) client.RemoveNetObject(pc);
                UnityEngine.Object.Destroy(pc.gameObject);
                Log.Info(Tag, $"消した netId={netId} id={playerId}");
            }
        }
        catch (Exception ex)
        {
            Log.Exception(Tag, ex);
        }
        finally
        {
            pc = null;
            usedIds.Remove(playerId);
        }
    }

    private static void SendQueuedDespawns(bool everything)
    {
        var client = AmongUsClient.Instance;
        if (!client || !client.AmConnected)
        {
            despawnQueue.Clear();
            return;
        }
        while (despawnQueue.Count > 0)
        {
            var msg = MessageWriter.Get(SendOption.Reliable);
            msg.StartMessage(5);
            msg.Write(client.GameId);
            for (int n = 0; n < BatchSize && despawnQueue.Count > 0; n++)
            {
                msg.StartMessage(5);
                msg.WritePacked(despawnQueue.Dequeue());
                msg.EndMessage();
            }
            msg.EndMessage();
            client.SendOrDisconnect(msg);
            msg.Recycle();
            if (!everything) return;
        }
    }

    private static void DespawnAll(bool sendToServer)
    {
        foreach (var obj in all.ToArray()) obj.Despawn(sendToServer);
        if (sendToServer) SendQueuedDespawns(everything: true);
        despawnQueue.Clear();
        all.Clear();
        usedIds.Clear();
        nextId = MaxPlayerId;
        pendingGroup = null;
        introEndedAt = null;
        lastMeetingAt = float.NegativeInfinity;
        spriteTokens = SpriteBurst;
        spriteTurn = null;
        nextSpawnAt = nextSpritePacketAt = nextSnapPacketAt = nextDespawnPacketAt = nextRepairAt = 0f;
        repairing = null;
        busy = false;
        seatFixAt = float.PositiveInfinity;
        shiftKeyLost.Clear();
    }


    private static readonly Dictionary<byte, float> shiftKeyLost = new();
    private const float RevertDelay = 1.5f;

    public static bool AwaitsShiftKeys => shiftKeyLost.Count > 0;

    private static bool AnyBody()
    {
        foreach (var obj in all)
            if (obj.state != State.Waiting && obj.state != State.Gone && obj.pc) return true;
        return false;
    }

    private static void ResendLostShiftKeys(float now)
    {
        if (shiftKeyLost.Count == 0 || inMeeting || AntiBlackout.IsCached || GameDataSerializePatch.DontTouch) return;
        foreach (byte id in shiftKeyLost.Where(kv => now >= kv.Value).Select(kv => kv.Key).ToArray())
        {
            shiftKeyLost.Remove(id);
            SendInfo(Players.All.FirstOrDefault(p => p && p.PlayerId == id));
        }
    }

    private static void FlushLostShiftKeys()
    {
        if (GameDataSerializePatch.DontTouch) return;
        foreach (byte id in shiftKeyLost.Keys.ToArray())
        {
            shiftKeyLost.Remove(id);
            var who = Players.All.FirstOrDefault(p => p && p.PlayerId == id);
            if (!who) continue;
            if (who.shapeshifting)
            {
                var client = AmongUsClient.Instance;
                var w = MessageWriter.Get(SendOption.Reliable);
                w.StartMessage(5);
                w.Write(client.GameId);
                w.StartMessage(2);
                w.WritePacked(who.NetId);
                w.Write((byte)RpcCalls.Shapeshift);
                w.WriteNetObject(who);
                w.Write(false);
                w.EndMessage();
                w.EndMessage();
                client.SendOrDisconnect(w);
                w.Recycle();
            }
            SendInfo(who);
        }
    }

    private static void SendInfo(PlayerControl who)
    {
        if (!who || who.Data == null || who.Data.Disconnected) return;
        var client = AmongUsClient.Instance;
        var data = who.Data;
        uint dirty = data.DirtyBits;
        var w = MessageWriter.Get(SendOption.Reliable);
        GameDataSerializePatch.SerializeMessageCount++;
        try
        {
            w.StartMessage(5);
            w.Write(client.GameId);
            w.StartMessage(1);
            w.WritePacked(data.NetId);
            data.Serialize(w, false);
            w.EndMessage();
            w.EndMessage();
            client.SendOrDisconnect(w);
            Log.Info(Tag, $"変身を解いた人の PlayerInfo を送り直した id={who.PlayerId}");
        }
        finally
        {
            GameDataSerializePatch.SerializeMessageCount--;
            data.DirtyBits = dirty;
            w.Recycle();
        }
    }

    private static void Update()
    {
        float now = Time.realtimeSinceStartup;
        bool wasInMeeting = inMeeting;
        inMeeting = MeetingHud.Instance || ExileController.Instance;
        if (inMeeting != wasInMeeting) seatFixAt = inMeeting ? now + SeatDelay : now;
        if (GameSession.Current != null && inMeeting) lastMeetingAt = now;
        if (despawnQueue.Count > 0 && now >= nextDespawnPacketAt)
        {
            SendQueuedDespawns(everything: false);
            nextDespawnPacketAt = now + DespawnPacketGap;
        }
        if (all.Count == 0) return;
        var client = AmongUsClient.Instance;
        if (!client || !client.AmHost || GameSession.Current == null || !PlayerControl.LocalPlayer) return;

        ResendLostShiftKeys(now);
        CheckBusy(now, client);

        if (now >= seatFixAt)
        {
            seatFixAt = float.PositiveInfinity;
            foreach (var obj in all)
            {
                if (obj.state == State.Waiting || !obj.pc || obj.cloneOf is not null) continue;
                obj.pc.NetTransform.lastSequenceId += SeatSidStep;
                obj.seated = true;
            }
        }

        spriteTokens = Mathf.Min(SpriteBurst, spriteTokens + (now - spriteTokensAt) * SpriteRefill);
        spriteTokensAt = now;
        bool canSprite = now >= nextSpritePacketAt && !inMeeting && !busy && spriteTokens > (all.Exists(o => o.state is State.Waiting or State.Spawned or State.Visible) ? SpriteReserve : 0f);
        spriteTurn = canSprite ? NextSprite() : null;

        if (pendingGroup != null && canSprite)
        {
            var group = pendingGroup;
            pendingGroup = null;
            group.RemoveAll(o => o.state != State.Live || !o.pc);
            var rest = group.FindAll(o => o.liftLevel != group[0].liftLevel);
            group.RemoveAll(rest.Contains);
            if (group.Count > MaxShapeshiftsPerPacket)
            {
                rest.InsertRange(0, group.GetRange(MaxShapeshiftsPerPacket, group.Count - MaxShapeshiftsPerPacket));
                group = group.GetRange(0, MaxShapeshiftsPerPacket);
            }
            if (rest.Count > 0)
            {
                pendingGroup = rest;
            }
            if (group.Count > 0)
            {
                try { SendSprite(now, group[0].Sprite, group[0].bodyColorId, group, first: null); }
                catch (Exception ex) { Log.Exception(Tag, ex); }
            }
        }

        bool spawning = false;
        foreach (var obj in all)
        {
            if (obj.state != State.Spawned || obj.visibilityHold <= 0f) continue;
            spawning = true;
            break;
        }
        for (int i = all.Count - 1; i >= 0; i--)
        {
            if (i >= all.Count) continue;
            var obj = all[i];
            try
            {
                obj.Tick(now, ref spawning);
            }
            catch (Exception ex)
            {
                Log.Exception(Tag, ex);
                obj.Despawn();
            }
        }

        try { Repair(now, client); }
        catch (Exception ex) { Log.Exception(Tag, ex); repairing = null; }

        int count = all.Count;
        if (count == 0 || now < nextSnapPacketAt) return;
        int start = positionCursor % count;
        sure.Clear();
        loose.Clear();
        for (int k = 0; k < count && sure.Count + loose.Count < BatchSize; k++)
        {
            int i = (start + k) % count;
            var obj = all[i];
            if (obj.state != State.Live || !obj.pc) continue;
            if (!obj.TakePosition(now, sure.Count + loose.Count, out var option)) continue;
            (option == SendOption.Reliable ? sure : loose).Add(obj);
            positionCursor = i + 1;
        }
        if (sure.Count + loose.Count == 0) return;
        nextSnapPacketAt = now + SnapPacketGap;
        try
        {
            if (sure.Count > 0) SendSnaps(now, SendOption.Reliable, sure);
            if (loose.Count > 0) SendSnaps(now, SendOption.None, loose);
        }
        catch (Exception ex)
        {
            Log.Exception(Tag, ex);
        }
    }

    private static readonly List<CustomNetObject> sure = new(), loose = new();

    private static void CheckBusy(float now, InnerNetClient client)
    {
        if (now < busyCheckAt) return;
        busyCheckAt = now + 0.1f;
        int pending = 0, missed = 0;
        var udp = client.connection?.TryCast<Hazel.Udp.UdpConnection>();
        if (udp != null)
        {
            pending = udp.reliableDataPacketsSent?.Count ?? 0;
            missed = udp.pingsSinceAck;
        }
        bool was = busy;
        busy = pending >= BusyPending || missed >= BusyMissedPings || NetTraffic.ThisSecondBytes >= BusyBytes;
        if (busy && !was) Log.Info(Tag, $"通信が混んでいるので、新しい物を待たせます (返事待ち {pending}・返事の無い ping {missed}・この 1 秒 {NetTraffic.ThisSecondBytes} バイト)");
    }

    private static void Repair(float now, InnerNetClient client)
    {
        if (inMeeting || busy || now < nextRepairAt) return;
        if (repairing == null)
        {
            List<CustomNetObject> due = null;
            foreach (var obj in all)
            {
                if (obj.state != State.Live || !obj.pc || now < obj.repairAt) continue;
                (due ??= new()).Add(obj);
                if (due.Count >= RepairBatch) break;
            }
            if (due == null) return;
            foreach (var obj in due) obj.repairAt = float.PositiveInfinity;
            repairTargets = Players.All.Where(p => p && !p.AmOwner && p.PlayerId < MinPlayerId && !p.isDummy).ToList();
            if (repairTargets.Count == 0) return;
            repairing = due;
            repairIndex = 0;
        }
        repairing.RemoveAll(o => o.state != State.Live || !o.pc);
        if (repairIndex < repairTargets.Count)
        {
            var target = repairTargets[repairIndex++];
            if (target && target.Data != null && !target.Data.Disconnected && target.OwnerId >= 0) SendRepair(client, target);
            nextRepairAt = now + (repairIndex < repairTargets.Count ? RepairPacketGap : RepairSpriteDelay);
            return;
        }
        foreach (var obj in repairing)
            obj.repairSprite = obj.cloneOf is null && now - obj.lastSpriteAt > RepairSpriteDelay;
        repairing = null;
        nextRepairAt = now + RepairSweepGap;
    }

    private static void SendRepair(InnerNetClient client, PlayerControl target)
    {
        var w = MessageWriter.Get(SendOption.Reliable);
        w.StartMessage(6);
        w.Write(client.GameId);
        w.WritePacked(target.OwnerId);
        int n = 0;
        foreach (var obj in repairing)
        {
            if (obj.IsHiddenFrom(target.OwnerId)) continue;
            obj.WriteVisibility(w, target);
            n++;
        }
        w.EndMessage();
        if (n > 0) client.SendOrDisconnect(w);
        w.Recycle();
    }

    private void WriteVisibility(MessageWriter w, PlayerControl target)
    {
        w.StartMessage(1);
        w.WritePacked(pc.NetId);
        w.Write(CloneReady ? cloneOf.PlayerId : VisibilityIdFor(target));
        w.EndMessage();
        w.StartMessage(2);
        w.WritePacked(pc.NetId);
        w.Write((byte)RpcCalls.MurderPlayer);
        w.WriteNetObject(pc);
        w.Write((int)MurderResultFlags.FailedError);
        w.EndMessage();
        w.StartMessage(1);
        w.WritePacked(pc.NetId);
        w.Write(pc.PlayerId);
        w.EndMessage();
    }

    private static CustomNetObject NextSprite()
    {
        CustomNetObject next = null, repair = null;
        foreach (var obj in all)
        {
            if (obj.state != State.Live || !obj.pc) continue;
            if (obj.pendingSprite != null) { if (next == null || obj.lastSpriteAt < next.lastSpriteAt) next = obj; }
            else if (obj.repairSprite) repair ??= obj;
        }
        return next ?? (pendingGroup == null && spriteTokens > SpriteBurst / 2f ? repair : null);
    }

    private static void PaySprite(float now, int bytes)
    {
        nextSpritePacketAt = now + SpritePacketGap;
        spriteTokens -= bytes;
    }

    private static int positionCursor;

    private void Tick(float now, ref bool spawning)
    {
        switch (state)
        {
            case State.Waiting:
                if (spawning || !CanStartSpawn(now)) return;
                Spawn(now);
                spawning = true;
                return;
            case State.Spawned:
            case State.Visible:
            case State.Sprited:
                spawning = true;
                if (now < stepAt) return;
                if (!pc) { Despawn(); return; }
                if (state == State.Spawned) SendVisibility(now);
                else if (state == State.Visible)
                {
                    if (now < nextSpritePacketAt || inMeeting || ((busy || spriteTokens <= 0f) && now < stepAt + BusySpriteWait)) return;
                    if (cloneOf is not null) SendCloneLook(now);
                    else SendSprite(now, Sprite, bodyColorId, new[] { this }, first: this);
                }
                else
                {
                    if (resendSprite)
                    {
                        if (inMeeting) pendingSprite = Sprite;
                        else
                        {
                            if (now < nextSpritePacketAt) return;
                            SendSprite(now, Sprite, bodyColorId, new[] { this }, first: null);
                        }
                    }
                    Resnap(now);
                }
                return;
            case State.Live:
                if (!pc) { Despawn(); return; }
                if (spriteTurn == this && now >= nextSpritePacketAt) SendSprite(now, Sprite, bodyColorId, SamePending(), first: null);
                return;
        }
    }

    private List<CustomNetObject> SamePending()
    {
        int room = Mathf.Clamp((MaxPacketBytes - 450 - Encoding.UTF8.GetByteCount(Sprite)) / 12, 1, MaxShapeshiftsPerPacket);
        var group = new List<CustomNetObject> { this };
        foreach (var o in all)
        {
            if (group.Count >= room) break;
            if (o == this || o.state != State.Live || o.pendingSprite == null || !o.pc) continue;
            if (o.Sprite != Sprite || o.liftLevel != liftLevel || o.bodyColorId != bodyColorId || o.bodyAtSprite != bodyAtSprite) continue;
            group.Add(o);
        }
        return group;
    }

    private static bool CanStartSpawn(float now)
    {
        if (introEndedAt is not { } intro || now - intro < AfterIntro) return false;
        if (now - lastMeetingAt < AfterMeeting) return false;
        if (Modules.DissolveKill.IsBusy) return false;
        return now >= nextSpawnAt && !busy;
    }

    private void Spawn(float now)
    {
        var client = AmongUsClient.Instance;
        playerId = AllocateId();
        pc = UnityEngine.Object.Instantiate(client.PlayerPrefab, Vector2.zero, Quaternion.identity);
        pc.PlayerId = playerId;
        pc.isNew = false;
        pc.notRealPlayer = true;
        pc.NetTransform.SnapTo(Hidden);
        client.NetIdCnt += 1U;

        var msg = MessageWriter.Get(SendOption.Reliable);
        msg.StartMessage(5);
        msg.Write(client.GameId);
        msg.StartMessage(4);
        client.CreateSpawnMessage(pc, -2, SpawnFlags.None).SerializeValues(msg);
        msg.EndMessage();
        if (OfficialServer.IsActive)
        {
            for (uint i = 1; i <= 3; ++i)
            {
                msg.StartMessage(4);
                msg.WritePacked(2U);
                msg.WritePacked(-2);
                msg.Write((byte)SpawnFlags.None);
                msg.WritePacked(1);
                msg.WritePacked(client.NetIdCnt - i);
                msg.StartMessage(1);
                msg.EndMessage();
                msg.EndMessage();
            }
        }
        msg.EndMessage();
        client.SendOrDisconnect(msg);
        msg.Recycle();

        HideFromHostList();
        pc.cosmetics.colorBlindText.color = Color.clear;
        pc.cosmetics.currentBodySprite.BodySprite.color = Color.clear;
        state = State.Spawned;
        stepAt = now + VisibilityDelay + visibilityHold;
        Log.Info(Tag, $"出した netId={pc.NetId} id={playerId} at ({Position.x:F2}, {Position.y:F2})");
        if (Spawned != null)
        {
            try { Spawned(this); }
            catch (Exception ex) { Log.Exception(Tag, ex); }
        }
    }

    private void HideFromHostList()
    {
        if (!PlayerControl.AllPlayerControls.Contains(pc)) return;
        PlayerControl.AllPlayerControls.Remove(pc);
        Players.Invalidate();
    }

    private static byte AllocateId()
    {
        for (int i = 0; i <= MaxPlayerId - MinPlayerId; i++)
        {
            byte candidate = nextId;
            nextId = nextId <= MinPlayerId ? MaxPlayerId : (byte)(nextId - 1);
            if (usedIds.Add(candidate)) return candidate;
        }
        Log.Error(Tag, "CNO の ID が足りません");
        return nextId;
    }

    public static byte VisibilityIdFor(PlayerControl target)
    {
        if (!SeenAsDead(target)) return target.PlayerId;
        foreach (var p in Players.All)
        {
            if (!p || p.PlayerId >= MinPlayerId || SeenAsDead(p) || p.Data.Disconnected) continue;
            return p.PlayerId;
        }
        return target.PlayerId;
    }

    private static bool SeenAsDead(PlayerControl p)
        => p.Data == null || p.Data.IsDead || Modules.Revive.WasRevived(p.PlayerId);

    private void SendVisibility(float now)
    {
        HideFromHostList();
        var client = AmongUsClient.Instance;
        if (visibilitySent == 0) visibilityTargets = Players.All.Where(p => p && !p.AmOwner && p.PlayerId < MinPlayerId).ToList();
        var targets = visibilityTargets;
        bool local = client.NetworkMode == NetworkModes.LocalGame;
        int perEnvelope = local ? 1 : VisibilityTargetsPerEnvelope;
        for (int start = visibilitySent; start < targets.Count && start < visibilitySent + perEnvelope; start += perEnvelope)
        {
            // 分けて送る間に全員抜けた組は送らない (中身の無いパケットを公式サーバーへ出さない)
            if (!targets.Skip(start).Take(perEnvelope).Any(t => t)) continue;
            var stream = MessageWriter.Get(SendOption.Reliable);
            if (!local)
            {
                stream.StartMessage(26);
                stream.WritePacked(client.GameId);
            }
            foreach (var target in targets.Skip(start).Take(perEnvelope))
            {
                if (!target) continue;
                stream.StartMessage(6);
                stream.Write(client.GameId);
                stream.WritePacked(target.OwnerId);
                WriteVisibility(stream, target);
                stream.EndMessage();
            }
            if (!local) stream.EndMessage();
            client.SendOrDisconnect(stream);
            stream.Recycle();
        }
        visibilitySent += perEnvelope;
        if (visibilitySent < targets.Count)
        {
            stepAt = now + VisibilityEnvelopeGap;
            return;
        }
        visibilitySent = 0;
        Log.Info(Tag, $"可視化 netId={pc.NetId} プレイヤー={targets.Count}");
        nextSpawnAt = now + Mathf.Max(MinSpawnGap, targets.Count / VisibilityPerSecond);
        pc.CachedPlayerData = CloneReady ? cloneOf.Data : PlayerControl.LocalPlayer.Data;
        state = State.Visible;
        stepAt = now + SpriteDelay;
    }

    private static void SendSprite(float now, string sprite, byte bodyColor, IReadOnlyList<CustomNetObject> targets, CustomNetObject first)
    {
        var client = AmongUsClient.Instance;
        var lp = PlayerControl.LocalPlayer;
        var outfit = lp.Data.Outfits[PlayerOutfitType.Default];
        string name = outfit.PlayerName, hat = outfit.HatId, skin = outfit.SkinId, pet = outfit.PetId, visor = outfit.VisorId;
        int color = outfit.ColorId;

        var w = MessageWriter.Get(SendOption.Reliable);
        try
        {
            w.StartMessage(5);
            w.Write(client.GameId);
            outfit.PlayerName = SpriteNamePrefix + (targets[0].bodyAtSprite ? sprite : Lowered(sprite, targets[0].liftLevel, NameSize(targets[0])));
            outfit.ColorId = bodyColor;
            outfit.HatId = outfit.SkinId = outfit.PetId = outfit.VisorId = "";
            w.StartMessage(1);
            w.WritePacked(lp.Data.NetId);
            SerializingSprite = true;
            try
            {
                lp.Data.Serialize(w, false);
            }
            finally
            {
                SerializingSprite = false;
            }
            w.EndMessage();
            foreach (var obj in targets)
            {
                obj.pendingSprite = null;
                obj.repairSprite = false;
                obj.lastSpriteAt = now;
                try
                {
                    obj.pc.Shapeshift(lp, false);
                }
                catch (Exception ex)
                {
                    Log.Warn(Tag, $"手元の変身: {ex.Message}");
                }
                w.StartMessage(2);
                w.WritePacked(obj.pc.NetId);
                w.Write((byte)RpcCalls.Shapeshift);
                w.WriteNetObject(lp);
                w.Write(false);
                w.EndMessage();
            }
        }
        finally
        {
            outfit.PlayerName = name;
            outfit.ColorId = color;
            outfit.HatId = hat;
            outfit.SkinId = skin;
            outfit.PetId = pet;
            outfit.VisorId = visor;
        }
        w.StartMessage(1);
        w.WritePacked(lp.Data.NetId);
        lp.Data.Serialize(w, false);
        w.EndMessage();
        if (first != null)
        {
            var nt = first.pc.NetTransform;
            nt.SnapTo(first.BodyPosition);
            w.StartMessage(2);
            w.WritePacked(nt.NetId);
            w.Write((byte)RpcCalls.SnapTo);
            NetHelpers.WriteVector2(first.BodyPosition, w);
            w.Write(nt.lastSequenceId);
            w.EndMessage();
        }
        w.EndMessage();

        PaySprite(now, w.Length);
        if (w.Length > MaxPacketBytes)
        {
            Log.Error(Tag, $"見た目の包みが長すぎるので送りません ({w.Length} バイト・{targets.Count} 体)");
            w.Recycle();
            if (first != null) { first.state = State.Sprited; first.stepAt = now + ResnapDelay; }
            return;
        }
        Log.Info(Tag, $"見た目 {targets.Count} 体 netId={targets[0].pc.NetId} {w.Length} バイト");
        client.SendOrDisconnect(w);
        w.Recycle();
        if (first != null)
        {
            SnapToBudget.Record();
            first.state = State.Sprited;
            first.stepAt = now + ResnapDelay;
        }
    }

    private void Resnap(float now)
    {
        state = State.Live;
        repairAt = now + RepairDelay;
        if (onlyVisibleTo is byte viewer)
        {
            int hidden = HideFromMatching(p => p.PlayerId != viewer);
            Log.Info(Tag, $"見る人だけに netId={pc.NetId} 見る人={viewer} 隠したプレイヤー={hidden}");
        }
        else if (hiddenFrom != null)
        {
            int hidden = HideFromMatching(hiddenFrom);
            Log.Info(Tag, $"一部の人には出さない netId={pc.NetId} 隠したプレイヤー={hidden}");
        }
        if (hideRequests != null)
        {
            var client = AmongUsClient.Instance;
            foreach (int clientId in hideRequests)
                if (!IsHiddenFrom(clientId) && client.GetClient(clientId) != null) SendDespawnTo(clientId);
            hideRequests = null;
        }
        SendSnaps(now, SendOption.Reliable, new[] { this });
        moved = false;
    }

    private void SendDespawnTo(int clientId)
    {
        var client = AmongUsClient.Instance;
        var w = MessageWriter.Get(SendOption.Reliable);
        w.StartMessage(6);
        w.Write(client.GameId);
        w.WritePacked(clientId);
        w.StartMessage(5);
        w.WritePacked(pc.NetId);
        w.EndMessage();
        w.EndMessage();
        client.SendOrDisconnect(w);
        w.Recycle();
        (hiddenClients ??= new()).Add(clientId);
    }

    private int HideFromMatching(Func<PlayerControl, bool> match)
    {
        if (match(PlayerControl.LocalPlayer))
        {
            pc.Visible = false;
            if (pc.cosmetics.nameText) pc.cosmetics.nameText.gameObject.SetActive(false);
        }
        int hidden = 0;
        foreach (var target in Players.All)
        {
            if (!target || target.AmOwner || target.PlayerId >= MinPlayerId) continue;
            if (target.Data == null || target.Data.Disconnected) continue;
            if (!match(target) || target.OwnerId < 0 || IsHiddenFrom(target.OwnerId)) continue;
            SendDespawnTo(target.OwnerId);
            hidden++;
        }
        return hidden;
    }

    private bool TakePosition(float now, int taken, out SendOption option)
    {
        option = SendOption.Reliable;
        if (seated)
        {
            if (!CanPay(taken)) return false;
            seated = moved = false;
            settleAt = float.PositiveInfinity;
            return true;
        }
        if (moved)
        {
            if (now - lastSnapAt < MoveSendGap || !CanPay(taken)) return false;
            option = SendOption.None;
            moved = false;
            settleAt = now + SettleDelay;
            return true;
        }
        if (now >= settleAt && CanPay(taken))
        {
            settleAt = float.PositiveInfinity;
            return true;
        }
        return false;
    }

    private static bool CanPay(int taken) => SnapToBudget.CanSend() && SnapToBudget.HasHeadroom(taken + 1);

    private static void SendSnaps(float now, SendOption option, IReadOnlyList<CustomNetObject> objs)
    {
        var client = AmongUsClient.Instance;
        var w = MessageWriter.Get(option);
        w.StartMessage(5);
        w.Write(client.GameId);
        foreach (var obj in objs)
        {
            var nt = obj.pc.NetTransform;
            nt.SnapTo(obj.BodyPosition, (ushort)(nt.lastSequenceId + 1U));
            w.StartMessage(2);
            w.WritePacked(nt.NetId);
            w.Write((byte)RpcCalls.SnapTo);
            NetHelpers.WriteVector2(obj.BodyPosition, w);
            w.Write((ushort)(nt.lastSequenceId + 2U));
            w.EndMessage();
            SnapToBudget.Record();
            obj.lastSnapAt = now;
        }
        w.EndMessage();
        client.SendOrDisconnect(w);
        w.Recycle();
    }

    private static float NameSize(CustomNetObject o)
    {
        var t = o.pc ? o.pc.cosmetics?.nameText : null;
        return t && t.fontSize > 0f ? t.fontSize : DefaultNameSize;
    }

    private static string ClampSprite(string sprite)
    {
        sprite ??= "";
        if (Encoding.UTF8.GetByteCount(sprite) <= MaxSpriteBytes) return sprite;
        Log.Error(Tag, $"絵が長すぎるので切ります ({Encoding.UTF8.GetByteCount(sprite)} バイト)");
        var sb = new StringBuilder();
        int bytes = 0;
        foreach (var rune in sprite.EnumerateRunes())
        {
            if (bytes + rune.Utf8SequenceLength > MaxSpriteBytes) break;
            sb.Append(rune.ToString());
            bytes += rune.Utf8SequenceLength;
        }
        var s = sb.ToString();
        int open = s.LastIndexOf('<');
        return open >= 0 && s.IndexOf('>', open) < 0 ? s[..open] : s;
    }

    [HarmonyPatch(typeof(ModManager), nameof(ModManager.LateUpdate))]
    private static class DrivePatch
    {
        public static void Postfix()
        {
            Update();
            try { HideSpriteBodies(); }
            catch (Exception ex) { Log.Exception(Tag, ex); }
        }
    }

    private const float BodyRendererRefresh = 1f;
    private static readonly Dictionary<int, (Renderer[] renderers, float at)> bodyRenderers = new();
    private static readonly List<PlayerControl> spriteBodies = new();
    private static readonly HashSet<int> seenBodies = new();
    private static readonly List<int> staleBodies = new();

    private static void HideSpriteBodies()
    {
        var client = AmongUsClient.Instance;
        if (!client || client.GameState != InnerNetClient.GameStates.Started)
        {
            if (bodyRenderers.Count > 0) bodyRenderers.Clear();
            return;
        }
        spriteBodies.Clear();
        foreach (var obj in all)
            if (obj.pc && obj.cloneOf is null && obj.state is State.Sprited or State.Live) spriteBodies.Add(obj.pc);
        foreach (var pc in PlayerControl.AllPlayerControls)
        {
            if (!Is(pc) || client.AmHost) continue;
            var name = pc.cosmetics ? pc.cosmetics.nameText : null;
            if (name && name.text != null && name.text.StartsWith(SpriteNamePrefix, StringComparison.Ordinal)) spriteBodies.Add(pc);
        }
        if (spriteBodies.Count == 0)
        {
            if (bodyRenderers.Count > 0) bodyRenderers.Clear();
            return;
        }
        float now = Time.realtimeSinceStartup;
        seenBodies.Clear();
        foreach (var pc in spriteBodies)
        {
            int key = pc.GetInstanceID();
            seenBodies.Add(key);
            if (!bodyRenderers.TryGetValue(key, out var cached) || now >= cached.at)
            {
                cached = (pc.GetComponentsInChildren<Renderer>(true), now + BodyRendererRefresh);
                bodyRenderers[key] = cached;
            }
            var nameText = pc.cosmetics ? pc.cosmetics.nameText : null;
            var keep = nameText ? nameText.transform : null;
            foreach (var r in cached.renderers)
            {
                if (!r || !r.enabled) continue;
                if (keep && (r.transform == keep || r.transform.IsChildOf(keep))) continue;
                r.enabled = false;
            }
        }
        if (bodyRenderers.Count > seenBodies.Count)
        {
            staleBodies.Clear();
            foreach (var key in bodyRenderers.Keys) if (!seenBodies.Contains(key)) staleBodies.Add(key);
            foreach (var key in staleBodies) bodyRenderers.Remove(key);
        }
    }

    [HarmonyPatch]
    private static class IntroEndPatch
    {
        static System.Reflection.MethodBase TargetMethod() => TownOfHostL.Platform.IntroEndTarget.Method;
        public static void Postfix()
        {
            if (GameSession.Current != null) introEndedAt = Time.realtimeSinceStartup;
        }
    }

    [HarmonyPatch(typeof(AmongUsClient), nameof(AmongUsClient.OnGameEnd))]
    private static class GameEndPatch
    {
        [HarmonyPriority(Priority.First)]
        public static void Postfix() => DespawnAll(sendToServer: true);
    }

    [HarmonyPatch(typeof(PlayerControl), nameof(PlayerControl.CheckMurder))]
    private static class CheckMurderPatch
    {
        [HarmonyPriority(Priority.First)]
        public static bool Prefix(PlayerControl __instance, [HarmonyArgument(0)] PlayerControl target)
        {
            if (!Is(target) && !Is(__instance)) return true;
            Log.Info(Tag, $"CNO へのキルを捨てた: {__instance?.Data?.PlayerName}");
            return false;
        }
    }

    [HarmonyPatch(typeof(NetworkedPlayerInfo), nameof(NetworkedPlayerInfo.Serialize))]
    private static class ShiftKeyPatch
    {
        [HarmonyPriority(Priority.Last)]
        public static void Prefix(NetworkedPlayerInfo __instance, out bool __state)
        {
            __state = false;
            if (all.Count == 0 || !AmongUsClient.Instance || !AmongUsClient.Instance.AmHost || !AnyBody()) return;
            if (!PlayerControl.LocalPlayer || __instance.PlayerId == PlayerControl.LocalPlayer.PlayerId) return;
            var outfits = __instance.Outfits;
            if (outfits.ContainsKey(PlayerOutfitType.Shapeshifted) || !outfits.TryGetValue(PlayerOutfitType.Default, out var real) || real == null) return;
            outfits[PlayerOutfitType.Shapeshifted] = new NetworkedPlayerInfo.PlayerOutfit
            {
                PlayerName = real.PlayerName,
                ColorId = real.ColorId,
                HatId = "",
                SkinId = "",
                VisorId = "",
                PetId = "",
                NamePlateId = "",
            };
            __state = true;
        }

        public static void Finalizer(NetworkedPlayerInfo __instance, bool __state)
        {
            if (__state) __instance.Outfits.Remove(PlayerOutfitType.Shapeshifted);
        }
    }

    [HarmonyPatch(typeof(PlayerControl), nameof(PlayerControl.Shapeshift))]
    private static class RevertedPatch
    {
        public static void Postfix(PlayerControl __instance, [HarmonyArgument(0)] PlayerControl targetPlayer, [HarmonyArgument(1)] bool animate)
        {
            if (all.Count == 0 || !AmongUsClient.Instance.AmHost || Is(__instance) || !targetPlayer) return;
            if (targetPlayer.PlayerId != __instance.PlayerId)
            {
                shiftKeyLost.Remove(__instance.PlayerId);
                return;
            }
            if (__instance.AmOwner || !AnyBody()) return;
            shiftKeyLost[__instance.PlayerId] = Time.realtimeSinceStartup + (animate ? RevertDelay : 0f);
        }
    }

    [HarmonyPatch(typeof(PlayerControl), nameof(PlayerControl.StartMeeting))]
    private static class BeforeMeetingPatch
    {
        public static void Prefix()
        {
            if (shiftKeyLost.Count == 0 || !AmongUsClient.Instance.AmHost) return;
            try { FlushLostShiftKeys(); }
            catch (Exception ex) { Log.Exception(Tag, ex); }
        }
    }

    static CustomNetObject()
    {
        GameSession.Closed += _ => DespawnAll(sendToServer: false);
    }
}
