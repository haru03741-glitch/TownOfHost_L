// Based on https://github.com/haru03741-glitch/More-Roles-Plus src/Options/RoleBrowser.cs (GPL-3.0),
// which is based on https://github.com/Dolly1016/Nebula-Public NebulaPluginNova/Configuration/NebulaSettingMenu.cs (GPL-3.0)
using System;
using TMPro;
using TownOfHostL.Roles.Core;
using UnityEngine;

namespace TownOfHostL.SettingsUI;

internal sealed class RoleCard : Widget
{
    public const float FullH = 0.8f, CompactH = 0.38f;
    private const float StripW = 0.46f, CompactStripW = 0.4f, Pad = 0.07f, CheckSize = 0.24f, LowerH = 0.46f, DescFont = 1.1f;
    private const float InfoSize = 0.24f, InfoCol = 0.32f;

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

        float textX = !_compact ? strip + 0.03f : role ? 0.65f : 0.38f;
        float textL = left + textX, textW = _w - textX - Pad;
        float valueW = _compact && role ? 0.3f : 0f;
        bool info = Entry.Role is CustomRoles;
        float infoW = info ? InfoCol : 0f;
        string tag = Entry.Role is CustomRoles owned ? RoleSet.OriginTag(owned, true) : "";
        float tagW = tag.Length > 0 && !_compact ? tag.RemoveHtmlTags().Length switch { > 4 => 0.42f, > 2 => 0.32f, _ => 0.2f } : 0f;
        if (tag.Length > 0)
            new Label(tag, _compact ? 0.7f : 0.85f) { Width = Mathf.Max(tagW, 0.2f), NoWrap = true, Bold = true, MinFontSize = 0.4f, TextAlign = TextAlignmentOptions.Center }.Build(t, ctx, 0.4f, out _)
                .transform.localPosition = _compact ? new Vector3(left + 0.57f, -h / 2f + 0.075f, -0.03f) : new Vector3(_w / 2f - Pad - infoW - tagW / 2f, h / 2f - 0.16f, -0.02f);
        _name = new Label(Entry.Title, _compact ? 1.4f : 1.55f) { Width = textW - valueW - infoW - tagW, MinFontSize = _compact || tagW > 0f ? 0.7f : 0.95f, Bold = true, NoWrap = true };
        var nameGo = _name.Build(t, ctx, textW, out var ns);
        nameGo.transform.localPosition = new Vector3(textL + ns.x / 2f, _compact ? 0f : h / 2f - 0.06f - ns.y / 2f, -0.02f);
        if (_compact)
        {
            if (role)
            {
                _value = new Label("", 1.0f) { Width = valueW, NoWrap = true, Bold = true, MinFontSize = 0.55f, TextAlign = TextAlignmentOptions.Right };
                _value.Build(t, ctx, valueW, out _).transform.localPosition = new Vector3(_w / 2f - Pad - infoW - valueW / 2f, 0f, -0.02f);
            }
        }
        else
        {
            _lower = new Holder(new Vector2(textW, LowerH));
            _lower.Build(t, ctx, textW, out _).transform.localPosition = new Vector3(textL + textW / 2f, -h / 2f + 0.05f + LowerH / 2f, -0.02f);
        }

        _badge = ChangeDot.Make(t, new Vector3(_w / 2f - 0.035f, h / 2f - 0.035f, -0.03f), ctx.Layer);

        if (role && OnToggle != null) AddHit(t, ctx, left, strip, h, OnToggle, toggles: true);
        float from = role && OnToggle != null ? strip : 0f;
        if (!info) AddHit(t, ctx, left + from, _w - from, h, OnOpen);
        else
        {
            AddHit(t, ctx, left + from, _w - from - InfoCol, h, OnOpen);
            float infoY = _compact ? 0f : h / 2f - 0.05f - InfoSize / 2f;
            float below = _compact ? 0f : h / 2f + infoY - InfoSize / 2f - 0.02f;
            if (below > 0.05f) AddHit(t, ctx, _w / 2f - InfoCol, InfoCol, below, OnOpen, y: -h / 2f + below / 2f);
            BuildInfo(t, ctx, new Vector3(_w / 2f - InfoCol / 2f - 0.02f, infoY, -0.05f));
        }

        Refresh(false);
        return _root;
    }

    private static Color CheckFrame(bool on) => on ? Color.white : CheckFace.DimFrame;

    private void AddHit(Transform t, BuildCtx ctx, float x, float w, float h, Action click, bool toggles = false, float y = 0f)
    {
        var hit = new HitArea(new Vector2(w, h), click)
        {
            OnHover = () => { if (toggles) _check?.Hover(true); Over(true); },
            OnUnhover = () => { if (toggles) _check?.Hover(false); Over(false); },
        };
        hit.Build(t, ctx, w, out _).transform.localPosition = new Vector3(x + w / 2f, y, -0.04f);
    }

    private static readonly Color InfoColor = new(0.55f, 0.8f, 1f, 1f);
    private static readonly bool Touch = OperatingSystem.IsAndroid();
    private static (RoleCard card, Button button) _infoOver;

    private void BuildInfo(Transform t, BuildCtx ctx, Vector3 pos)
    {
        Button b = null;
        b = new Button("?", () =>
        {
            if (!Touch) { OnOpen?.Invoke(); return; }
            var a = b.BackRenderer ? b.BackRenderer.transform : null;
            if (Tooltip.ShownFor(a)) Tooltip.Hide();
            else Tooltip.Show(a, InfoText());
        }, 1.2f)
        {
            Size = new Vector2(InfoSize, InfoSize),
            Padding = Vector2.zero,
            Color = InfoColor,
            OnHover = () =>
            {
                _infoOver = (this, b);
                if (!Touch && b.BackRenderer) Tooltip.Show(b.BackRenderer.transform, InfoText());
            },
            OnUnhover = () =>
            {
                if (_infoOver.card == this) _infoOver = default;
                if (!Touch) Tooltip.Hide();
            },
        };
        b.Build(t, ctx, InfoSize, out _).transform.localPosition = pos;
    }

    private string InfoText()
    {
        if (Entry.Role is not CustomRoles r) return null;
        var sb = new System.Text.StringBuilder();
        sb.Append(Utils.GetRoleInfoLongWithColor(r).Replace("\\n", "\n").TrimEnd());
        sb.Append("\n<size=85%><#b7ff8c>■ ").Append(Translator.GetString("RoleDictionary.Settings")).Append("</color>\n");
        sb.Append(Entry.Values).Append('\n');
        if (Options.CustomRoleSpawnChances.TryGetValue(r, out var opt))
        {
            var lines = new System.Text.StringBuilder();
            Utils.ShowChildrenSettings(opt, ref lines);
            sb.Append(lines.ToString().TrimEnd());
        }
        if (!Touch)
        {
            bool host = AmongUsClient.Instance && AmongUsClient.Instance.AmHost;
            sb.Append("\n<#8c8c8c>").Append(Translator.GetString(host ? "RoleCard.InfoRightClickHost" : "RoleCard.InfoRightClickSelf")).Append("</color>");
        }
        sb.Append("</size>");
        return sb.ToString();
    }

    internal static void Tick()
    {
        var (card, b) = _infoOver;
        if (card == null || !Input.GetMouseButtonDown(1)) return;
        if (b == null || !b.BackRenderer || !b.BackRenderer.gameObject.activeInHierarchy || !card.Alive) { _infoOver = default; return; }
        if (card.Entry.Role is CustomRoles r) Modules.RoleShare.Post(r);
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

    private void RefreshLower(bool animate)
    {
        bool small = !_bigFigures && Count is > CrewMeter.CompactMax and <= CrewMeter.PerRow * CrewMeter.MaxRows;
        int items = 0;
        if (!Entry.IsRole)
            foreach (var o in Entry.Opts) if (!o.IsText && o.Shown) items++;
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
        _lower.Screen.Set(new Stack(false, new Label(Clip(text, w, DescFont, 1), DescFont) { Width = w, Color = DescColor, Align = Align.Start, NoWrap = true }, _meter) { Gap = 0.02f, Width = w });
    }

    private static string Clip(string text, float width, float font, int lines)
    {
        float room = lines > 1 ? width * lines - width * 0.32f : width * 0.95f;
        float all = Label.Measure(text, font, false);
        if (all <= room || text.Length < 4) return text;
        int n = Math.Min(text.Length, Math.Max(2, (int)(text.Length * room / all)));
        string cut = Cut(text, n);
        while (n > 2 && Label.Measure(cut, font, false) > room) cut = Cut(text, --n);
        return cut;
    }

    private static string Cut(string text, int n) => text[..n].TrimEnd('、', '。', ' ', ',', '.') + "…";

    public void GrowIn(float delay) => _meter?.GrowIn(delay);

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

    private void Flip(bool on)
    {
        UiFx.Pop(_root.transform, on ? 0.06f : -0.04f, on ? 0.2f : 0.16f);
        if (!on || !_fill) return;
        var flash = Color.Lerp(Color.black, Entry.Color, 0.65f);
        UiFx.Play(_fill, UiFx.ChannelColor, 0.35f, p => _fill.color = Color.Lerp(flash, Ground(Selected?.Invoke() == true), UiFx.EaseOut(p)));
    }
}
