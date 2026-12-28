// Based on https://github.com/haru03741-glitch/More-Roles-Plus src/UI/Widget.cs (GPL-3.0),
// which is based on https://github.com/Dolly1016/Nebula-Public NebulaPluginNova/Modules/MetaWidget/GUIWidget.cs (GPL-3.0)
using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using TownOfHostL.Modules;
using UnityEngine.Events;
using Object = UnityEngine.Object;

namespace TownOfHostL.SettingsUI;

internal enum Align { Start, Center, End }

internal sealed class BuildCtx
{
    public readonly List<int> Slots;
    public readonly List<UiScreen> Screens = new();
    public Collider2D ClickMask;
    public int Layer;

    public BuildCtx(List<int> slots, int layer)
    {
        Slots = slots;
        Layer = layer;
    }
}

internal abstract class Widget
{
    public Align Align = Align.Center;

    public abstract GameObject Build(Transform parent, BuildCtx ctx, float maxWidth, out Vector2 size);

    internal static GameObject Node(string name, Transform parent, int layer)
    {
        var go = new GameObject(name) { layer = layer };
        go.transform.SetParent(parent, false);
        return go;
    }
}

internal sealed class Spacer : Widget
{
    private readonly Vector2 _size;
    public Spacer(float w, float h) { _size = new Vector2(w, h); }

    public override GameObject Build(Transform parent, BuildCtx ctx, float maxWidth, out Vector2 size)
    {
        size = _size;
        return Node("Spacer", parent, ctx.Layer);
    }
}

internal sealed class Label : Widget
{
    public string Content;
    public float FontSize = 1.6f;
    public Color Color = Color.white;
    public bool Bold;
    public float Width;
    public TextAlignmentOptions TextAlign = TextAlignmentOptions.Left;
    public float MinFontSize;
    public bool NoWrap;
    public int MaxLines = 1;
    public Action<Label> OnDoubleClick;
    public float HitHeight;

    internal Collider2D ClickMask { get; private set; }
    private float _lastClick = -10f;
    private const float DoubleClickSeconds = 0.4f;

    public TextMeshPro Built { get; private set; }

    public static float Measure(string text, float fontSize, bool bold)
    {
        var t = UiAssets.TextProto;
        if (!t) return 0f;
        t.enableAutoSizing = false;
        t.margin = Vector4.zero;
        t.enableWordWrapping = false;
        t.fontSize = fontSize;
        t.fontStyle = bold ? FontStyles.Bold : FontStyles.Normal;
        t.richText = true;
        return t.GetPreferredValues(text ?? "").x;
    }

    public Label(string content, float fontSize = 1.6f)
    {
        Content = content;
        FontSize = fontSize;
    }

    public bool Plain;
    public bool Raw;

    private void Fit(TextMeshPro t, string text)
    {
        t.fontSize = FontSize;
        if (MinFontSize <= 0f || Width <= 0f) return;
        float one = t.GetPreferredValues(text).x;
        float room = MaxLines > 1 ? Width * MaxLines * 0.9f : Width;
        if (one > room) t.fontSize = Math.Max(MinFontSize, FontSize * room / one * 0.98f);
    }

    public void SetText(string text)
    {
        Content = text;
        if (!Built) return;
        Built.text = text ?? "";
        Fit(Built, text ?? "");
    }

    public override GameObject Build(Transform parent, BuildCtx ctx, float maxWidth, out Vector2 size)
    {
        var proto = UiAssets.TextProto;
        if (!proto) { size = Vector2.zero; return Node("Label", parent, ctx.Layer); }
        var t = Object.Instantiate(proto, parent);
        t.name = "Label";
        t.gameObject.layer = ctx.Layer;
        t.gameObject.SetActive(true);
        t.transform.localPosition = Vector3.zero;
        t.transform.localScale = Vector3.one;
        var rt = t.rectTransform;
        rt.pivot = new Vector2(0.5f, 0.5f);
        rt.anchorMin = rt.anchorMax = new Vector2(0.5f, 0.5f);
        t.enableAutoSizing = false;
        t.margin = Vector4.zero;
        if (Plain) t.fontSharedMaterial = UiAssets.PlainFont(t.fontSharedMaterial);
        t.fontSize = FontSize;
        t.fontStyle = Bold ? FontStyles.Bold : FontStyles.Normal;
        t.color = Raw || Plain ? Color : Looks.Ink(Color);
        t.alignment = TextAlign;
        t.enableWordWrapping = !NoWrap;
        t.richText = true;
        string text = Content ?? "";
        t.text = text;
        Fit(t, text);
        float w = Width > 0f ? Width : Math.Min(t.GetPreferredValues(text).x + 0.02f, maxWidth);
        float h = t.GetPreferredValues(text, w, 0f).y;
        rt.sizeDelta = new Vector2(w, h);
        size = new Vector2(w, h);
        Built = t;
        ClickMask = ctx.ClickMask;
        if (OnDoubleClick != null)
        {
            var col = t.gameObject.AddComponent<BoxCollider2D>();
            col.size = new Vector2(w, Math.Max(h, HitHeight));
            var pb = t.gameObject.AddComponent<PassiveButton>();
            pb.OnClick = new UnityEngine.UI.Button.ButtonClickedEvent();
            pb.OnMouseOver = new UnityEvent();
            pb.OnMouseOut = new UnityEvent();
            if (ctx.ClickMask) pb.ClickMask = ctx.ClickMask;
            var cb = OnDoubleClick;
            pb.OnClick.AddListener(UiActions.Take(() =>
            {
                float now = Time.realtimeSinceStartup;
                if (now - _lastClick <= DoubleClickSeconds) { _lastClick = -10f; cb(this); }
                else _lastClick = now;
            }, ctx.Slots));
        }
        return t.gameObject;
    }
}

internal sealed class Picture : Widget
{
    public Sprite Sprite;
    public Vector2 Size;
    public Color Color = Color.white;
    public bool Fit;
    public Material Material;
    public bool FlipX;

    public Picture(Sprite sprite, float w, float h)
    {
        Sprite = sprite;
        Size = new Vector2(w, h);
    }

    public override GameObject Build(Transform parent, BuildCtx ctx, float maxWidth, out Vector2 size)
    {
        var go = Node("Picture", parent, ctx.Layer);
        size = Size;
        if (!Sprite) return go;
        var sr = go.AddComponent<SpriteRenderer>();
        sr.sprite = Sprite;
        sr.color = Color;
        sr.flipX = FlipX;
        if (Material) sr.sharedMaterial = Material;
        var b = Sprite.bounds.size;
        if (b.x > 0f && b.y > 0f)
        {
            float sx = Size.x / b.x, sy = Size.y / b.y;
            if (Fit) sx = sy = Math.Min(sx, sy);
            go.transform.localScale = new Vector3(sx, sy, 1f);
        }
        return go;
    }
}

internal sealed class Stack : Widget
{
    public readonly List<Widget> Children = new();
    public bool Horizontal;
    public float Gap = 0.05f;
    public float Width;

    public Stack(bool horizontal, params Widget[] children)
    {
        Horizontal = horizontal;
        foreach (var c in children) if (c != null) Children.Add(c);
    }

    public Stack Add(Widget w)
    {
        if (w != null) Children.Add(w);
        return this;
    }

    public override GameObject Build(Transform parent, BuildCtx ctx, float maxWidth, out Vector2 size)
    {
        var go = Node(Horizontal ? "HStack" : "VStack", parent, ctx.Layer);
        var objs = new GameObject[Children.Count];
        var sizes = new Vector2[Children.Count];
        float inner = Width > 0f ? Width : maxWidth;
        float left = inner;
        for (int i = 0; i < Children.Count; i++)
        {
            objs[i] = Children[i].Build(go.transform, ctx, Horizontal ? Math.Max(left, 0f) : inner, out sizes[i]);
            if (Horizontal) left -= sizes[i].x + Gap;
        }

        float main = 0f, cross = 0f;
        for (int i = 0; i < sizes.Length; i++)
        {
            main += Horizontal ? sizes[i].x : sizes[i].y;
            cross = Math.Max(cross, Horizontal ? sizes[i].y : sizes[i].x);
        }
        if (sizes.Length > 1) main += Gap * (sizes.Length - 1);
        if (!Horizontal && Width > 0f) cross = Width;

        float cursor = -main / 2f;
        for (int i = 0; i < objs.Length; i++)
        {
            float len = Horizontal ? sizes[i].x : sizes[i].y;
            float c = cursor + len / 2f;
            float extent = Horizontal ? sizes[i].y : sizes[i].x;
            float off = Children[i].Align switch
            {
                Align.Start => -(cross - extent) / 2f,
                Align.End => (cross - extent) / 2f,
                _ => 0f,
            };
            objs[i].transform.localPosition = Horizontal ? new Vector3(c, -off, 0f) : new Vector3(off, -c, 0f);
            cursor += len + Gap;
        }
        size = Horizontal ? new Vector2(main, cross) : new Vector2(cross, main);
        return go;
    }
}

internal class Box : Widget
{
    public Widget Content;
    public Vector2 Padding = new(0.12f, 0.08f);
    public Vector2 MinSize;
    public Vector2 Size;
    public Color Color = Color.white;
    public Color? Fill;
    public bool Hollow;
    public bool Badge;
    public bool BadgeOn;
    public float? Radius;
    public bool Raw;
    public Sprite Skin;
    private GameObject _badge;

    public Box(Widget content) { Content = content; }

    private const float EdgeW = 0.026f, MaxRadius = 0.1f;
    private static readonly Color Ground = new(0.07f, 0.074f, 0.09f, 1f);

    protected SpriteRenderer Back;
    public SpriteRenderer BackRenderer => Back;
    public SpriteRenderer FillRenderer { get; private set; }

    public override GameObject Build(Transform parent, BuildCtx ctx, float maxWidth, out Vector2 size)
    {
        var go = Node(GetType().Name, parent, ctx.Layer);
        Vector2 inner = Vector2.zero;
        GameObject content = null;
        if (Content != null)
        {
            float w = (Size.x > 0f ? Size.x : maxWidth) - Padding.x * 2f;
            content = Content.Build(go.transform, ctx, Math.Max(w, 0f), out inner);
        }
        var s = new Vector2(
            Size.x > 0f ? Size.x : Math.Max(inner.x + Padding.x * 2f, MinSize.x),
            Size.y > 0f ? Size.y : Math.Max(inner.y + Padding.y * 2f, MinSize.y));
        if (content)
        {
            float x = Content.Align switch
            {
                Align.Start => -(s.x - inner.x) / 2f + Padding.x,
                Align.End => (s.x - inner.x) / 2f - Padding.x,
                _ => 0f,
            };
            content.transform.localPosition = new Vector3(x, 0f, -0.02f);
        }
        var bg = Node(UiScreen.BackName, go.transform, ctx.Layer);
        Back = bg.AddComponent<SpriteRenderer>();
        float radius = Radius ?? Math.Clamp(MathF.Round(Math.Min(s.x, s.y) * 0.28f, 2), 0.04f, MaxRadius);
        if (!Raw) radius = Math.Max(0.02f, Math.Min(radius * Looks.Round, Math.Min(s.x, s.y) / 2f));
        if (Skin)
        {
            Back.sprite = Skin;
            var b = Skin.bounds.size;
            float sx = s.x / Math.Max(b.x, 0.001f), sy = s.y / Math.Max(b.y, 0.001f);
            bg.transform.localScale = new Vector3(sx, sy, 1f);
            var mid = Skin.bounds.center;
            bg.transform.localPosition -= new Vector3(mid.x * sx, mid.y * sy, 0f);
        }
        else
        {
            Back.sprite = Hollow ? MenuArt.Ring(radius, EdgeW) : MenuArt.Round(radius);
            Back.drawMode = SpriteDrawMode.Sliced;
            Back.size = s;
        }
        Back.color = Raw || Skin ? Color : Looks.Line(Color);
        if (!Skin && (Fill ?? (Hollow ? null : Ground)) is Color fill)
        {
            var f = Node(UiScreen.FillName, bg.transform, ctx.Layer);
            f.transform.localPosition = new Vector3(0f, 0f, -0.01f);
            var fr = f.AddComponent<SpriteRenderer>();
            fr.sprite = MenuArt.Round(Math.Max(radius - EdgeW, 0.02f));
            fr.drawMode = SpriteDrawMode.Sliced;
            fr.size = new Vector2(Math.Max(s.x - EdgeW * 2f, 0.04f), Math.Max(s.y - EdgeW * 2f, 0.04f));
            fr.color = Raw ? fill : Looks.Fill(fill, this is Button { OnClick: not null });
            if (!Raw && this is Button { OnClick: not null } && Looks.ButtonImage is { } picture)
            {
                fr.sprite = picture;
                fr.color = Color.white;
            }
            FillRenderer = fr;
        }
        if (Badge)
        {
            _badge = ChangeDot.Make(go.transform, new Vector3(s.x / 2f - 0.08f, s.y / 2f - 0.08f, -0.03f), ctx.Layer).gameObject;
            _badge.SetActive(BadgeOn);
        }
        size = s;
        OnBuilt(go, ctx, s);
        return go;
    }

    public void SetBadge(bool on)
    {
        if (on == BadgeOn) return;
        BadgeOn = on;
        if (_badge) _badge.SetActive(on);
    }

    protected virtual void OnBuilt(GameObject go, BuildCtx ctx, Vector2 size) { }
}

internal sealed class Plate : Widget
{
    public Widget Content;
    public float Width;
    public Vector2 Padding = new(0.08f, 0.03f);
    public float Radius = 0.08f;
    public Color Color = new(0.118f, 0.125f, 0.145f, 1f);

    public Plate(Widget content) { Content = content; }

    public SpriteRenderer BuiltBack { get; private set; }

    public override GameObject Build(Transform parent, BuildCtx ctx, float maxWidth, out Vector2 size)
    {
        var go = Node("Plate", parent, ctx.Layer);
        float w = (Width > 0f ? Width : maxWidth) - Padding.x * 2f;
        var content = Content.Build(go.transform, ctx, Math.Max(w, 0f), out var inner);
        var s = new Vector2(Width > 0f ? Width : inner.x + Padding.x * 2f, Math.Max(inner.y + Padding.y * 2f, Radius * 2f));
        float x = Content.Align switch
        {
            Align.Start => -(s.x - inner.x) / 2f + Padding.x,
            Align.End => (s.x - inner.x) / 2f - Padding.x,
            _ => 0f,
        };
        content.transform.localPosition = new Vector3(x, 0f, -0.02f);
        var bg = Node(UiScreen.BackName, go.transform, ctx.Layer).AddComponent<SpriteRenderer>();
        bg.sprite = MenuArt.Round(Radius);
        bg.drawMode = SpriteDrawMode.Sliced;
        bg.size = s;
        bg.color = Looks.Fill(Color);
        BuiltBack = bg;
        size = s;
        return go;
    }
}

internal class Button : Box
{
    public static readonly Color HoverColor = new(0.2f, 1f, 0.2f, 1f);

    public Action OnClick;
    public Action OnHover;
    public Action OnUnhover;
    public Color? Hover;

    public float Repeat;

    public Button(Widget content, Action onClick) : base(content) { OnClick = onClick; }

    public Button(string text, Action onClick, float fontSize = 1.6f) : base(new Label(text, fontSize) { TextAlign = TextAlignmentOptions.Center })
    {
        OnClick = onClick;
    }

    protected override void OnBuilt(GameObject go, BuildCtx ctx, Vector2 size)
    {
        var col = go.AddComponent<BoxCollider2D>();
        col.size = size;
        var pb = go.AddComponent<PassiveButton>();
        pb.OnClick = new UnityEngine.UI.Button.ButtonClickedEvent();
        pb.OnMouseOver = new UnityEvent();
        pb.OnMouseOut = new UnityEvent();
        if (ctx.ClickMask) pb.ClickMask = ctx.ClickMask;
        if (Repeat > 0f)
        {
            pb.OnRepeat = true;
            pb.RepeatDuration = Repeat;
        }
        var hover = OnHover;
        var unhover = OnUnhover;
        if (OnClick != null)
        {
            var act = OnClick;
            pb.OnClick.AddListener(UiActions.Take(Repeat > 0f ? () => { if (HoldPress.Take()) act(); } : act, ctx.Slots));
            pb.ClickSound = UiAssets.ClickSound;
        }
        bool sound = OnClick != null;
        pb.OnMouseOver.AddListener(UiActions.Take(() =>
        {
            if (sound) PlayHover();
            _over = true;
            if (Back) Back.color = Hover ?? HoverColor;
            hover?.Invoke();
        }, ctx.Slots));
        pb.OnMouseOut.AddListener(UiActions.Take(() =>
        {
            _over = false;
            if (Back) Back.color = Raw || Skin ? Color : Looks.Line(Color);
            unhover?.Invoke();
        }, ctx.Slots));
    }

    private bool _over;

    internal static void PlayHover()
    {
        var clip = UiAssets.HoverSound;
        var sm = SoundManager.Instance;
        if (clip && sm) sm.PlaySound(clip, false, 0.8f, null);
    }

    public void SetColor(Color c)
    {
        Color = c;
        if (Back && !_over) Back.color = Raw || Skin ? c : Looks.Line(c);
    }
}

internal sealed class Slider : Widget
{
    public float Width, Value;
    public Color Color = Color.white;
    public Func<float, float> OnChange;

    private const float TrackH = 0.065f, Knob = 0.23f, HitH = 0.32f;
    private static readonly Color TrackBase = new(0.2f, 0.22f, 0.3f, 1f), Shadow = new(0f, 0f, 0f, 0.45f);

    private SlideBar _bar;
    private SpriteRenderer _fill;

    private Color TrackColor => Color.Lerp(TrackBase, Color, 0.22f);
    private float _shown = -1f;

    private float Span => Math.Max(Width - Knob, 0.01f);

    public Slider(float width, float value, Func<float, float> onChange)
    {
        Width = width;
        Value = value;
        OnChange = onChange;
    }

    public override GameObject Build(Transform parent, BuildCtx ctx, float maxWidth, out Vector2 size)
    {
        var go = Node("Slider", parent, ctx.Layer);
        size = new Vector2(Width, HitH);
        var circle = UiAssets.Circle;
        var round = MenuArt.Round(TrackH / 2f);
        var track = Node(UiScreen.BackName, go.transform, ctx.Layer).AddComponent<SpriteRenderer>();
        track.sprite = round;
        track.drawMode = SpriteDrawMode.Sliced;
        track.size = new Vector2(Span + TrackH, TrackH);
        track.color = TrackColor;
        _fill = Node(UiScreen.FillName, go.transform, ctx.Layer).AddComponent<SpriteRenderer>();
        _fill.sprite = round;
        _fill.drawMode = SpriteDrawMode.Sliced;
        _fill.color = Color;
        var dot = Disc(go.transform, "Knob", circle, Knob, Color.clear, ctx.Layer);
        var shadow = Disc(dot.transform, "Shadow", circle, 1.06f, Shadow, ctx.Layer);
        shadow.transform.localPosition = new Vector3(0f, -0.07f, -0.005f);
        Disc(dot.transform, "Face", circle, 1f, Color.white, ctx.Layer);
        var col = go.AddComponent<BoxCollider2D>();
        col.size = size;

        go.SetActive(false);
        _bar = go.AddComponent<SlideBar>();
        _bar.Bar = track;
        _bar.Dot = dot;
        _bar.Range = new FloatRange(-Span / 2f, Span / 2f);
        _bar.Vertical = false;
        _bar.sliderSegmentIncrement = 0.1f;
        _bar.OnMouseOver = new UnityEvent();
        _bar.OnMouseOut = new UnityEvent();
        _bar.OnValueChange = new UnityEvent();
        if (ctx.ClickMask) _bar.ClickMask = ctx.ClickMask;
        var bar = _bar;
        _bar.OnValueChange.AddListener(UiActions.Take(() =>
        {
            float v = bar.Value;
            if (OnChange != null) v = OnChange(v);
            Show(v);
        }, ctx.Slots));
        go.SetActive(true);
        track.color = TrackColor;
        dot.color = Color.clear;
        Show(Value);
        return go;
    }

    public void Show(float v)
    {
        v = Math.Clamp(v, 0f, 1f);
        Value = v;
        if (!_bar) return;
        var d = _bar.Dot.transform;
        d.localPosition = new Vector3(-Span / 2f + Span * v, 0f, d.localPosition.z);
        _bar.Value = v;
        if (v == _shown) return;
        _shown = v;
        float w = Span * v + TrackH;
        _fill.size = new Vector2(w, TrackH);
        _fill.transform.localPosition = new Vector3(-Span / 2f - TrackH / 2f + w / 2f, 0f, 0f);
    }

    internal static SpriteRenderer Disc(Transform parent, string name, Sprite circle, float d, Color c, int layer)
    {
        var sr = Node(name, parent, layer).AddComponent<SpriteRenderer>();
        sr.sprite = circle;
        sr.color = c;
        sr.transform.localScale = new Vector3(d, d, 1f);
        sr.transform.localPosition = new Vector3(0f, 0f, -0.01f);
        return sr;
    }
}

internal sealed class Layers : Widget
{
    public Vector2 Size;
    private readonly List<(Widget w, float x, float y, bool right, bool bottom)> _items = new();

    public Layers(float w, float h) { Size = new Vector2(w, h); }

    public Layers Add(Widget w, float x, float y, bool right = false, bool bottom = false)
    {
        if (w != null) _items.Add((w, x, y, right, bottom));
        return this;
    }

    internal const string NodeName = "Layers";
    internal const int OrderStep = 20;

    public override GameObject Build(Transform parent, BuildCtx ctx, float maxWidth, out Vector2 size)
    {
        var go = Node(NodeName, parent, ctx.Layer);
        foreach (var (w, x, y, right, bottom) in _items)
        {
            var c = w.Build(go.transform, ctx, Size.x, out var s);
            float cx = right ? Size.x / 2f - x - s.x / 2f : -Size.x / 2f + x + s.x / 2f;
            float cy = bottom ? -Size.y / 2f + y + s.y / 2f : Size.y / 2f - y - s.y / 2f;
            c.transform.localPosition = new Vector3(cx, cy, 0f);
        }
        size = Size;
        return go;
    }
}

internal sealed class Holder : Widget
{
    public Vector2 Size;
    public Widget Initial;
    public UiScreen Screen { get; private set; }

    public Holder(Vector2 size, Widget initial = null)
    {
        Size = size;
        Initial = initial;
    }

    public override GameObject Build(Transform parent, BuildCtx ctx, float maxWidth, out Vector2 size)
    {
        var go = Node("Holder", parent, ctx.Layer);
        var inner = Node("Inner", go.transform, ctx.Layer);
        inner.transform.localPosition = new Vector3(-Size.x / 2f, Size.y / 2f, -0.01f);
        Screen = new UiScreen(inner.transform) { Anchor = Align.Start, MaxWidth = Size.x, ClickMask = ctx.ClickMask, BaseOrder = 20 };
        ctx.Screens.Add(Screen);
        if (Initial != null) Screen.Set(Initial);
        size = Size;
        return go;
    }
}

internal sealed class UiScreen
{
    public readonly Transform Root;
    private readonly List<int> _slots = new();
    public Collider2D ClickMask;
    public Vector2 LastSize { get; private set; }

    public Align Anchor = Align.Center;
    public float MaxWidth = 10f;

    public UiScreen(Transform root) { Root = root; }

    public bool Alive => Root;

    public static int Version;

    public GameObject Set(Widget w)
    {
        Clear();
        Version++;
        if (!Root || w == null) return null;
        var ctx = new BuildCtx(_slots, Root.gameObject.layer) { ClickMask = ClickMask };
        var go = w.Build(Root, ctx, MaxWidth, out var size);
        _inner.AddRange(ctx.Screens);
        LastSize = size;
        go.transform.localPosition = Anchor == Align.Start ? new Vector3(size.x / 2f, -size.y / 2f, 0f) : Vector3.zero;
        Order(go.transform, BaseOrder);
        if (ClickMask) ScrollView.Masked(go.transform);
        return go;
    }

    public GameObject Append(Widget w, Transform parent, int order, out Vector2 size)
    {
        size = Vector2.zero;
        if (!Root || w == null || !parent) return null;
        Version++;
        var ctx = new BuildCtx(_slots, Root.gameObject.layer) { ClickMask = ClickMask };
        var go = w.Build(parent, ctx, MaxWidth, out size);
        _inner.AddRange(ctx.Screens);
        Order(go.transform, order);
        if (ClickMask) ScrollView.Masked(go.transform);
        return go;
    }

    internal const string BackName = "Back", FillName = "Fill", BadgeName = "Badge", FrontName = "Front";

    public int BaseOrder;

    internal static void Order(Transform t, int order)
    {
        var r = t.GetComponent<Renderer>();
        if (r) r.sortingOrder = order;
        for (int i = 0; i < t.childCount; i++)
        {
            var c = t.GetChild(i);
            if (c.GetComponent<UnityEngine.Rendering.SortingGroup>()) continue;
            if (t.name == Layers.NodeName) { Order(c, order + 2 + i * Layers.OrderStep); continue; }
            Order(c, c.name == BackName ? order : c.name == FillName ? order + 1 : c.name == BadgeName ? order + 40 : c.name == FrontName ? order + 80 : order + 2);
        }
    }

    private readonly List<UiScreen> _inner = new();

    public void Clear()
    {
        foreach (var c in _inner) c.Clear();
        _inner.Clear();
        UiActions.Release(_slots);
        Tooltip.HideUnder(Root);
        if (!Root) return;
        if (PassiveButtonManager.InstanceExists)
        {
            var pm = PassiveButtonManager.Instance;
            var over = pm.currentOver;
            if (over && over.transform.IsChildOf(Root)) pm.currentOver = null;
        }
        for (int i = Root.childCount - 1; i >= 0; i--)
        {
            var c = Root.GetChild(i).gameObject;
            c.transform.SetParent(null, false);
            Object.Destroy(c);
        }
    }
}
