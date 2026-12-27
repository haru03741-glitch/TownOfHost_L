// Based on https://github.com/haru03741-glitch/More-Roles-Plus src/Options/MenuArt.cs (GPL-3.0)
using System;
using System.Collections.Generic;
using UnityEngine;

namespace TownOfHostL.SettingsUI;

internal static class MenuArt
{
    private const int Size = 64, Radius = 28;
    private static Texture2D _roundTex, _glassTex;
    private static readonly Dictionary<int, Sprite> Rounds = new();
    private static Sprite _glass;
    private static Material _masked;

    public static Sprite Round(float radius)
    {
        int key = (int)(radius * 1000f + 0.5f);
        if (Rounds.TryGetValue(key, out var sp) && sp) return sp;
        var tex = RoundTex();
        sp = Sprite.Create(tex, new Rect(0, 0, Size, Size), new Vector2(0.5f, 0.5f), Radius / radius, 0,
            SpriteMeshType.FullRect, new Vector4(Radius, Radius, Radius, Radius));
        sp.hideFlags = HideFlags.DontUnloadUnusedAsset;
        Rounds[key] = sp;
        return sp;
    }

    private static readonly Dictionary<int, Sprite> Rings = new();

    public static Sprite Ring(float radius, float line)
    {
        int key = (int)(radius * 1000f + 0.5f) * 1000 + (int)(line * 1000f + 0.5f);
        if (Rings.TryGetValue(key, out var sp) && sp) return sp;
        const float lo = Radius, hi = Size - Radius;
        float half = line * (Radius / radius) / 2f;
        var tex = Bake(Size, (x, y) =>
        {
            float dx = x - Math.Clamp(x, lo, hi), dy = y - Math.Clamp(y, lo, hi);
            float d = MathF.Sqrt(dx * dx + dy * dy) - (Radius - 0.5f);
            return Math.Abs(d + half) - half;
        });
        sp = Sprite.Create(tex, new Rect(0, 0, Size, Size), new Vector2(0.5f, 0.5f), Radius / radius, 0,
            SpriteMeshType.FullRect, new Vector4(Radius, Radius, Radius, Radius));
        sp.hideFlags = HideFlags.DontUnloadUnusedAsset;
        Rings[key] = sp;
        return sp;
    }

    public static Material Masked(SpriteRenderer vanillaMasked)
    {
        if (_masked || !vanillaMasked || !vanillaMasked.sharedMaterial) return _masked;
        _masked = new Material(vanillaMasked.sharedMaterial) { name = "TohlMaskedPanel" };
        _masked.hideFlags = HideFlags.DontUnloadUnusedAsset;
        return _masked;
    }

    public static SpriteRenderer Panel(Transform parent, string name, float radius, Vector2 size, Vector3 pos, Color c, Material material)
    {
        var go = new GameObject(name);
        go.layer = parent.gameObject.layer;
        go.transform.SetParent(parent, false);
        go.transform.localPosition = pos;
        var sr = go.AddComponent<SpriteRenderer>();
        if (material) sr.sharedMaterial = material;
        sr.sprite = Round(radius);
        sr.drawMode = SpriteDrawMode.Sliced;
        sr.size = size;
        sr.color = c;
        return sr;
    }

    private static Texture2D RoundTex()
    {
        if (_roundTex) return _roundTex;
        const float lo = Radius, hi = Size - Radius;
        _roundTex = Bake(Size, (x, y) =>
        {
            float cx = Math.Clamp(x, lo, hi), cy = Math.Clamp(y, lo, hi);
            float dx = x - cx, dy = y - cy;
            return MathF.Sqrt(dx * dx + dy * dy) - (Radius - 0.5f);
        });
        return _roundTex;
    }

    private static Texture2D Bake(int n, Func<float, float, float> dist)
    {
        var px = new byte[n * n * 4];
        for (int y = 0; y < n; y++)
        for (int x = 0; x < n; x++)
        {
            float d = dist(x + 0.5f, y + 0.5f);
            float a = Math.Clamp(0.5f - d, 0f, 1f);
            int i = (y * n + x) * 4;
            px[i] = px[i + 1] = px[i + 2] = 255;
            px[i + 3] = (byte)(a * 255f + 0.5f);
        }
        var tex = new Texture2D(n, n, TextureFormat.RGBA32, false) { name = "TohlMenuArt" };
        tex.filterMode = FilterMode.Bilinear;
        tex.wrapMode = TextureWrapMode.Clamp;
        tex.LoadRawTextureData(px);
        tex.Apply(false, true);
        tex.hideFlags = HideFlags.DontUnloadUnusedAsset;
        return tex;
    }
}
