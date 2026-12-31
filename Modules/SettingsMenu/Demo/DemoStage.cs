using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;

namespace TownOfHostL.SettingsUI;

internal sealed class DemoStage
{
    internal static readonly Color Red = new(1f, 0.25f, 0.25f), Cyan = new(0.35f, 0.85f, 1f), Lime = new(0.4f, 0.95f, 0.4f), Gold = new(1f, 0.82f, 0.25f),
        Gray = new(0.42f, 0.45f, 0.52f), White = Color.white, Back = new(0.13f, 0.15f, 0.19f), Floor = new(0.2f, 0.23f, 0.29f), Night = new(0.02f, 0.02f, 0.04f);

    private readonly Transform _root;
    private readonly int _order, _layer;
    private readonly List<(SpriteRenderer r, Transform t)> _parts = new();
    private readonly List<(TextMeshPro t, string was)> _texts = new();
    private int _part, _text, _shownParts, _shownTexts;

    internal DemoStage(Transform parent, Vector3 at, int order, int layer)
    {
        _root = Widget.Node("Stage", parent, layer).transform;
        _root.localPosition = at;
        _order = order;
        _layer = layer;
    }

    internal void Begin()
    {
        _part = _text = 0;
        Rect(0f, 0f, SettingDemo.StageW, SettingDemo.StageH, Back);
        Rect(0f, -0.35f, SettingDemo.StageW, 0.28f, Floor);
    }

    internal void End()
    {
        for (int i = _part; i < _shownParts; i++) _parts[i].r.enabled = false;
        for (int i = _text; i < _shownTexts; i++) _texts[i].t.enabled = false;
        _shownParts = _part;
        _shownTexts = _text;
    }

    internal void Put(Sprite s, float x, float y, float sx, float sy, Color c, float turn = 0f, bool flip = false, Material m = null)
    {
        if (!s) return;
        if (_part == _parts.Count)
        {
            var go = Widget.Node("P", _root, _layer);
            var made = go.AddComponent<SpriteRenderer>();
            made.sortingOrder = _order + _part;
            Plain ??= made.sharedMaterial;
            _parts.Add((made, go.transform));
        }
        var (r, t) = _parts[_part++];
        r.enabled = true;
        r.sprite = s;
        r.color = c;
        r.flipX = flip;
        r.sharedMaterial = m ? m : Plain;
        t.localPosition = new Vector3(x, y, -0.001f * _part);
        t.localScale = new Vector3(sx, sy, 1f);
        t.localRotation = Quaternion.Euler(0f, 0f, turn);
    }

    private static Material Plain;
    private static Sprite _ring;
    private static Sprite RingSprite => _ring ? _ring : _ring = GamePreview.BakeRing(128, 6f);

    internal void Rect(float x, float y, float w, float h, Color c, float turn = 0f)
    {
        var s = UiAssets.Blank;
        if (!s || w <= 0f || h <= 0f) return;
        var b = s.bounds.size;
        Put(s, x, y, w / b.x, h / b.y, c, turn);
    }

    internal void Disc(float x, float y, float r, Color c, float squash = 1f) => Put(UiAssets.Circle, x, y, r * 2f, r * 2f * squash, c);
    internal void Ring(float x, float y, float r, Color c, float squash = 1f) => Put(RingSprite, x, y, r * 2f, r * 2f * squash, c);

    internal void Bar(float x, float y, float w, float part, Color c)
    {
        part = Math.Clamp(part, 0f, 1f);
        Rect(x, y, w + 0.03f, 0.09f, Night);
        Rect(x - w * (1f - part) / 2f, y, w * part, 0.06f, c);
    }

    internal void Cross(float x, float y, float r)
    {
        Rect(x, y, r * 2.6f, r * 0.42f, Red, 45f);
        Rect(x, y, r * 2.6f, r * 0.42f, Red, -45f);
    }

    internal void Icon(Sprite s, float x, float y, float size, Color c)
    {
        if (!s) return;
        var b = s.bounds;
        float k = size / Math.Max(Math.Max(b.size.x, b.size.y), 0.0001f);
        Put(s, x - b.center.x * k, y - b.center.y * k, k, k, c);
    }

    internal void Crew(float x, float y, Color c, float h = 0.42f, bool left = false, float alpha = 1f, float turn = 0f, float squash = 1f)
    {
        var body = RoleHero.CrewBody();
        var paint = body ? Paint(c) : null;
        if (!paint)
        {
            var plain = CrewMeter.CrewSprite();
            float q = h / Math.Max(plain.bounds.size.y, 0.0001f);
            Put(plain, x, y, q, q * squash, new Color(c.r, c.g, c.b, alpha), turn, left);
            return;
        }
        var b = body.bounds;
        float k = h / Math.Max(b.size.y, 0.0001f);
        Put(body, x - b.center.x * (left ? -k : k), y - b.center.y * k * squash, k, k * squash, new Color(1f, 1f, 1f, alpha), turn, left, paint);
    }

    internal void Walk(float x, float y, Color c, float t, float h = 0.42f, bool left = false) =>
        Crew(x, y + MathF.Abs(MathF.Sin(t * 11f)) * 0.035f, c, h, left);

    internal void Dead(float x, float y, Color c, float h = 0.42f)
    {
        var s = Corpse();
        var paint = s ? Paint(c) : null;
        if (!paint) { Crew(x, y - h * 0.2f, c, h, false, 1f, 90f); return; }
        var b = s.bounds;
        float k = h * 0.8f / Math.Max(b.size.x, 0.0001f);
        Put(s, x - b.center.x * k, y - h * 0.28f - b.center.y * k, k, k, Color.white, 0f, false, paint);
    }

    internal void Text(string text, float x, float y, float size, Color c, float turn = 0f)
    {
        var proto = UiAssets.TextProto;
        if (!proto) return;
        if (_text == _texts.Count)
        {
            var made = UnityEngine.Object.Instantiate(proto, _root);
            made.name = "T";
            made.gameObject.layer = _layer;
            made.gameObject.SetActive(true);
            made.enableAutoSizing = false;
            made.enableWordWrapping = false;
            made.margin = Vector4.zero;
            made.fontStyle = FontStyles.Bold;
            made.alignment = TextAlignmentOptions.Center;
            var rt = made.rectTransform;
            rt.pivot = rt.anchorMin = rt.anchorMax = new Vector2(0.5f, 0.5f);
            rt.sizeDelta = new Vector2(2f, 0.6f);
            made.transform.localScale = Vector3.one;
            made.GetComponent<Renderer>().sortingOrder = _order + 180;
            _texts.Add((made, null));
        }
        var (t, was) = _texts[_text];
        t.enabled = true;
        if (was != text) { t.text = text; _texts[_text] = (t, text); }
        _text++;
        t.fontSize = size;
        t.color = c;
        t.transform.localPosition = new Vector3(x, y, -0.3f);
        t.transform.localRotation = Quaternion.Euler(0f, 0f, turn);
    }

    private static readonly Dictionary<int, Material> Paints = new();
    private static Sprite _corpse;

    private static Material Paint(Color c)
    {
        int key = (int)(c.r * 63f) << 12 | (int)(c.g * 63f) << 6 | (int)(c.b * 63f);
        if (Paints.TryGetValue(key, out var m) && m) return m;
        if (Paints.Count > 24) Release();
        return Paints[key] = RoleHero.NewPaint(c);
    }

    private static Sprite Corpse()
    {
        if (_corpse) return _corpse;
        var gm = GameManager.Instance;
        var all = gm ? gm.deadBodyPrefab : null;
        var body = all != null && all.Length > 0 ? all[0] : null;
        var rs = body ? body.bodyRenderers : null;
        return rs != null && rs.Length > 0 && rs[0] ? _corpse = rs[0].sprite : null;
    }

    internal static void Release()
    {
        foreach (var m in Paints.Values)
            if (m) UnityEngine.Object.Destroy(m);
        Paints.Clear();
    }

    internal static Sprite Hud(Func<HudManager, ActionButton> which)
    {
        var b = HudManager.InstanceExists ? which(HudManager.Instance) : null;
        return b && b.graphic ? b.graphic.sprite : null;
    }
}
