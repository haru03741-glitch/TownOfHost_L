using System;
using System.Collections.Generic;
using System.Globalization;
using TownOfHostL.Roles.Core;
using TMPro;
using UnityEngine;

namespace TownOfHostL.SettingsUI;

internal static class SettingDemo
{
    internal const float StageW = 2.6f, StageH = 0.98f;
    private const float W = 2.78f, H = 1.86f, Left = -4.72f, Bottom = -2.56f;
    private const float HoverDelay = 0.18f, StayAfter = 0.3f, TouchSeconds = 8f, HitEvery = 0.08f;
    private const int Order = 310;
    private static readonly Color Panel = new(0.06f, 0.06f, 0.08f, 0.97f), Edge = new(0.55f, 0.8f, 1f, 1f);
    private static readonly bool Touch = OperatingSystem.IsAndroid();

    private static readonly List<(MenuOpt opt, Label name, float width, float below)> Rows = new();
    private static MenuOpt _opt, _want;
    private static float _wantSince, _lostAt, _nextHit, _until, _started, _nextLook;
    private static Vector3 _mouse;
    private static int _index = -1;
    private static GameObject _go;
    private static UiScreen _screen;
    private static Label _caption;
    private static DemoStage _stage;
    private static string _scene;
    private static DemoValue _value;

    internal static void Register(MenuOpt opt, Label name, float width, float below = 0f)
    {
        if (SceneOf(opt) != null) Rows.Add((opt, name, width, below));
    }

    internal static void Skip(MenuOpt opt)
    {
        if (Rows.Count > 0 && Rows[^1].opt == opt) Rows.RemoveAt(Rows.Count - 1);
    }

    internal static void Edited(MenuOpt opt)
    {
        if (!Main.SettingDemos.Value || SceneOf(opt) == null) return;
        Show(opt);
        _until = Time.unscaledTime + (Touch ? TouchSeconds : 1.2f);
    }

    internal static void Tapped(MenuOpt opt)
    {
        if (Touch) Edited(opt);
    }

    internal static void Forget()
    {
        Hide();
        Rows.Clear();
        DemoStage.Release();
    }

    internal static void Tick()
    {
        if (!Main.SettingDemos.Value || Rows.Count == 0 || RolePickMenu.IsOpen || AskBox.IsOpen
            || HudManager.InstanceExists && HudManager.Instance.Chat && HudManager.Instance.Chat.IsOpenOrOpening) { Hide(); return; }
        float now = Time.unscaledTime;
        if (!Touch) Hover(now);
        else if (_opt != null && now > _until) Hide();
        if (_opt == null) return;
        if (!_go || !_go.transform.parent.gameObject.activeInHierarchy || !Alive(_opt)) { Hide(); return; }
        if (now >= _nextLook)
        {
            _nextLook = now + 0.15f;
            _opt.Sync();
            if (_opt.Index != _index) Read(now);
        }
        _stage.Begin();
        DemoScenes.Draw(_stage, _scene, _value, now - _started);
        _stage.End();
    }

    private static bool Alive(MenuOpt opt)
    {
        foreach (var r in Rows)
            if (r.opt == opt && r.name.Built && r.name.Built.gameObject.activeInHierarchy) return true;
        return false;
    }

    private static void Hover(float now)
    {
        var mouse = Input.mousePosition;
        if (now >= _nextHit || mouse != _mouse && now >= _nextHit - HitEvery * 3f)
        {
            _mouse = mouse;
            _nextHit = now + HitEvery * 4f;
            var over = Over(mouse);
            if (over != _want) { _want = over; _wantSince = now; if (over == null) _lostAt = now; }
        }
        if (_want != null && _want != _opt && now - _wantSince >= (_opt != null ? 0.05f : HoverDelay)) Show(_want);
        else if (_want == null && _opt != null && now - _lostAt >= StayAfter && now > _until) Hide();
    }

    internal static MenuOpt Over(Vector3 mouse)
    {
        var cam = Camera.main;
        if (!cam) return null;
        Vector2 p = cam.ScreenToWorldPoint(mouse);
        MenuOpt found = null;
        for (int i = Rows.Count - 1; i >= 0; i--)
        {
            var (opt, name, width, below) = Rows[i];
            var t = name.Built;
            if (!t) { Rows.RemoveAt(i); continue; }
            if (found != null) continue;
            var at = t.transform.position;
            float scale = t.transform.lossyScale.x;
            if (p.y > at.y + 0.17f * scale || p.y < at.y - (0.17f + below) * scale) continue;
            float left = at.x - name.Width * scale / 2f;
            if (p.x < left - 0.05f || p.x > left + width * scale) continue;
            if (!t.gameObject.activeInHierarchy || name.ClickMask && !name.ClickMask.OverlapPoint(p)) continue;
            found = opt;
        }
        return found;
    }

    private static void Show(MenuOpt opt)
    {
        float now = Time.unscaledTime;
        if (_opt == opt && _go) { opt.Sync(); if (opt.Index != _index) Read(now); return; }
        Transform anchor = null;
        foreach (var r in Rows)
            if (r.opt == opt && r.name.Built && r.name.Built.gameObject.activeInHierarchy) anchor = r.name.Built.transform;
        if (!anchor) return;
        var root = Tooltip.Root(anchor);
        if (root.parent) root = root.parent;
        if (!_go || _go.transform.parent != root) Build(root, anchor);
        if (!_go) return;
        _opt = opt;
        _scene = SceneOf(opt);
        Read(now);
    }

    private static void Build(Transform root, Transform anchor)
    {
        Hide();
        var cam = Camera.main;
        if (!cam) return;
        _go = new GameObject("TohlSettingDemo") { layer = anchor.gameObject.layer };
        _go.transform.SetParent(root, false);
        _go.AddComponent<UnityEngine.Rendering.SortingGroup>().sortingOrder = Order;
        _screen = new UiScreen(_go.transform) { Anchor = Align.Center, MaxWidth = W, BaseOrder = 1 };
        _caption = new Label("", 1.3f) { Width = W - 0.24f, TextAlign = TextAlignmentOptions.Center, MinFontSize = 1f };
        _screen.Set(new Box(new Spacer(0.1f, 0.1f)) { Size = new Vector2(W, H), Color = Edge, Fill = Panel });
        _screen.Append(_caption, _go.transform, 200, out _);
        if (_caption.Built) _caption.Built.transform.localPosition = new Vector3(0f, -H / 2f + (H - StageH - 0.09f) / 2f, -0.05f);
        _stage = new DemoStage(_go.transform, new Vector3(0f, H / 2f - StageH / 2f - 0.09f, -0.02f), 10, _go.layer);

        float unit = cam.orthographicSize / 3f;
        var c = cam.transform.position;
        float half = cam.orthographicSize * cam.aspect;
        float x = Math.Max(c.x + Left * unit, c.x - half + 0.05f * unit), y = c.y + Bottom * unit;
        float s = unit / Math.Max(root.lossyScale.x, 0.0001f);
        _go.transform.localScale = new Vector3(s, s, 1f);
        var at = root.InverseTransformPoint(new Vector3(x + W / 2f * unit, y + H / 2f * unit, anchor.position.z));
        _go.transform.localPosition = new Vector3(at.x, at.y, root.InverseTransformPoint(anchor.position).z - 20f);
    }

    private static void Read(float now)
    {
        _started = now;
        _opt.Sync();
        _index = _opt.Index;
        _scene = SceneOf(_opt);
        _value = DemoValue.Of(_opt, ref _scene);
        _caption.SetText(DemoValue.Caption(_opt, _scene, _value));
    }

    private static void Hide()
    {
        _opt = null;
        _index = -1;
        _stage = null;
        _caption = null;
        _screen?.Clear();
        _screen = null;
        if (_go) UnityEngine.Object.Destroy(_go);
        _go = null;
    }

    private static string SceneOf(MenuOpt opt)
    {
        if (opt is VanillaMenuOpt v) return DemoRules.Vanilla(v.SettingTitle);
        if (opt.Item == null || opt.IsText || opt.Commands != null) return null;
        char kind = DemoValue.KindOf(opt);
        return DemoRules.For(kind, Japanese(opt));
    }

    private static readonly Dictionary<string, string> Names = new();

    private static string Japanese(MenuOpt opt)
    {
        string name = opt.Item.Name;
        if (Names.TryGetValue(name, out var s)) return s;
        s = Translator.HasString(name) ? Translator.GetString(name, SupportedLangs.Japanese) : name;
        return Names[name] = s.RemoveHtmlTags();
    }

    internal static string Dump(string wanted)
    {
        var sb = new System.Text.StringBuilder();
        foreach (var (opt, name, _, _) in Rows)
            if (name.Built && name.Built.gameObject.activeInHierarchy && (wanted == "" || opt.PlainLabel.Contains(wanted)))
            {
                var scene = SceneOf(opt);
                var v = DemoValue.Of(opt, ref scene);
                sb.AppendLine($"{opt.PlainLabel} [{scene}] {DemoValue.Caption(opt, scene, v)}");
                if (wanted != "") { Edited(opt); _until = Time.unscaledTime + 60f; _want = null; break; }
            }
        return sb.ToString();
    }
}

internal struct DemoValue
{
    public float Number;
    public bool On, Endless, None;
    public string Text;
    public Color Color;

    internal static char KindOf(MenuOpt opt) => opt.IsToggle ? 'b' : opt.Item is FilterOptionItem ? 'r' : opt.Item is StringOptionItem ? 'z' : opt.Item?.ValueFormat switch
    {
        OptionFormat.Seconds or OptionFormat.Minutes => 's',
        OptionFormat.Percent => 'p',
        OptionFormat.Multiplier => 'x',
        _ => 'c',
    };

    internal static DemoValue Of(MenuOpt opt, ref string scene)
    {
        var v = new DemoValue { Text = (opt.Display() ?? "").RemoveHtmlTags(), On = opt.Index != 0, Color = MenuOpt.Readable(opt.NameColor) };
        if (v.Color.r > 0.9f && v.Color.g > 0.9f && v.Color.b > 0.9f) v.Color = new Color(0.35f, 0.85f, 1f);
        for (var p = opt.Item?.Parent; p != null; p = p.Parent)
        {
            if (!RoleIds.TryParse(p.Name, true, out CustomRoles role) || !RoleIds.Exists(role)) continue;
            v.Color = MenuOpt.Readable(Utils.GetRoleColor(role));
            break;
        }
        if (scene != null && scene[0] == '!') { scene = scene[1..]; v.On = !v.On; }
        if (scene == "Range" && (opt.Item is StringOptionItem || opt is VanillaMenuOpt)) v.Number = 1f + opt.Index * 0.9f;
        else if (opt.ValueAt(opt.Index) is { } n) v.Number = (float)n;
        if (opt.Item?.ValueFormat == OptionFormat.Minutes) v.Number *= 60f;
        if (opt.IsToggle || opt.Item is FilterOptionItem or StringOptionItem) return v;
        v.Endless = v.Text.Contains('∞');
        v.None = v.Text.Contains('×');
        return v;
    }

    internal static string Caption(MenuOpt opt, string scene, DemoValue v)
    {
        if (scene == "Chance" && opt.Item is { Parent: null } && RoleIds.TryParse(opt.Item.Name, true, out CustomRoles role) && RoleIds.Exists(role)) scene = "RoleChance";
        string key = "SettingDemo." + scene;
        string sub = key + (v.On ? ".On" : ".Off");
        string text;
        if (Translator.HasString(sub)) text = Translator.GetString(sub);
        else if (v.None) text = Translator.GetString("SettingDemo.None");
        else if (v.Endless && Translator.HasString(key + ".Endless")) text = Translator.GetString(key + ".Endless");
        else if (v.Number == 0f && Translator.HasString(key + ".Zero")) text = Translator.GetString(key + ".Zero");
        else text = Translator.GetString(key);
        string more = scene is "Chance" or "RoleChance" ? Math.Round(v.Number / 10f, MidpointRounding.AwayFromZero).ToString(CultureInfo.InvariantCulture) : "";
        return text.Replace("{0}", $"<b><color=#ffd84a>{v.Text}</color></b>").Replace("{1}", more);
    }
}
