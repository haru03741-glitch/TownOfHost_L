// Based on https://github.com/haru03741-glitch/More-Roles-Plus src/Options/RoleBrowser.cs (GPL-3.0),
// which is based on https://github.com/Dolly1016/Nebula-Public NebulaPluginNova/Configuration/NebulaSettingMenu.cs (GPL-3.0)
using System;
using TMPro;
using TownOfHostL.Roles.Core;
using UnityEngine;

namespace TownOfHostL.SettingsUI;

// 役職の一覧のカード 1 枚。左の帯 = 役職の絵と出す/止めるのチェックボックス (押すと切り替わる)・
// 右 = 名前・何をする役職か・出る役職は人数の人形と出現率の棒 (押すと右の欄で細かく変える)。
// 簡易表示では左の帯と名前だけ。値が変わった時は作り直さず、変わった所だけを書き換える。
internal sealed class RoleCard : Widget
{
    public const float FullH = 0.8f, CompactH = 0.38f;
    private const float StripW = 0.46f, CompactStripW = 0.4f, Pad = 0.07f, CheckSize = 0.24f, LowerH = 0.46f, DescFont = 1.1f;

    private static readonly Color Gray = new(0.4f, 0.41f, 0.45f, 1f);
    private static readonly Color DescColor = new(0.74f, 0.77f, 0.83f, 1f);

    public readonly RoleEntry Entry;
    private readonly float _w;
    private readonly bool _compact, _bigFigures;
    private readonly string _icon;

    public Action OnOpen, OnToggle, OnHover, OnUnhover;
    public Func<bool> Selected;

    private GameObject _root;
    private SpriteRenderer _edge, _fill, _iconR, _badge;
    private CheckFace _check;
    private Label _name, _value;
    private Holder _lower;
    private CrewMeter _meter;
    private bool _on, _over;
    private int _lowerKey = int.MinValue;

    public bool Alive => _root;
    public float Height => _compact ? CompactH : FullH;

    public RoleCard(RoleEntry e, float width, bool compact, bool bigFigures)
    {
        Entry = e;
        _w = width;
        _compact = compact;
        _bigFigures = bigFigures;
        _icon = e.Role is CustomRoles r ? RoleStyles.Icon(r) : VanillaArt.Cog;
        _on = IsOn;
    }

    private bool IsOn => !Entry.IsRole || Entry.On;
    private int Chance => Entry.Chance?.Item.GetInt() ?? 0;
    private int Count => Entry.Count?.Item.GetInt() ?? 0;

    public override GameObject Build(Transform parent, BuildCtx ctx, float maxWidth, out Vector2 size)
    {
        float h = Height;
        size = new Vector2(_w, h);
        _root = Node("RoleCard", parent, ctx.Layer);
        var t = _root.transform;

        _edge = Panel(t, UiScreen.BackName, size, 0.09f, ctx.Layer);
        _fill = Panel(_edge.transform, UiScreen.FillName, new Vector2(_w - 0.04f, h - 0.04f), 0.07f, ctx.Layer);
        _fill.transform.localPosition = new Vector3(0f, 0f, -0.005f);

        bool role = Entry.IsRole;
        float strip = _compact ? CompactStripW : StripW;
        float left = -_w / 2f;

        // 役職の絵とチェックボックス (簡易表示では横に並べる)
        float iconSize = _compact ? 0.23f : 0.34f;
        var icon = VanillaArt.Icon(_icon, iconSize, Color.white);
        if (icon != null)
        {
            var go = icon.Build(t, ctx, iconSize, out _);
            go.transform.localPosition = _compact
                ? new Vector3(left + (role ? 0.48f : 0.22f), 0f, -0.02f)
                : new Vector3(left + strip / 2f, role ? 0.14f : 0f, -0.02f);
            _iconR = go.GetComponent<SpriteRenderer>();
        }
        if (role)
        {
            _check = new CheckFace(CheckSize, _on, CheckFrame(_on));
            var go = _check.Build(t, ctx, strip, out _);
            go.transform.localPosition = _compact ? new Vector3(left + 0.2f, 0f, -0.02f) : new Vector3(left + strip / 2f, -h / 2f + 0.19f, -0.02f);
        }

        // 簡易表示では、出る役職の出現率 (と人数) を右端に置くぶん、名前の幅を空けておく
        float textX = !_compact ? strip + 0.03f : role ? 0.65f : 0.38f;
        float textL = left + textX, textW = _w - textX - Pad;
        float valueW = _compact && role ? 0.3f : 0f;
        _name = new Label(Entry.Title, _compact ? 1.4f : 1.55f) { Width = textW - valueW, MinFontSize = _compact ? 0.7f : 0.95f, Bold = true, NoWrap = true };
        var nameGo = _name.Build(t, ctx, textW, out var ns);
        nameGo.transform.localPosition = new Vector3(textL + ns.x / 2f, _compact ? 0f : h / 2f - 0.06f - ns.y / 2f, -0.02f);
        if (_compact)
        {
            if (role)
            {
                _value = new Label("", 1.0f) { Width = valueW, NoWrap = true, Bold = true, MinFontSize = 0.55f, TextAlign = TextAlignmentOptions.Right };
                _value.Build(t, ctx, valueW, out _).transform.localPosition = new Vector3(_w / 2f - Pad - valueW / 2f, 0f, -0.02f);
            }
        }
        else
        {
            _lower = new Holder(new Vector2(textW, LowerH));
            _lower.Build(t, ctx, textW, out _).transform.localPosition = new Vector3(textL + textW / 2f, -h / 2f + 0.05f + LowerH / 2f, -0.02f);
        }

        // 幅いっぱいの名前の最後の字に重ならないよう、角に寄せる
        _badge = ChangeDot.Make(t, new Vector3(_w / 2f - 0.035f, h / 2f - 0.035f, -0.03f), ctx.Layer);

        // 押せる所は左の帯と右の 2 つ。重ねないので、どちらに入ったかがぶれない
        if (role && OnToggle != null) AddHit(t, ctx, left, strip, h, OnToggle, true);
        float from = role && OnToggle != null ? strip : 0f;
        AddHit(t, ctx, left + from, _w - from, h, OnOpen);

        Refresh(false);
        return _root;
    }

    private static Color CheckFrame(bool on) => on ? Color.white : CheckFace.DimFrame;

    private void AddHit(Transform t, BuildCtx ctx, float x, float w, float h, Action click, bool toggles = false)
    {
        // 左の帯に当てている間は、箱の縁も色を変える (押すと切り替わるのはこの箱だと分かるように)
        var hit = new HitArea(new Vector2(w, h), click)
        {
            OnHover = () => { if (toggles) _check?.Hover(true); Over(true); },
            OnUnhover = () => { if (toggles) _check?.Hover(false); Over(false); },
        };
        hit.Build(t, ctx, w, out _).transform.localPosition = new Vector3(x + w / 2f, 0f, -0.04f);
    }

    private static SpriteRenderer Panel(Transform parent, string name, Vector2 size, float radius, int layer)
    {
        var sr = Node(name, parent, layer).AddComponent<SpriteRenderer>();
        sr.sprite = MenuArt.Round(radius);
        sr.drawMode = SpriteDrawMode.Sliced;
        sr.size = size;
        return sr;
    }

    private void Over(bool over)
    {
        _over = over;
        PaintFrame();
        if (over) OnHover?.Invoke();
        else OnUnhover?.Invoke();
    }

    // 縁と地。出る役職 = 役職の色の縁と薄い色の地・出ない役職 = 灰の縁と黒に近い地・選んだ役職 = 白い縁・当てている間 = 緑の縁 (本編のボタンと同じ)
    public void PaintFrame()
    {
        if (!_edge) return;
        bool sel = Selected?.Invoke() == true;
        _edge.color = _over ? Button.HoverColor : sel ? Color.white : _on ? Entry.Color : new Color(0.27f, 0.28f, 0.33f, 1f);
        _fill.color = Ground(sel);
    }

    private Color Ground(bool sel)
    {
        var basis = new Color(0.055f, 0.06f, 0.075f, 1f);
        return Color.Lerp(basis, Entry.Color, sel ? 0.3f : _on && Entry.IsRole ? 0.17f : 0f);
    }

    // 今の値に合わせる。animate = 変わった所を動かす
    public void Refresh(bool animate)
    {
        if (!_root) return;
        bool on = IsOn;
        bool flipped = on != _on;
        _on = on;
        PaintFrame();
        var c = Entry.Color;
        if (_name.Built) _name.Built.color = on ? Color.Lerp(MenuOpt.Readable(c), Color.white, 0.15f) : Color.Lerp(MenuOpt.Readable(c), Gray, 0.35f);
        if (_iconR)
        {
            var ic = VanillaArt.IsPainted(_icon) ? Color.white : Color.Lerp(c, Color.white, 0.25f);
            if (!on) ic = Color.Lerp(ic, Gray, 0.45f);
            ic.a = on ? 1f : 0.6f;
            _iconR.color = ic;
        }
        _check?.Set(on, animate, CheckFrame(on));
        bool changed = false;
        foreach (var o in Entry.Opts)
            if (o != Entry.Chance && o.Changed) { changed = true; break; }
        if (_badge && _badge.gameObject.activeSelf != changed) _badge.gameObject.SetActive(changed);

        if (_value?.Built)
        {
            string v = on ? (Entry.Count != null && Count > 1 ? $"{Chance}% ×{Count}" : $"{Chance}%") : "";
            if (v != _value.Content) _value.SetText(v);
        }
        if (_lower?.Screen != null) RefreshLower(animate);
        if (animate && flipped && Entry.IsRole) Flip(on);
    }

    // 名前の下: 出る役職は 1 行の働きと人形・棒、出ない役職は働きを 3 行まで、役職でないまとまりは項目の数
    private void RefreshLower(bool animate)
    {
        // 人形: 3 人までは大きく、15 人までは小さく並べ、それより多い時 (と「人数を数字で」の設定の時) は ×人数。大きさの境目をまたいだら作り直す
        bool small = !_bigFigures && Count is > CrewMeter.CompactMax and <= CrewMeter.PerRow * CrewMeter.MaxRows;
        int items = 0;
        if (!Entry.IsRole)
            foreach (var o in Entry.Opts) if (!o.IsText && o.Shown) items++;
        // 役職でないまとまりは、出ている項目の数が変わったら書き直す (役職の 1〜4 と重ならない負の数)
        int key = !Entry.IsRole ? -1 - items : !_on ? 1 : !small ? 3 : Count <= CrewMeter.PerRow ? 2 : 4;
        if (key == _lowerKey)
        {
            _meter?.Set(Entry.Color, _on, Chance, Count, animate);
            return;
        }
        _lowerKey = key;
        _meter = null;
        float w = _lower.Size.x;
        if (!Entry.IsRole)
        {
            _lower.Screen.Set(new Label(string.Format(Translator.GetString("SettingsUI.Count"), items), 1.1f) { Width = w, Color = DescColor });
            return;
        }
        string text = Entry.Role is CustomRoles r ? RoleStyles.Short(r) : "";
        if (text.Length == 0) text = Entry.Blurb;
        if (key == 1)
        {
            _lower.Screen.Set(new Label(Clip(text, w, DescFont, 3), DescFont) { Width = w, Color = Color.Lerp(DescColor, Gray, 0.15f) });
            return;
        }
        _meter = new CrewMeter(w, Entry.Color, _on, Chance, Entry.Count != null, Count, key == 3) { FontSize = 1.15f, Slim = true };
        _lower.Screen.Set(new Stack(false, new Label(Clip(text, w, DescFont, 1), DescFont) { Width = w, Color = DescColor, Align = Align.Start }, _meter) { Gap = 0.02f, Width = w });
    }

    // 入る分だけの字に切り、切ったら「…」を付ける (字の幅は見本の部品で測る)
    private static string Clip(string text, float width, float font, int lines)
    {
        float room = width * lines - (lines > 1 ? width * 0.32f : 0f);
        float all = Label.Measure(text, font, false);
        if (all <= room || text.Length < 4) return text;
        int n = Math.Max(3, (int)(text.Length * room / all) - 1);
        return text[..Math.Min(n, text.Length)].TrimEnd('、', '。', ' ', ',', '.') + "…";
    }

    public void GrowIn(float delay) => _meter?.GrowIn(delay);

    // 開いた時: 少し下から置き場へ上がる (delay 秒待ってから。待つ間も押せる)
    public void RiseIn(float delay)
    {
        if (!_root) return;
        var t = _root.transform;
        var home = t.localPosition;
        float total = delay + 0.18f;
        UiFx.Play(t, UiFx.ChannelMove, total, p =>
        {
            float q = UiFx.EaseOut(Math.Clamp((p * total - delay) / 0.18f, 0f, 1f));
            t.localPosition = new Vector3(home.x, home.y - 0.14f * (1f - q), home.z);
        });
    }

    // 出す/止めるが切り替わった: 出したら弾んで役職の色に光り、止めたら少し沈む
    private void Flip(bool on)
    {
        UiFx.Pop(_root.transform, on ? 0.06f : -0.04f, on ? 0.2f : 0.16f);
        if (!on || !_fill) return;
        var flash = Color.Lerp(Color.black, Entry.Color, 0.65f);
        UiFx.Play(_fill, UiFx.ChannelColor, 0.35f, p => _fill.color = Color.Lerp(flash, Ground(Selected?.Invoke() == true), UiFx.EaseOut(p)));
    }
}
