// Based on https://github.com/haru03741-glitch/More-Roles-Plus src/UI/ScrollView.cs (GPL-3.0),
// which is based on https://github.com/Dolly1016/Nebula-Public NebulaPluginNova/Modules/MetaWidget/GUIScrollView.cs (GPL-3.0)
using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.Rendering;

namespace TownOfHostL.SettingsUI;

internal sealed class ScrollView : Widget
{
    public Vector2 Size;
    public Widget Content;
    public string Tag;
    public Action<ScrollView> OnBuiltView;

    private static readonly Dictionary<string, float> Positions = new();
    private const float WheelSpeed = 0.3f;

    private bool _filled;
    private float _keep;
    private float MaxY(float h) => Math.Max(Math.Max(0f, h - Size.y), _keep < h ? _keep : 0f);
    private Transform _view;
    private Renderer[] _renderers;
    private int _seenVersion = -1;
    private float _lastY = float.NaN;
    private float _nextFull;
    private static readonly List<ScrollView> Live = new();

    private const int SplitAbove = 600;
    private const int CellMax = 300;
    private Transform _content;
    private readonly List<Transform> _cells = new();
    private readonly List<Vector2> _cellSpans = new();

    public UiScreen Inner { get; private set; }
    public Scroller Scroller { get; private set; }

    public ScrollView(Vector2 size, Widget content)
    {
        Size = size;
        Content = content;
    }

    public float BarW = 0.08f;
    public Color BarColor = new(0.62f, 0.68f, 0.78f, 1f);
    public bool Rail;
    private const float BarGap = 0.06f;

    public override GameObject Build(Transform parent, BuildCtx ctx, float maxWidth, out Vector2 size)
    {
        if (Tag != null)
            foreach (var old in Live)
                if (old != this && old.Tag == Tag && old._filled && old.Scroller) { old.Remember(); _keep = RememberedY(Tag); }
        var view = Node("ScrollView", parent, ctx.Layer);
        _view = view.transform;
        _renderers = null;
        _seenVersion = -1;
        _lastY = float.NaN;
        if (!Live.Contains(this)) Live.Add(this);
        view.AddComponent<SortingGroup>();
        float innerW = Size.x - BarW - BarGap;

        var maskGo = Node("Mask", view.transform, ctx.Layer);
        maskGo.transform.localPosition = new Vector3(-(BarW + BarGap) / 2f, 0f, 0f);
        var mask = maskGo.AddComponent<SpriteMask>();
        mask.sprite = UiAssets.Blank;
        mask.sortingOrder = 0;
        var mb = mask.sprite ? mask.sprite.bounds.size : Vector3.one;
        maskGo.transform.localScale = new Vector3(innerW / Math.Max(mb.x, 0.0001f), Size.y / Math.Max(mb.y, 0.0001f), 1f);

        var scrollGo = Node("Scroller", view.transform, ctx.Layer);
        scrollGo.transform.localPosition = new Vector3(0f, 0f, 0.05f);
        var hit = scrollGo.AddComponent<BoxCollider2D>();
        hit.size = Size;

        var innerGo = Node("Inner", view.transform, ctx.Layer);
        innerGo.transform.localPosition = new Vector3(-(BarW + BarGap) / 2f, 0f, -0.05f);

        var track = Node("Track", view.transform, ctx.Layer);
        track.transform.localPosition = new Vector3(Size.x / 2f - BarW / 2f, 0f, -0.02f);
        var trackSr = track.AddComponent<SpriteRenderer>();
        trackSr.sprite = UiAssets.Blank;
        trackSr.color = new Color(1f, 1f, 1f, Rail ? 0.6f : 0.07f);
        trackSr.sortingOrder = 1;
        track.transform.localScale = new Vector3((Rail ? 0.018f : BarW) / Math.Max(mb.x, 0.0001f), Size.y / Math.Max(mb.y, 0.0001f), 1f);

        var bar = Node("Bar", view.transform, ctx.Layer);
        bar.transform.localPosition = new Vector3(Size.x / 2f - BarW / 2f, 0f, -0.04f);
        var barSr = bar.AddComponent<SpriteRenderer>();
        barSr.sprite = MenuArt.Round(Rail ? 0.02f : BarW / 2f);
        barSr.drawMode = SpriteDrawMode.Sliced;
        float barH = Rail ? 0.48f : Math.Max(Size.y * 0.25f, 0.3f);
        barSr.size = new Vector2(BarW, barH);
        barSr.color = BarColor;
        barSr.sortingOrder = 2;
        bar.AddComponent<BoxCollider2D>().size = new Vector2(BarW * 2f, barH);
        var sb = bar.AddComponent<Scrollbar>();
        sb.OnMouseOver = new UnityEngine.Events.UnityEvent();
        sb.OnMouseOut = new UnityEngine.Events.UnityEvent();
        sb.graphic = barSr;
        sb.trackGraphic = trackSr;

        var scroller = scrollGo.AddComponent<Scroller>();
        scroller.OnMouseOver = new UnityEngine.Events.UnityEvent();
        scroller.OnMouseOut = new UnityEngine.Events.UnityEvent();
        scroller.Inner = innerGo.transform;
        scroller.allowX = false;
        scroller.allowY = true;
        scroller.active = true;
        scroller.MouseMustBeOverToScroll = true;
        scroller.ClickMask = hit;
        scroller.ScrollWheelSpeed = WheelSpeed;
        scroller.ScrollbarY = sb;
        scroller.ScrollbarYBounds = new FloatRange(-Size.y / 2f + barH / 2f, Size.y / 2f - barH / 2f);
        sb.parent = scroller;
        Scroller = scroller;

        Inner = new UiScreen(innerGo.transform) { ClickMask = hit, Anchor = Align.Center, MaxWidth = innerW, BaseOrder = 10 };
        ctx.Screens.Add(Inner);
        SetContent(Content);
        size = Size;
        OnBuiltView?.Invoke(this);
        return view;
    }

    public void SetContent(Widget content)
    {
        if (Inner == null || !Inner.Alive) return;
        if (_filled) { Remember(); _keep = RememberedY(Tag); }
        _filled = true;
        _bottom = float.NaN;
        Content = content;
        var go = Inner.Set(content);
        float h = _height = Inner.LastSize.y;
        if (go)
        {
            go.transform.localPosition = new Vector3(0f, Size.y / 2f - h / 2f, 0f);
            Masked(go.transform);
        }
        BuildCells(go ? go.transform : null);
        var s = Scroller;
        if (!s) { ApplyCells(); return; }
        s.SetBounds(new FloatRange(0f, MaxY(h)), null);
        float y = Tag != null && Positions.TryGetValue(Tag, out var p) ? p : 0f;
        var ip = s.Inner.localPosition;
        s.Inner.localPosition = new Vector3(ip.x, Math.Clamp(y, 0f, MaxY(h)), ip.z);
        s.UpdateScrollBars();
        if (s.ScrollbarY) s.ScrollbarY.gameObject.SetActive(h > Size.y);
        ApplyCells();
    }

    public static float RememberedY(string tag) => tag != null && Positions.TryGetValue(tag, out var p) ? p : 0f;

    private float _bottom = float.NaN;
    private float _height;

    // 今見えている所より下に、もう作ってある中身の高さ
    public float Below => Scroller ? _height - Size.y - Scroller.Inner.localPosition.y : 0f;

    public void Append(Widget w, float gap)
    {
        if (Inner == null || !Inner.Alive || !_content || w == null) return;
        if (float.IsNaN(_bottom)) _bottom = -Inner.LastSize.y / 2f;
        var go = Inner.Append(w, _content, Inner.BaseOrder + 2, out var size);
        if (!go) return;
        float center = _bottom - gap - size.y / 2f;
        go.transform.localPosition = new Vector3(0f, center, 0f);
        _bottom = center - size.y / 2f;
        float h = _height = Inner.LastSize.y / 2f - _bottom;
        if (_cells.Count > 0) Collect(_content, go.transform);
        else BuildCells(_content);
        var s = Scroller;
        if (!s) { ApplyCells(); return; }
        s.SetBounds(new FloatRange(0f, MaxY(h)), null);
        s.UpdateScrollBars();
        if (s.ScrollbarY) s.ScrollbarY.gameObject.SetActive(h > Size.y);
        ApplyCells();
    }

    private void BuildCells(Transform root)
    {
        _cells.Clear();
        _cellSpans.Clear();
        _content = root;
        if (!root || root.GetComponentsInChildren<Renderer>(true).Length <= SplitAbove) return;
        for (int i = 0; i < root.childCount; i++) Collect(root, root.GetChild(i));
    }

    private void Collect(Transform root, Transform t)
    {
        var rs = t.GetComponentsInChildren<Renderer>(true);
        if (rs.Length == 0) return;
        if (rs.Length > CellMax && t.childCount > 0)
        {
            for (int i = 0; i < t.childCount; i++) Collect(root, t.GetChild(i));
            return;
        }
        float lo = float.MaxValue, hi = float.MinValue;
        foreach (var r in rs)
        {
            var b = r.bounds;
            float min, max;
            if (b.size.sqrMagnitude > 0f) { min = b.min.y; max = b.max.y; }
            else min = max = r.transform.position.y;
            lo = Math.Min(lo, min);
            hi = Math.Max(hi, max);
        }
        var p = t.position;
        _cells.Add(t);
        _cellSpans.Add(new Vector2(root.InverseTransformPoint(new Vector3(p.x, lo, p.z)).y, root.InverseTransformPoint(new Vector3(p.x, hi, p.z)).y));
    }

    private void ApplyCells()
    {
        if (_cells.Count == 0 || !_content || !Scroller) return;
        float offset = Scroller.Inner.localPosition.y + _content.localPosition.y;
        float half = Size.y / 2f * 3f;
        float top = half - offset, bottom = -half - offset;
        for (int i = 0; i < _cells.Count; i++)
        {
            var t = _cells[i];
            if (!t) continue;
            var span = _cellSpans[i];
            bool on = span.x <= top && span.y >= bottom;
            if (t.gameObject.activeSelf != on) t.gameObject.SetActive(on);
        }
    }

    public static void TickAll()
    {
        for (int i = Live.Count - 1; i >= 0; i--)
        {
            var v = Live[i];
            if (!v._view) { Live.RemoveAt(i); continue; }
            if (!v._view.gameObject.activeInHierarchy) continue;
            try { v.Cull(); }
            catch (Exception e) { Logger.Exception(e, nameof(ScrollView)); Live.RemoveAt(i); }
        }
    }

    private void Cull()
    {
        var s = Scroller;
        if (!s || Inner == null || !Inner.Alive) return;
        StopCreep(s);
        float now = Time.unscaledTime;
        bool rebuilt = UiScreen.Version != _seenVersion || _renderers == null;
        float y = s.Inner.localPosition.y;
        if (!rebuilt && y == _lastY && now < _nextFull) return;
        if (rebuilt)
        {
            _renderers = Inner.Root.GetComponentsInChildren<Renderer>(true);
            _seenVersion = UiScreen.Version;
            Platform.RendererCompat.Prune();
            Platform.RendererCompat.KeepTexts(Inner.Root);
        }
        _lastY = y;
        _nextFull = now + 0.25f;
        ApplyCells();
        var c = _view.position;
        float half = Size.y / 2f * _view.lossyScale.y;
        float top = c.y + half, bottom = c.y - half;
        foreach (var r in _renderers)
        {
            if (!r) continue;
            bool hide = false;
            if (r.gameObject.activeInHierarchy)
            {
                var b = r.bounds;
                hide = b.min.y > top || b.max.y < bottom;
            }
            Platform.RendererCompat.SetHidden(r, hide);
        }
    }

    private static void StopCreep(Scroller s)
    {
        if (s.active) return;
        float left = s.velocity.sqrMagnitude, step = 10f * Time.deltaTime;
        if (left > 0f && left <= step * step) s.velocity = Vector2.zero;
    }

    public void ScrollTo(float y)
    {
        var s = Scroller;
        if (!s) return;
        var b = s.ContentYBounds;
        var p = s.Inner.localPosition;
        s.Inner.localPosition = new Vector3(p.x, Math.Clamp(y, b.min, b.max), p.z);
        s.UpdateScrollBars();
        ApplyCells();
    }

    public void Remember()
    {
        if (Tag != null && Scroller) Positions[Tag] = Scroller.Inner.localPosition.y;
    }

    internal static void Masked(Transform root)
    {
        foreach (var sr in root.GetComponentsInChildren<SpriteRenderer>(true))
            sr.maskInteraction = SpriteMaskInteraction.VisibleInsideMask;
        foreach (var t in root.GetComponentsInChildren<TextMeshPro>(true))
            t.fontSharedMaterial = UiAssets.MaskedFont(t.fontSharedMaterial);
    }
}
