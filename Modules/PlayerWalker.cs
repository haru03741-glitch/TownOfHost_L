using System.Collections.Generic;
using Hazel;
using TownOfHostL.Attributes;
using UnityEngine;

namespace TownOfHostL.Modules;

public static class PlayerWalker
{
    private const float MinInterval = 0.25f;
    private const float WallMargin = 0.1f;
    private const float MinStep = 0.15f;
    private const float FootRadius = 0.15f;
    private const float Overshoot = 0.6f;
    private const float PetTrail = 0.5f;

    private const int MaxPerSecond = 8;

    private static readonly Dictionary<byte, float> lastSentAt = new();
    private static readonly HashSet<byte> walking = new();
    private static readonly Queue<float> sentTimes = new();
    private static readonly Dictionary<byte, float> arriveAt = new();

    [GameModuleInitializer]
    public static void Init()
    {
        lastSentAt.Clear();
        walking.Clear();
        sentTimes.Clear();
        arriveAt.Clear();
    }

    private static bool TakeBudget(int count, float now)
    {
        while (sentTimes.Count > 0 && now - sentTimes.Peek() >= 1f) sentTimes.Dequeue();
        if (sentTimes.Count + count > MaxPerSecond) return false;
        for (int i = 0; i < count; i++) sentTimes.Enqueue(now);
        return true;
    }

    public static bool IsWalking(byte playerId) => walking.Contains(playerId);

    public static string BlockReason(PlayerControl pc)
    {
        if (pc == null || !AmongUsClient.Instance.AmHost) return "host";
        if (ShipStatus.Instance == null || !GameStates.IsInTask || !Main.IsSetRoleFinished) return "not in task";
        if (AmongUsClient.Instance.IsGameOver || GameEndChecker.EndingStarted) return "game over";
        if (GameStates.InMeetingUntilRevert) return "meeting";
        if (!pc.IsAlive() || pc.Data == null || pc.Data.Disconnected) return "dead";
        if (!pc.AmOwner && pc.LacksClient(nameof(PlayerWalker))) return "no client";
        if (TempGhost.IsGhost(pc)) return "ghost";
        if (!PetAbility.IsPet(pc.Data.DefaultOutfit?.PetId)) return "no pet";
        if (pc.inVent || pc.walkingToVent || VentCage.IsCaged(pc) || pc.MyPhysics.Animations.IsPlayingEnterVentAnimation()) return "in vent";
        if (pc.onLadder || pc.inMovingPlat || pc.MyPhysics.Animations.IsPlayingAnyLadderAnimation()) return "moving";
        return null;
    }

    public static bool WalkTo(PlayerControl pc, Vector2 target)
    {
        if (BlockReason(pc) != null) return false;
        float now = Time.realtimeSinceStartup;
        if (lastSentAt.TryGetValue(pc.PlayerId, out var last) && now - last < MinInterval) return false;

        var from = pc.GetTruePosition();
        var to = ClampToWall(pc, from, target, out var wallNormal);
        if ((to - from).sqrMagnitude < MinStep * MinStep)
        {
            if (wallNormal == Vector2.zero) return false;
            var rest = target - from;
            to = ClampToWall(pc, from, from + rest - Vector2.Dot(rest, wallNormal) * wallNormal, out _);
            if ((to - from).sqrMagnitude < MinStep * MinStep) return false;
        }
        if (!pc.AmOwner && !TakeBudget(2, now)) return false;

        lastSentAt[pc.PlayerId] = now;
        walking.Add(pc.PlayerId);
        float dist = (to - from).magnitude;
        var dir = (to - from) / dist;
        var aim = to + dir * Overshoot;
        var petPos = PetSpot(pc, from - dir * PetTrail);
        arriveAt[pc.PlayerId] = now + dist / Mathf.Max(0.1f, pc.MyPhysics.Speed);
        if (pc.AmOwner)
        {
            try
            {
                pc.MyPhysics.CancelPet();
                pc.MyPhysics.PetPet(aim, petPos);
            }
            catch (System.Exception ex) { Logger.Exception(ex, nameof(PlayerWalker)); }
            return true;
        }
        SendCancel(pc);
        var writer = AmongUsClient.Instance.StartRpcImmediately(pc.MyPhysics.NetId, (byte)RpcCalls.Pet, SendOption.Reliable, pc.OwnerId);
        NetHelpers.WriteVector2(aim, writer);
        NetHelpers.WriteVector2(petPos, writer);
        AmongUsClient.Instance.FinishRpcImmediately(writer);
        return true;
    }

    public static void Tick(PlayerControl pc)
    {
        if (pc == null || !arriveAt.TryGetValue(pc.PlayerId, out var at)) return;
        float now = Time.realtimeSinceStartup;
        if (now < at) return;
        if (!walking.Contains(pc.PlayerId) || !AmongUsClient.Instance.AmHost || pc.Data == null || pc.Data.Disconnected
            || AmongUsClient.Instance.IsGameOver || GameEndChecker.EndingStarted
            || MeetingHud.Instance || MeetingStates.MeetingCalled || AntiBlackout.IsCached || AntiBlackout.IsRevertPending)
        {
            arriveAt.Remove(pc.PlayerId);
            return;
        }
        if (pc.AmOwner)
        {
            arriveAt.Remove(pc.PlayerId);
            try { pc.MyPhysics.CancelPet(); }
            catch (System.Exception ex) { Logger.Exception(ex, nameof(PlayerWalker)); }
            return;
        }
        if (!TakeBudget(1, now)) return;
        arriveAt.Remove(pc.PlayerId);
        SendCancel(pc);
    }

    private static Vector2 PetSpot(PlayerControl pc, Vector2 fallback)
    {
        try
        {
            var cosmetics = pc.cosmetics;
            var pet = cosmetics != null ? cosmetics.CurrentPet : null;
            if (pet != null) return pet.transform.position;
        }
        catch (System.Exception ex) { Logger.Exception(ex, nameof(PlayerWalker)); }
        return fallback;
    }

    public static void Stop(PlayerControl pc)
    {
        if (pc == null || !walking.Remove(pc.PlayerId)) return;
        lastSentAt.Remove(pc.PlayerId);
        arriveAt.Remove(pc.PlayerId);
        if (!AmongUsClient.Instance.AmHost || pc.Data == null || pc.Data.Disconnected) return;
        if (AmongUsClient.Instance.IsGameOver || GameEndChecker.EndingStarted) return;
        if (pc.AmOwner)
        {
            try { pc.MyPhysics.CancelPet(); }
            catch (System.Exception ex) { Logger.Exception(ex, nameof(PlayerWalker)); }
            return;
        }
        float now = Time.realtimeSinceStartup;
        TakeBudget(0, now);
        sentTimes.Enqueue(now);
        SendCancel(pc);
    }

    public static void Forget(PlayerControl pc)
    {
        if (pc == null) return;
        walking.Remove(pc.PlayerId);
        lastSentAt.Remove(pc.PlayerId);
        arriveAt.Remove(pc.PlayerId);
    }

    private static void SendCancel(PlayerControl pc)
    {
        if (pc.MyPhysics == null || pc.OwnerId < 0) return;
        var writer = AmongUsClient.Instance.StartRpcImmediately(pc.MyPhysics.NetId, (byte)RpcCalls.CancelPet, SendOption.Reliable, pc.OwnerId);
        AmongUsClient.Instance.FinishRpcImmediately(writer);
    }

    public static Vector2 ClampToWall(PlayerControl pc, Vector2 from, Vector2 target, out Vector2 wallNormal)
    {
        wallNormal = Vector2.zero;
        var dir = target - from;
        float dist = dir.magnitude;
        if (dist < 1e-4f) return from;
        int layer = pc.gameObject.layer;
        int mask = Platform.Physics2DCompat.LayerCollisionMask(layer) & ~(1 << layer);
        var hit = Platform.Physics2DCompat.CircleCastSolid(from, FootRadius, dir / dist, dist, mask);
        if (!hit.collider) return target;
        wallNormal = hit.normal;
        return from + dir / dist * Mathf.Max(0f, hit.distance - WallMargin);
    }
}
