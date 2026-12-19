using System;
using UnityEngine;

namespace TownOfHostL.SettingsUI;

// チェックボックスの絵 (押せない・押す所は外に置く)。本編の「ゲーム設定」の ON/OFF の項目と同じ絵と比で、
// ON は青緑の印が入り、OFF は空の箱。当てている間は縁も青緑
internal sealed class CheckFace : Widget
{
    // 読むだけの時と、出ない役職の縁
    public static readonly Color DimFrame = new(0.5f, 0.52f, 0.56f, 1f);

    // 本編の箱の絵は、角を潰さずに描ける最小の大きさ (縁 45px × 2) で敷いて、全体を縮める
    private const float BoxArt = 0.9f;
    // 本編の箱と印の幅の比
    private const float MarkRatio = 0.74f;
    private static readonly Color Teal = new(0.17f, 0.91f, 0.78f, 1f);

    private readonly float _size;
    private Color _frame;
    private SpriteRenderer _box, _mark;
    private Vector3 _markScale;
    private float _shown;

    public bool On { get; private set; }

    public CheckFace(float size, bool on, Color? frame = null)
    {
        _size = size;
        On = on;
        _frame = frame ?? Color.white;
    }

    public override GameObject Build(Transform parent, BuildCtx ctx, float maxWidth, out Vector2 size)
    {
        size = new Vector2(_size, _size);
        var go = Node("CheckFace", parent, ctx.Layer);

        _box = Node(UiScreen.BackName, go.transform, ctx.Layer).AddComponent<SpriteRenderer>();
        var art = VanillaArt.Get(VanillaArt.CheckBox);
        _box.sprite = art ? art : MenuArt.Ring(0.1f, 0.08f);
        _box.drawMode = SpriteDrawMode.Sliced;
        _box.size = new Vector2(BoxArt, BoxArt);
        _box.transform.localScale = new Vector3(_size / BoxArt, _size / BoxArt, 1f);

        _mark = Node("Mark", go.transform, ctx.Layer).AddComponent<SpriteRenderer>();
        TownOfHostL.Platform.RendererCompat.SelfManaged(_mark);
        _mark.transform.localPosition = new Vector3(0f, 0f, -0.01f);
        var check = VanillaArt.Get(VanillaArt.CheckMark);
        // 本編の絵が無い時は、青緑の四角で塗る
        _mark.sprite = check ? check : MenuArt.Round(0.1f);
        _mark.color = check ? Color.white : Teal;
        var b = _mark.sprite.bounds.size;
        float k = _size * (check ? MarkRatio : 0.5f) / Math.Max(b.x, 0.01f);
        _markScale = new Vector3(k, k, 1f);

        Hover(false);
        Show(On ? 1f : 0f);
        return go;
    }

    // 入れる時は印が少し行き過ぎてから収まり、外す時は縮んで消える
    public void Set(bool on, bool animate, Color? frame = null)
    {
        bool turned = on != On;
        On = on;
        if (frame is Color f) _frame = f;
        if (!_box) return;
        if (!_over) _box.color = _frame;
        if (!turned) return;
        float from = _shown, to = on ? 1f : 0f;
        UiFx.Play(_mark, UiFx.ChannelScale, animate ? on ? 0.16f : 0.1f : 0f, p =>
            Show(from + (to - from) * UiFx.EaseOut(p) + (on ? 0.35f * p * (1f - p) : 0f)));
    }

    private void Show(float t)
    {
        _shown = t;
        if (!_mark) return;
        _mark.enabled = t > 0.01f;
        _mark.transform.localScale = new Vector3(_markScale.x * t, _markScale.y * t, 1f);
    }

    private bool _over;

    public void Hover(bool over)
    {
        _over = over;
        if (!_box) return;
        // 本編と同じく、当てている間は縁が青緑の絵に替える
        var box = VanillaArt.Get(VanillaArt.CheckBox);
        var lit = VanillaArt.Get(VanillaArt.CheckBoxOver);
        if (box && lit)
        {
            _box.sprite = over ? lit : box;
            _box.color = over ? Color.white : _frame;
        }
        else _box.color = over ? Teal : _frame;
    }
}

// 押せるチェックボックス。押せる所 (hit) は絵より広く取れる。絵は押せる所の中で Align に寄せる
internal sealed class CheckBox : Widget
{
    private readonly Vector2 _hit;
    private readonly float _size;
    private readonly Action _click;
    private readonly Align _faceAlign;

    public readonly CheckFace Face;

    public CheckBox(Vector2 hit, float size, bool on, Action click, Align faceAlign = Align.Center)
    {
        _hit = hit;
        _size = size;
        _click = click;
        _faceAlign = faceAlign;
        Face = new CheckFace(size, on);
    }

    public override GameObject Build(Transform parent, BuildCtx ctx, float maxWidth, out Vector2 size)
    {
        var go = new HitArea(_hit, _click) { OnHover = () => Face.Hover(true), OnUnhover = () => Face.Hover(false) }.Build(parent, ctx, maxWidth, out size);
        go.name = "CheckBox";
        float room = (_hit.x - _size) / 2f;
        Face.Build(go.transform, ctx, _size, out _).transform.localPosition =
            new Vector3(_faceAlign switch { Align.Start => -room, Align.End => room, _ => 0f }, 0f, -0.01f);
        return go;
    }
}
