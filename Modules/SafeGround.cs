using System.Collections.Generic;
using UnityEngine;

namespace TownOfHostL.Modules;

public static class SafeGround
{
    private const float Step = 0.3f;
    private const float BodyRadius = 0.2f;
    private const float AnchorReach = 0.75f;
    private const float SearchRadius = 6f;
    private const float NudgeDistance = 0.5f;
    private const int MaxCells = 3000;
    private const int Half = 200;
    private const int Width = Half * 2 + 1;
    private const float FeetOffset = 0.3636f;

    private enum Result { Reached, Closed, TooWide }

    private static readonly int[] sideX = { 1, -1, 0, 0 };
    private static readonly int[] sideY = { 0, 0, 1, -1 };
    private static readonly Collider2D[] buffer = new Collider2D[16];

    public static bool TryFind(Vector2 feet, out Vector2 safe) => TryFind(feet, out safe, out _);

    private static bool TryFind(Vector2 feet, out Vector2 safe, out bool walkable)
    {
        safe = feet;
        walkable = false;
        var anchors = Anchors();
        if (anchors.Count == 0) return false;
        int mask = BodyMask();
        var closed = new bool[Width * Width];

        switch (Flood(feet, 0, 0, anchors, mask, closed))
        {
            case Result.Reached:
                walkable = true;
                return false;
            case Result.TooWide when TempGhost.IsStandable(feet): return false;
        }

        foreach (var (cx, cy) in CellsByDistance())
        {
            if (closed[Index(cx, cy)]) continue;
            var at = new Vector2(feet.x + cx * Step, feet.y + cy * Step);
            if (Platform.Physics2DCompat.OverlapCircleSolid(at, BodyRadius, buffer, mask) != 0) continue;
            if (Flood(feet, cx, cy, anchors, mask, closed) != Result.Reached) continue;
            float dist = Vector2.Distance(at, feet);
            walkable = dist <= NudgeDistance && !Blocked(feet, at, 0.02f, mask);
            if (walkable) return false;
            safe = at;
            return true;
        }
        return false;
    }

    public static bool BringBack(PlayerControl pc)
    {
        if (pc == null || pc.inVent || pc.walkingToVent || pc.onLadder || pc.inMovingPlat) return false;
        var feet = pc.GetTruePosition();
        if (!TryFind(feet, out var safe, out bool walkable)) return walkable;
        Logger.Info($"歩いて出られない所にいたので戻す: {pc.GetNameWithRole()} {feet} → {safe}", "SafeGround");
        pc.RpcSnapTo(safe + new Vector2(0f, FeetOffset), force: true);
        return true;
    }

    private static List<Vector2> Anchors()
    {
        var list = new List<Vector2>();
        if (!ShipStatus.Instance) return list;
        foreach (var vent in ShipStatus.Instance.AllVents)
            if (vent) list.Add(vent.transform.position);
        foreach (var ladder in Object.FindObjectsOfType<Ladder>())
            if (ladder) list.Add(ladder.transform.position);
        return list;
    }

    private static int BodyMask()
    {
        int layer = LayerMask.NameToLayer("Players");
        return Platform.Physics2DCompat.LayerCollisionMask(layer) & ~(1 << layer);
    }

    private static int Index(int x, int y) => (y + Half) * Width + x + Half;

    private static Result Flood(Vector2 origin, int startX, int startY, List<Vector2> anchors, int mask, bool[] closed)
    {
        var seen = new bool[Width * Width];
        var queue = new List<(int X, int Y)> { (startX, startY) };
        seen[Index(startX, startY)] = true;
        var result = Result.Closed;
        for (int head = 0; head < queue.Count; head++)
        {
            var (x, y) = queue[head];
            float atX = origin.x + x * Step, atY = origin.y + y * Step;
            foreach (var anchor in anchors)
            {
                float dx = anchor.x - atX, dy = anchor.y - atY;
                if (dx * dx + dy * dy <= AnchorReach * AnchorReach && !Blocked(new(atX, atY), anchor, 0.02f, mask))
                    return Result.Reached;
            }
            if (queue.Count >= MaxCells)
            {
                result = Result.TooWide;
                break;
            }
            for (int i = 0; i < sideX.Length; i++)
            {
                int nx = x + sideX[i], ny = y + sideY[i];
                if (nx is <= -Half or >= Half || ny is <= -Half or >= Half || seen[Index(nx, ny)]) continue;
                if (Blocked(new(atX, atY), new(origin.x + nx * Step, origin.y + ny * Step), BodyRadius, mask)) continue;
                seen[Index(nx, ny)] = true;
                queue.Add((nx, ny));
            }
        }
        foreach (var (x, y) in queue) closed[Index(x, y)] = true;
        return result;
    }

    private static bool Blocked(Vector2 from, Vector2 to, float radius, int mask)
    {
        var way = to - from;
        float dist = way.magnitude;
        if (dist < 1e-4f) return false;
        var hit = Platform.Physics2DCompat.CircleCastSolid(from, radius, way / dist, dist, mask);
        return hit.collider && !hit.collider.GetComponentInParent<SomeKindaDoor>();
    }

    private static List<(int X, int Y)> CellsByDistance()
    {
        int n = Mathf.CeilToInt(SearchRadius / Step);
        var cells = new List<(int X, int Y)>();
        for (int x = -n; x <= n; x++)
            for (int y = -n; y <= n; y++)
                if (x * x + y * y is > 0 and var d && d <= n * n) cells.Add((x, y));
        cells.Sort((a, b) => (a.X * a.X + a.Y * a.Y).CompareTo(b.X * b.X + b.Y * b.Y));
        return cells;
    }
}
