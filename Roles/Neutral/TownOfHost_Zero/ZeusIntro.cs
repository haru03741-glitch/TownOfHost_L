// Ported from TownOfHost_Zero (GPL-3.0) https://github.com/botsu221211/TownOfHost_Zero
using System;
using System.Collections;
using System.Collections.Generic;
using BepInEx.Unity.IL2CPP.Utils.Collections;
using TMPro;
using UnityEngine;
using Mathf = TownOfHostL.Modules.FastMath;
using V2 = System.Numerics.Vector2;

using TownOfHostL.Roles.Core;

namespace TownOfHostL.Modules;

public static class ZeusIntro
{
    private const float SkyIn = 0.4f, FlickerFrom = 0.3f, TextIn = 0.25f;
    private const float StrikeAt = 1.1f, SideGap = 0.22f, BoltLife = 0.55f, FlashFade = 0.35f, ShakeTime = 0.35f;
    private const float HaloTime = 0.6f, SparkUntil = 2.4f;
    private const float TripleChance = 0.1f;
    private const int CloudCount = 9, SparkCount = 4;
    private static readonly Color BoltColor = new(0.85f, 0.92f, 1f), GoldGlow = new(1f, 0.82f, 0.35f);

    public static void TryPlay(IntroCutscene intro)
    {
        try
        {
            if (intro == null || PlayerControl.LocalPlayer == null || PlayerControl.LocalPlayer.GetCustomRole() != CustomRoles.Zeus) return;
            intro.StartCoroutine(Co(intro).WrapToIl2Cpp());
        }
        catch (Exception ex) { Logger.Exception(ex, nameof(ZeusIntro)); }
    }

    private static IEnumerator Co(IntroCutscene intro)
    {
        yield return new WaitForSeconds(0.05f);
        Parts parts = null;
        var built = Time.realtimeSinceStartup;
        try { parts = Build(intro); }
        catch (Exception ex) { Logger.Exception(ex, nameof(ZeusIntro)); }
        if (parts == null) yield break;
        Logger.Info($"ゼウスの発表の演出を始めた (三連雷={parts.Bolts.Count > 1}・準備 {(Time.realtimeSinceStartup - built) * 1000f:0}ms)", nameof(ZeusIntro));
        var t0 = Time.time;
        var struck = 0;
        while (intro != null && parts.Root != null)
        {
            try { Step(parts, Time.time - t0, ref struck); }
            catch (Exception ex) { Logger.Exception(ex, nameof(ZeusIntro)); yield break; }
            yield return null;
        }
    }

    private sealed class Bolt
    {
        public SpriteRenderer Sr;
        public float At;
    }
    private sealed class Cloud
    {
        public SpriteRenderer Sr;
        public Vector3 Base;
        public float Speed, Shade, FlashAt;
    }
    private sealed class Spark
    {
        public SpriteRenderer Sr;
        public float Next;
    }

    private sealed class Parts
    {
        public GameObject Root;
        public float W, H;
        public Vector3 RootPos, Target, Center;
        public float BoxW, BoxH;
        public SpriteRenderer Night, Glow, Halo, Flash;
        public readonly List<Bolt> Bolts = new();
        public readonly List<Cloud> Clouds = new();
        public readonly List<Spark> Sparks = new();
        public Texture2D[] SparkTex;
        public IntroCutscene Intro;
        public System.Random Rng;
    }

    private static Parts Build(IntroCutscene intro)
    {
        var cam = Camera.main;
        if (cam == null || intro.RoleText == null) return null;
        var tf = intro.transform;
        var scale = tf.lossyScale.y > 0.0001f ? tf.lossyScale.y : 1f;
        var h = cam.orthographicSize * 2f / scale + 0.4f;
        var w = h * cam.aspect + 0.4f;
        var c = tf.InverseTransformPoint(cam.transform.position);
        var rt = intro.RoleText.transform;
        intro.RoleText.ForceMeshUpdate();
        var rp = tf.InverseTransformPoint(rt.TransformPoint(intro.RoleText.textBounds.center));
        var rz = tf.InverseTransformPoint(rt.position).z;
        var layer = intro.RoleText.gameObject.layer;
        var black = tf.Find("FrontMost");
        var z = black != null ? black.localPosition.z - 1.5f : rz + 2f;
        var halfH = intro.RoleText.textBounds.extents.y * rt.lossyScale.y / scale;
        var halfW = intro.RoleText.textBounds.extents.x * rt.lossyScale.x / scale;

        var root = new GameObject("TohlZeusIntro") { layer = layer };
        root.transform.SetParent(tf, false);
        var p = new Parts
        {
            Root = root, W = w, H = h, RootPos = root.transform.localPosition,
            Target = new Vector3(rp.x, rp.y, rz), Center = new Vector3(c.x, c.y, z),
            BoxW = halfW * 2f, BoxH = halfH * 2f, Rng = new System.Random(),
        };

        p.Night = Quad(root, "Night", Tex(4, 64, (_, y) => 1f), c.x, c.y, z, w, h, layer);
        var puff = Tex(64, 64, (x, y) => { var d = Mathf.Clamp01(1f - Mathf.Sqrt(x * x + y * y) * 2f); return d * d * (3f - 2f * d); });
        for (var i = 0; i < CloudCount; i++)
        {
            var cx = c.x - w * 0.55f + w * 1.1f * (i + (float)p.Rng.NextDouble() * 0.6f) / CloudCount;
            var cy = c.y + h * (0.28f + 0.2f * (float)p.Rng.NextDouble());
            var cw = w * (0.35f + 0.2f * (float)p.Rng.NextDouble());
            var sr = Quad(root, "Cloud", puff, cx, cy, z - 0.01f - i * 0.001f, cw, cw * 0.38f, layer);
            p.Clouds.Add(new Cloud
            {
                Sr = sr, Base = sr.transform.localPosition, Speed = 0.02f + 0.03f * (float)p.Rng.NextDouble(),
                Shade = 0.16f + 0.1f * (float)p.Rng.NextDouble(), FlashAt = -10f,
            });
        }
        var top = c.y + h * 0.5f;
        void AddBolt(float x, float bottom, float at, int seed)
        {
            var len = top - bottom;
            var sr = Quad(root, "Bolt", BoltTexture(seed), x, bottom + len / 2f, z - 0.05f, len * 0.22f, len, layer);
            p.Bolts.Add(new Bolt { Sr = sr, At = at });
        }
        if (p.Rng.NextDouble() < TripleChance)
        {
            AddBolt(rp.x - w * 0.3f, rp.y - h * 0.15f, StrikeAt - SideGap * 2f, p.Rng.Next());
            AddBolt(rp.x + w * 0.28f, rp.y - h * 0.2f, StrikeAt - SideGap, p.Rng.Next());
        }
        AddBolt(rp.x, rp.y, StrikeAt, p.Rng.Next());

        var dot = Tex(32, 32, (x, y) => { var d = Mathf.Clamp01(1f - Mathf.Sqrt(x * x + y * y) * 2f); return d * d; });
        p.Glow = Quad(root, "Glow", dot, rp.x, rp.y, z - 0.06f, p.BoxW * 1.9f + h * 0.1f, p.BoxH * 3f + h * 0.08f, layer);
        p.Halo = Quad(root, "Halo", Tex(256, 256, (x, y) =>
        {
            var r = Mathf.Sqrt(x * x + y * y);
            return Mathf.Clamp01(1f - Mathf.Abs(r - 0.44f) / 0.012f);
        }), rp.x, rp.y, z - 0.07f, 1f, 1f, layer);
        p.SparkTex = new[] { SparkTexture(p.Rng.Next()), SparkTexture(p.Rng.Next()), SparkTexture(p.Rng.Next()) };
        for (var i = 0; i < SparkCount; i++)
            p.Sparks.Add(new Spark { Sr = Quad(root, "Spark", p.SparkTex[i % p.SparkTex.Length], rp.x, rp.y, rz - 0.2f, h * 0.05f, h * 0.12f, layer), Next = StrikeAt + 0.1f * i });
        p.Flash = Quad(root, "Flash", Solid(), c.x, c.y, rz - 0.5f, w, h, layer);

        if (intro.YouAreText != null) intro.YouAreText.gameObject.SetActive(false);
        p.Intro = intro;
        return p;
    }

    private static Texture2D BoltTexture(int seed)
    {
        const int tw = 96, th = 512;
        var rng = new System.Random(seed);
        var lines = new List<(V2 a, V2 b, float width)>();
        var pts = new List<V2> { new(tw / 2f, th - 2f), new(tw / 2f, 2f) };
        var spread = tw * 0.32f;
        for (var round = 0; round < 5; round++)
        {
            var next = new List<V2> { pts[0] };
            for (var i = 0; i < pts.Count - 1; i++)
            {
                var mid = (pts[i] + pts[i + 1]) / 2f;
                mid.X = Mathf.Clamp(mid.X + ((float)rng.NextDouble() * 2f - 1f) * spread, 8f, tw - 8f);
                next.Add(mid);
                next.Add(pts[i + 1]);
            }
            pts = next;
            spread *= 0.55f;
        }
        for (var i = 0; i < pts.Count - 1; i++) lines.Add((pts[i], pts[i + 1], 2.2f));
        for (var b = 0; b < 2; b++)
        {
            var from = pts[pts.Count / 4 + rng.Next(pts.Count / 2)];
            var dir = V2.Normalize(new V2(rng.Next(2) == 0 ? -1f : 1f, -1.6f));
            var cur = from;
            for (var s = 0; s < 4; s++)
            {
                var nxt = cur + (dir * 22f) + new V2(((float)rng.NextDouble() - 0.5f) * 14f, 0f);
                nxt.X = Mathf.Clamp(nxt.X, 4f, tw - 4f);
                lines.Add((cur, nxt, 1.1f));
                cur = nxt;
            }
        }
        return Tex(tw, th, (x, y) =>
        {
            var px = new V2((x + 0.5f) * tw, (y + 0.5f) * th);
            var best = 0f;
            foreach (var (a, b2, width) in lines)
            {
                var d = DistanceToSegment(px, a, b2);
                var v = d < width ? 1f : 0.5f * Mathf.Exp(-(d - width) / 5f) * (width / 2.2f);
                if (v > best) best = v;
            }
            return best;
        });
    }

    private static Texture2D SparkTexture(int seed)
    {
        const int tw = 24, th = 64;
        var rng = new System.Random(seed);
        var pts = new V2[5];
        for (var i = 0; i < pts.Length; i++)
            pts[i] = new V2(tw / 2f + (i == 0 || i == pts.Length - 1 ? 0f : ((float)rng.NextDouble() - 0.5f) * tw * 0.7f), th - 2f - (th - 4f) * i / (pts.Length - 1));
        return Tex(tw, th, (x, y) =>
        {
            var px = new V2((x + 0.5f) * tw, (y + 0.5f) * th);
            var d = float.MaxValue;
            for (var i = 0; i < pts.Length - 1; i++) d = Mathf.Min(d, DistanceToSegment(px, pts[i], pts[i + 1]));
            return d < 1.3f ? 1f : 0.45f * Mathf.Exp(-(d - 1.3f) / 2.5f);
        });
    }

    private static float DistanceToSegment(V2 p, V2 a, V2 b)
    {
        var ab = b - a;
        var t = Mathf.Clamp01(V2.Dot(p - a, ab) / Mathf.Max(ab.LengthSquared(), 0.0001f));
        return V2.Distance(p, a + ab * t);
    }

    private static void PlayClink(float volume)
    {
        var clip = RoleManager.Instance != null && RoleManager.Instance.protectAnim != null ? RoleManager.Instance.protectAnim.UseSound : null;
        if (clip == null && PlayerControl.LocalPlayer != null) clip = PlayerControl.LocalPlayer.KillSfx;
        if (clip != null) SoundManager.Instance.PlaySound(clip, false, volume);
    }

    private static float Ease(float x)
    {
        x = Mathf.Clamp01(x);
        return 1f - (1f - x) * (1f - x);
    }

    private static SpriteRenderer Quad(GameObject parent, string name, Texture2D tex, float x, float y, float z, float w, float h, int layer)
    {
        var go = new GameObject(name) { layer = layer };
        go.transform.SetParent(parent.transform, false);
        go.transform.localPosition = new Vector3(x, y, z);
        var sr = go.AddComponent<SpriteRenderer>();
        sr.sprite = Sprite.Create(tex, new Rect(0, 0, tex.width, tex.height), new Vector2(0.5f, 0.5f), tex.width);
        go.transform.localScale = new Vector3(w, h * tex.width / tex.height, 1f);
        sr.color = Color.clear;
        return sr;
    }

    private static Texture2D Tex(int w, int h, Func<float, float, float> alpha)
    {
        return Raw(w, h, (x, y) => (1f, 1f, 1f, alpha((x + 0.5f) / w - 0.5f, (y + 0.5f) / h - 0.5f)));
    }

    private static Texture2D Raw(int w, int h, Func<int, int, (float r, float g, float b, float a)> pixel)
    {
        var data = new byte[w * h * 4];
        for (var y = 0; y < h; y++)
            for (var x = 0; x < w; x++)
            {
                var (r, g, b, a) = pixel(x, y);
                var i = (y * w + x) * 4;
                data[i] = B(a); data[i + 1] = B(r); data[i + 2] = B(g); data[i + 3] = B(b);
            }
        var tex = NewTexture(w, h);
        tex.LoadRawTextureData((Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppStructArray<byte>)data);
        tex.Apply();
        return tex;
    }

    private static Texture2D NewTexture(int w, int h) => new(w, h, TextureFormat.ARGB32, false) { filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp };
    private static byte B(float v) => (byte)(Mathf.Clamp01(v) * 255f + 0.5f);
    private static Texture2D Solid() => Tex(4, 4, (_, _) => 1f);

    private static float BoltAlpha(float s)
    {
        if (s < 0f || s > BoltLife) return 0f;
        if (s < 0.06f) return 1f;
        if (s < 0.1f) return 0.15f;
        if (s < 0.16f) return 0.95f;
        return 0.9f * (1f - (s - 0.16f) / (BoltLife - 0.16f));
    }

    private static void Step(Parts p, float t, ref int struck)
    {
        var sky = Ease(t / SkyIn);
        var lastStrike = float.NegativeInfinity;
        foreach (var b in p.Bolts) if (t >= b.At) lastStrike = Mathf.Max(lastStrike, b.At);
        var since = t - lastStrike;
        var lit = since >= 0f && since < 0.5f ? 0.12f * (1f - since / 0.5f) : 0f;
        p.Night.color = new Color(0.02f + lit, 0.03f + lit, 0.07f + lit * 1.2f, 1f);

        foreach (var cl in p.Clouds)
        {
            cl.Sr.transform.localPosition = cl.Base + new Vector3(Mathf.Sin(t * cl.Speed * 6f) * p.W * 0.02f + t * cl.Speed * p.W * 0.05f, 0f, 0f);
            if (t > FlickerFrom && t < StrikeAt + 1.5f && cl.FlashAt + 0.4f < t && p.Rng.NextDouble() < 0.012) cl.FlashAt = t;
            var f = t - cl.FlashAt;
            var flicker = f >= 0f && f < 0.18f ? (f < 0.05f || (f > 0.09f && f < 0.13f) ? 0.55f : 0.15f) : 0f;
            var shade = cl.Shade + flicker + lit;
            cl.Sr.color = new Color(shade * 0.9f, shade * 0.95f, shade * 1.15f + 0.03f, 0.9f * sky);
        }

        for (var i = 0; i < p.Bolts.Count; i++)
        {
            var b = p.Bolts[i];
            var s = t - b.At;
            var a = BoltAlpha(s);
            b.Sr.color = new Color(BoltColor.r, BoltColor.g, BoltColor.b, a);
            if (s >= 0f && struck <= i)
            {
                struck = i + 1;
                var main = i == p.Bolts.Count - 1;
                if (PlayerControl.LocalPlayer != null && PlayerControl.LocalPlayer.KillSfx != null)
                    SoundManager.Instance.PlaySound(PlayerControl.LocalPlayer.KillSfx, false, main ? 1f : 0.55f);
                if (main) PlayClink(0.5f);
            }
        }

        var mainAt = p.Bolts[^1].At;
        var strength = lastStrike >= mainAt ? 1f : 0.5f;
        p.Flash.color = new Color(0.92f, 0.96f, 1f, since >= 0f ? 0.7f * strength * (1f - Mathf.Clamp01(since / FlashFade)) : 0f);
        var shake = since >= 0f ? strength * (1f - Mathf.Clamp01(since / ShakeTime)) : 0f;
        p.Root.transform.localPosition = p.RootPos + new Vector3(Mathf.Sin(t * 83f), Mathf.Cos(t * 67f), 0f) * 0.1f * shake;

        var after = t - mainAt;
        var gk = after < 0f ? 0f : Ease(after / 0.3f);
        p.Glow.color = new Color(GoldGlow.r, GoldGlow.g, GoldGlow.b, 0.45f * gk * (0.85f + 0.15f * Mathf.Sin(t * 5f)));
        var hk = after < 0f ? 0f : Mathf.Clamp01(after / HaloTime);
        var hs = Mathf.Max(p.BoxW, p.BoxH) * Mathf.Lerp(0.6f, 1.6f, Ease(hk));
        p.Halo.transform.localScale = new Vector3(hs, hs, 1f);
        p.Halo.color = new Color(1f, 0.95f, 0.75f, after < 0f ? 0f : 0.85f * (1f - hk) + 0.25f * hk);
        foreach (var sp in p.Sparks)
        {
            if (after < 0f || t > SparkUntil) { sp.Sr.color = Color.clear; continue; }
            if (t >= sp.Next)
            {
                var ang = (float)p.Rng.NextDouble() * Mathf.PI * 2f;
                sp.Sr.transform.localPosition = new Vector3(
                    p.Target.x + Mathf.Cos(ang) * (p.BoxW * 0.5f + p.H * 0.02f),
                    p.Target.y + Mathf.Sin(ang) * (p.BoxH * 0.5f + p.H * 0.02f), p.Target.z - 0.2f);
                sp.Sr.transform.localRotation = Quaternion.Euler(0f, 0f, ((float)p.Rng.NextDouble() - 0.5f) * 70f);
                sp.Sr.sprite = Sprite.Create(p.SparkTex[p.Rng.Next(p.SparkTex.Length)], sp.Sr.sprite.rect, new Vector2(0.5f, 0.5f), sp.Sr.sprite.pixelsPerUnit);
                sp.Next = t + 0.12f + 0.25f * (float)p.Rng.NextDouble();
            }
            var left = sp.Next - t;
            sp.Sr.color = new Color(0.85f, 0.93f, 1f, left > 0.06f ? 0.9f : 0f);
        }
    }
}

internal static class FastMath
{
    public const float PI = MathF.PI, Deg2Rad = MathF.PI / 180f, Rad2Deg = 180f / MathF.PI;

    public static float Abs(float v) => MathF.Abs(v);
    public static float Sqrt(float v) => MathF.Sqrt(v);
    public static float Sin(float v) => MathF.Sin(v);
    public static float Cos(float v) => MathF.Cos(v);
    public static float Exp(float v) => MathF.Exp(v);
    public static float Pow(float a, float b) => MathF.Pow(a, b);
    public static float Atan2(float y, float x) => MathF.Atan2(y, x);
    public static float Floor(float v) => MathF.Floor(v);
    public static float Round(float v) => MathF.Round(v);
    public static int RoundToInt(float v) => (int)MathF.Round(v);
    public static int CeilToInt(float v) => (int)MathF.Ceiling(v);
    public static float Max(float a, float b) => a > b ? a : b;
    public static float Min(float a, float b) => a < b ? a : b;
    public static int Max(int a, int b) => a > b ? a : b;
    public static int Min(int a, int b) => a < b ? a : b;
    public static float Clamp(float v, float min, float max) => v < min ? min : v > max ? max : v;
    public static int Clamp(int v, int min, int max) => v < min ? min : v > max ? max : v;
    public static float Clamp01(float v) => v < 0f ? 0f : v > 1f ? 1f : v;
    public static float Lerp(float a, float b, float t) => a + (b - a) * Clamp01(t);
    public static float Repeat(float t, float length) => Clamp(t - MathF.Floor(t / length) * length, 0f, length);
    public static float DeltaAngle(float current, float target)
    {
        var d = Repeat(target - current, 360f);
        return d > 180f ? d - 360f : d;
    }
}
