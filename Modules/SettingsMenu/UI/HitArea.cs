using System;
using UnityEngine;
using UnityEngine.Events;

namespace TownOfHostL.SettingsUI;

// 見えない押せる所。1 枚のカードの中を、重ならない 2 つの押せる所に分ける時に使う (絵は呼ぶ側が置く)
internal sealed class HitArea : Widget
{
    public Vector2 Size;
    public Action OnClick, OnHover, OnUnhover;

    public HitArea(Vector2 size, Action onClick) { Size = size; OnClick = onClick; }

    public override GameObject Build(Transform parent, BuildCtx ctx, float maxWidth, out Vector2 size)
    {
        size = Size;
        var go = Node("Hit", parent, ctx.Layer);
        go.AddComponent<BoxCollider2D>().size = Size;
        var pb = go.AddComponent<PassiveButton>();
        pb.OnClick = new UnityEngine.UI.Button.ButtonClickedEvent();
        pb.OnMouseOver = new UnityEvent();
        pb.OnMouseOut = new UnityEvent();
        if (ctx.ClickMask) pb.ClickMask = ctx.ClickMask;
        if (OnClick != null)
        {
            pb.OnClick.AddListener(UiActions.Take(OnClick, ctx.Slots));
            pb.ClickSound = UiAssets.ClickSound;
        }
        pb.OnMouseOver.AddListener(UiActions.Take(() => { Button.PlayHover(); OnHover?.Invoke(); }, ctx.Slots));
        pb.OnMouseOut.AddListener(UiActions.Take(() => OnUnhover?.Invoke(), ctx.Slots));
        return go;
    }
}

// ON/OFF の小さな目印 (押せない絵だけ。押す所は外に置く)。ON はつまみが右・地が色付き
internal sealed class MiniSwitch : Widget
{
    private readonly float _w, _h;
    private bool _on;
    private Color _color;
    private SpriteRenderer _back, _knob;
    private float _shown;

    public MiniSwitch(float width, bool on, Color color)
    {
        _w = width;
        _h = width * 0.54f;
        _on = on;
        _color = color;
    }

    public override GameObject Build(Transform parent, BuildCtx ctx, float maxWidth, out Vector2 size)
    {
        size = new Vector2(_w, _h);
        var go = Node("MiniSwitch", parent, ctx.Layer);
        _back = Node(UiScreen.BackName, go.transform, ctx.Layer).AddComponent<SpriteRenderer>();
        _back.sprite = MenuArt.Round(_h / 2f);
        _back.drawMode = SpriteDrawMode.Sliced;
        _back.size = size;
        _knob = Slider.Disc(go.transform, "Knob", UiAssets.Circle, _h * 0.74f, Color.white, ctx.Layer);
        Show(_on ? 1f : 0f);
        return go;
    }

    public void Set(bool on, Color color, bool animate)
    {
        _color = color;
        bool turned = on != _on;
        _on = on;
        if (!_back) return;
        float from = _shown, to = on ? 1f : 0f;
        if (!animate || !turned) { Show(to); return; }
        UiFx.Play(_back, UiFx.ChannelBar, 0.14f, p => Show(from + (to - from) * UiFx.EaseOut(p)));
    }

    private void Show(float t)
    {
        _shown = t;
        if (!_back) return;
        _back.color = Color.Lerp(new Color(0.23f, 0.24f, 0.28f, 1f), Color.Lerp(_color, Color.black, 0.15f), t);
        _knob.color = Color.Lerp(new Color(0.55f, 0.57f, 0.62f, 1f), Color.white, t);
        float x = _w / 2f - _h / 2f;
        _knob.transform.localPosition = new Vector3(-x + 2f * x * t, 0f, -0.01f);
    }
}

// 絵か字だけの小さな札。細い縁なので、小さくても絵が潰れない。当てると縁が緑・選ぶと地が色付き
internal sealed class IconChip : Widget
{
    private readonly Vector2 _size;
    private readonly Widget _face;
    private readonly bool _on;
    private readonly Color _accent;
    private readonly Action _click;
    public string Tip;   // 当てた時に出す説明

    public IconChip(Vector2 size, Widget face, bool on, Color accent, Action click)
    {
        _size = size;
        _face = face;
        _on = on;
        _accent = accent;
        _click = click;
    }

    public override GameObject Build(Transform parent, BuildCtx ctx, float maxWidth, out Vector2 size)
    {
        size = _size;
        var go = Node("IconChip", parent, ctx.Layer);
        var edge = Node(UiScreen.BackName, go.transform, ctx.Layer).AddComponent<SpriteRenderer>();
        edge.sprite = MenuArt.Round(0.07f);
        edge.drawMode = SpriteDrawMode.Sliced;
        edge.size = _size;
        var line = _on ? _accent : new Color(0.17f, 0.18f, 0.215f, 1f);
        edge.color = line;
        var fill = Node(UiScreen.FillName, edge.transform, ctx.Layer).AddComponent<SpriteRenderer>();
        fill.sprite = MenuArt.Round(0.055f);
        fill.drawMode = SpriteDrawMode.Sliced;
        fill.size = new Vector2(_size.x - 0.035f, _size.y - 0.035f);
        fill.color = _on ? Color.Lerp(Color.black, _accent, 0.45f) : new Color(0.1f, 0.105f, 0.13f, 1f);
        Transform face = null;
        if (_face != null)
        {
            face = _face.Build(go.transform, ctx, _size.x, out _).transform;
            face.localPosition = new Vector3(0f, 0f, -0.02f);
        }
        var hit = new HitArea(_size, _click)
        {
            OnHover = () =>
            {
                if (edge) edge.color = Button.HoverColor;
                if (Tip != null && edge) Tooltip.Show(edge.transform, Tip);
            },
            OnUnhover = () =>
            {
                if (edge) edge.color = line;
                Tooltip.Hide();
            },
        };
        hit.Build(go.transform, ctx, _size.x, out _).transform.localPosition = new Vector3(0f, 0f, -0.04f);
        return go;
    }
}
