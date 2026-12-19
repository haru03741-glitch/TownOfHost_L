using System;
using UnityEngine;

namespace TownOfHostL.Platform;

/// <summary>
/// 2D の物理の調べ物のうち、Android の本編の Unity から削られた口の代わり
/// (<c>Physics2D.GetLayerCollisionMask</c>・<c>Physics2D.queriesHitTriggers</c> の書き換え・<c>Physics2D.CircleCast</c>・
/// <c>Collider2D.ClosestPoint</c>)。PC は本物を使う。
/// </summary>
public static class Physics2DCompat
{
    // 本編の層の衝突表 (Physics2DSettings.m_LayerCollisionMatrix)。2026.12.1 の PC 版と Android 版の globalgamemanagers から読み、両方同じだった。
    // PC では本物の GetLayerCollisionMask と同じかを起動の確かめで比べる
    static readonly uint[] CollisionMatrix =
    {
        4294475727, 4294458319, 4294459343, 4294967295, 4294476008, 4294475992, 4294967295, 4294967295,
        4294720207, 4294451663, 4294451405, 4294451663, 4294451663, 4294459343, 4294443209, 4294476024,
        4294443208, 4294443208, 4294443464, 4294967295, 4294967295, 4294967295, 4294967295, 4294967295,
        4294967295, 4294967295, 4294967295, 4294967295, 4294967295, 4294967295, 4294967295, 4294967295,
    };

    /// <summary>その層とぶつかる層のビット</summary>
    public static int LayerCollisionMask(int layer)
    {
#if ANDROID
        return (uint)layer < 32 ? unchecked((int)CollisionMatrix[layer]) : 0;
#else
        return Physics2D.GetLayerCollisionMask(layer);
#endif
    }

    /// <summary>焼き込んだ表の値 (確かめ用)</summary>
    public static int BakedLayerCollisionMask(int layer) => (uint)layer < 32 ? unchecked((int)CollisionMatrix[layer]) : 0;

    /// <summary>
    /// 円を流して、すり抜けない (トリガーでない) 物に最初に当たった所。当たらなければ collider が null。
    /// PC は本物の CircleCast をトリガーを数えない設定で、Android は全部の当たりから一番近いすり抜けない物を選ぶ
    /// </summary>
    public static RaycastHit2D CircleCastSolid(Vector2 origin, float radius, Vector2 direction, float distance, int mask)
    {
#if ANDROID
        var hits = Physics2D.CircleCastAll(origin, radius, direction, distance, mask);
        RaycastHit2D best = default;
        float bestD = float.PositiveInfinity;
        for (int i = 0; i < hits.Length; i++)
        {
            var h = hits[i];
            var c = h.collider;
            if (!c || c.isTrigger || h.distance >= bestD) continue;
            best = h;
            bestD = h.distance;
        }
        return best;
#else
        bool queries = Physics2D.queriesHitTriggers;
        Physics2D.queriesHitTriggers = false;
        try { return Physics2D.CircleCast(origin, radius, direction, distance, mask); }
        finally { Physics2D.queriesHitTriggers = queries; }
#endif
    }

    /// <summary>
    /// 当たり判定の上で、点に一番近い点 (点が中なら点そのもの)。
    /// Android は円・箱・多角形・線を自分で計算し、それ以外の形は外接する箱で近い点をとる
    /// </summary>
    public static Vector2 ClosestPoint(Collider2D c, Vector2 p)
    {
#if ANDROID
        return ClosestPointManual(c, p);
#else
        return c.ClosestPoint(p);
#endif
    }

    public static Vector2 ClosestPointManual(Collider2D c, Vector2 p)
    {
        var t = c.transform;
        var off = c.offset;
        if (c.TryCast<CircleCollider2D>() is { } circle)
        {
            var s = t.lossyScale;
            Vector2 center = t.TransformPoint(off);
            float r = circle.radius * Mathf.Max(Mathf.Abs(s.x), Mathf.Abs(s.y));
            var d = p - center;
            float m = d.magnitude;
            return m <= r ? p : center + d * (r / m);
        }
        if (c.TryCast<BoxCollider2D>() is { } box)
        {
            var h = box.size * 0.5f;
            Span<Vector2> q = stackalloc Vector2[4];
            q[0] = t.TransformPoint(off + new Vector2(-h.x, -h.y));
            q[1] = t.TransformPoint(off + new Vector2(h.x, -h.y));
            q[2] = t.TransformPoint(off + new Vector2(h.x, h.y));
            q[3] = t.TransformPoint(off + new Vector2(-h.x, h.y));
            var near = ClosestOnLoop(q, p, out bool inside);
            return inside ? p : Inflate(near, p, box.edgeRadius);
        }
        if (c.TryCast<PolygonCollider2D>() is { } poly)
        {
            Vector2 best = p;
            float bestD = float.PositiveInfinity;
            bool insideAny = false;
            for (int path = 0; path < poly.pathCount; path++)
            {
                var pts = poly.GetPath(path);
                int n = pts.Length;
                if (n < 2) continue;
                Span<Vector2> w = n <= 256 ? stackalloc Vector2[n] : new Vector2[n];
                for (int i = 0; i < n; i++) w[i] = t.TransformPoint(off + pts[i]);
                var near = ClosestOnLoop(w, p, out bool inside);
                // 多角形の穴 (向きが逆の道) も含め、偶数奇数で中かどうかを決める
                if (inside) insideAny = !insideAny;
                float d = (near - p).sqrMagnitude;
                if (d < bestD) { bestD = d; best = near; }
            }
            return insideAny ? p : best;
        }
        if (c.TryCast<EdgeCollider2D>() is { } edge)
        {
            var pts = edge.points;
            int n = pts.Length;
            if (n == 0) return p;
            Vector2 prev = t.TransformPoint(off + pts[0]);
            Vector2 best = prev;
            float bestD = (prev - p).sqrMagnitude;
            for (int i = 1; i < n; i++)
            {
                Vector2 cur = t.TransformPoint(off + pts[i]);
                var near = ClosestOnSegment(prev, cur, p);
                float d = (near - p).sqrMagnitude;
                if (d < bestD) { bestD = d; best = near; }
                prev = cur;
            }
            return Inflate(best, p, edge.edgeRadius);
        }
        var b = c.bounds;
        return new Vector2(Mathf.Clamp(p.x, b.min.x, b.max.x), Mathf.Clamp(p.y, b.min.y, b.max.y));
    }

    // 縁の丸み (edgeRadius) の分だけ点の方へ寄せる
    static Vector2 Inflate(Vector2 near, Vector2 p, float radius)
    {
        if (radius <= 0f) return near;
        var d = p - near;
        float m = d.magnitude;
        return m <= radius ? p : near + d * (radius / m);
    }

    // 閉じた多角形の辺の上で一番近い点と、点が中にあるか (偶数奇数)
    static Vector2 ClosestOnLoop(ReadOnlySpan<Vector2> q, Vector2 p, out bool inside)
    {
        inside = false;
        Vector2 best = q[0];
        float bestD = float.PositiveInfinity;
        for (int i = 0, j = q.Length - 1; i < q.Length; j = i++)
        {
            Vector2 a = q[j], b = q[i];
            if ((b.y > p.y) != (a.y > p.y) && p.x < (a.x - b.x) * (p.y - b.y) / (a.y - b.y) + b.x) inside = !inside;
            var near = ClosestOnSegment(a, b, p);
            float d = (near - p).sqrMagnitude;
            if (d < bestD) { bestD = d; best = near; }
        }
        return best;
    }

    static Vector2 ClosestOnSegment(Vector2 a, Vector2 b, Vector2 p)
    {
        var ab = b - a;
        float len = ab.sqrMagnitude;
        if (len < 1e-12f) return a;
        float k = Mathf.Clamp01(Vector2.Dot(p - a, ab) / len);
        return a + ab * k;
    }

    /// <summary>
    /// 円の中の物を集める (トリガーは入れない)。Android は <c>queriesHitTriggers</c> を書き換えられないので、集めてから捨てる
    /// </summary>
    public static int OverlapCircleSolid(Vector2 point, float radius, Collider2D[] results, int mask)
    {
#if ANDROID
        int n = Physics2D.OverlapCircleNonAlloc(point, radius, results, mask);
#else
        bool queries = Physics2D.queriesHitTriggers;
        Physics2D.queriesHitTriggers = false;
        int n;
        try { n = Physics2D.OverlapCircleNonAlloc(point, radius, results, mask); }
        finally { Physics2D.queriesHitTriggers = queries; }
#endif
        int k = 0;
        for (int i = 0; i < n; i++)
        {
            var c = results[i];
            if (c && !c.isTrigger) results[k++] = c;
        }
        for (int i = k; i < n; i++) results[i] = null;
        return k;
    }
}
