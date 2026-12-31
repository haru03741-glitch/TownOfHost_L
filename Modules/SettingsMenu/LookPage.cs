using System;
using System.Collections.Generic;
using System.Linq;
using TMPro;
using UnityEngine;
using TownOfHostL.Modules;
using TownOfHostL.Platform;
using Object = UnityEngine.Object;

namespace TownOfHostL.SettingsUI;

internal static class LookPage
{
    public static readonly Color TabColor = new(0.78f, 0.62f, 1f);

    private static float H => PageLook.H;
    private const float W = 6.3f, Inner = W - 0.2f, ListW = Inner - 0.1f, Pad = 0.1f, BarH = 0.4f, StatusH = 0.28f;
    private static readonly Color SubText = new(0.78f, 0.8f, 0.86f, 1f), Gold = new(1f, 0.82f, 0.2f, 1f), Dim = new(0.42f, 0.42f, 0.45f, 1f);
    private static readonly Color Green = new(0.45f, 0.9f, 0.55f), Blue = new(0.4f, 0.75f, 1f), Red = new(1f, 0.45f, 0.45f);

    private static GameObject _root;
    private static UiScreen _screen;
    private static IntPtr _menu;
    private static LookKind _kind;
    private static LookDesign _work, _old, _drop;
    private static string _picked = "", _status = "", _imageFor = "";
    private static bool _changed;
    private static float _h, _s, _v;
    private static Box _swatch;
    private static Label _hex;

    public static bool Built => _root && _screen != null && _screen.Alive;

    public static void Forget()
    {
        _screen?.Clear();
        _screen = null;
        if (_root) Object.Destroy(_root);
        _root = null;
        _menu = IntPtr.Zero;
        _swatch = null;
        _hex = null;
        _drop = null;
        _status = "";
        _imageFor = "";
        if (LookLayout.Editing) LookLayout.Close();
        if (_work == null) return;
        _work = _old = null;
        Looks.Try(null);
    }

    public static void Build(GameOptionsMenu m)
    {
        if (Built && m && _menu == m.Pointer) { Refresh(); return; }
        Forget();
        if (!m || !UiAssets.Box) return;
        for (int i = 0; i < m.transform.childCount; i++)
        {
            var c = m.transform.GetChild(i);
            if (c.name != "CloseButton") c.gameObject.SetActive(false);
        }
        _root = Widget.Node("Tohl_lookpage", m.transform, m.gameObject.layer);
        PageLook.Place(_root);
        _root.AddComponent<UnityEngine.Rendering.SortingGroup>().sortingOrder = 5;
        SettingsCover.Add(_root);
        _menu = m.Pointer;
        _screen = new UiScreen(_root.transform) { MaxWidth = W, BaseOrder = 1 };
        Refresh();
    }

    public static void Show() { if (Built) Refresh(); }

    public static void Tick()
    {
        if (!_changed || Input.GetMouseButton(0) || Input.touchCount > 0) return;
        _changed = false;
        if (_work == null) return;
        Looks.Try(_work);
        Refresh();
    }

    private static void Refresh()
    {
        if (!Built) return;
        _swatch = null;
        _hex = null;
        _screen.Set(new Layers(W, H).Add(_work == null ? ListView() : _imageFor.Length > 0 ? ImageView() : EditView(), 0f, 0f));
    }

    private static Widget ListView()
    {
        float tw = (Inner - 0.1f) / 2f, h = H - BarH * 2f - StatusH - Pad * 3f;
        var tabs = new Stack(true) { Gap = 0.1f };
        foreach (var k in new[] { LookKind.Ui, LookKind.Message })
        {
            var v = k;
            bool on = v == _kind;
            tabs.Add(Btn(Tr("Look.Kind." + v), tw, BarH, on ? TabColor : Dim, () => { _kind = v; _status = ""; _drop = null; }, on ? Color.Lerp(Color.black, TabColor, 0.25f) : null));
        }
        var page = new Stack(false, tabs) { Gap = Pad, Width = W, Align = Align.Start };
        var list = new Stack(false) { Gap = 0.06f, Width = ListW, Align = Align.Start };
        foreach (var d in Looks.All(_kind).OrderBy(d => d.Builtin)) list.Add(Row(d));
        page.Add(new ScrollView(new Vector2(W, h), new Stack(true, new Spacer(0.1f, 0.01f), list) { Gap = 0f, Align = Align.Start }) { Tag = "look" + _kind });
        page.Add(new Label(_status.Length > 0 ? _status : Tr(_kind == LookKind.Ui ? "Look.UiHint" : "Look.MsgHint"), 1.2f) { Color = _status.Length > 0 ? Gold : SubText, Width = Inner, MaxLines = 1, MinFontSize = 0.75f });
        float bw = (Inner - 0.2f) / 3f;
        page.Add(new Stack(true,
            Btn(Tr("Look.New"), bw, BarH, Green, () => Edit(null, Looks.Now(_kind))),
            Btn(Tr("Look.Paste"), bw, BarH, Blue, Paste),
            Btn(Tr("Look.Copy"), bw, BarH, Blue, () =>
            {
                var d = Looks.Now(_kind);
                GUIUtility.systemCopyBuffer = d.Builtin ? CopyOf(d, Looks.Label(d)).Code : d.Code;
                _status = string.Format(Tr("Look.Copied"), Looks.Label(d));
            })) { Gap = 0.1f });
        return page;
    }

    private static LookDesign CopyOf(LookDesign d, string name) => d.Copy(Looks.Clean(name, Looks.NameMax));

    private static Widget Row(LookDesign d)
    {
        const float h = 0.52f, small = 0.68f;
        bool on = Looks.InUse(d);
        var row = new Layers(ListW, h);
        row.Add(new Box(null) { Size = new Vector2(ListW, h), Color = on ? TabColor : Dim, Fill = on ? new Color(0.17f, 0.13f, 0.24f) : Color.black }, 0f, 0f);
        const float sampleW = 1.75f;
        float buttons = small * 2f + 0.06f + (d.Builtin ? 0f : small + 0.06f), nameW = ListW - sampleW - buttons - 0.36f;
        var parts = new Stack(true, Sample(d, sampleW, 0.36f),
            new Label(Looks.Label(d), 1.4f) { Bold = true, NoWrap = true, Width = nameW, MinFontSize = 0.8f }) { Gap = 0.08f };
        parts.Add(on ? new Label(Tr("Look.Using"), 1.2f) { Color = TabColor, Bold = true, NoWrap = true, Width = small, MinFontSize = 0.7f, TextAlign = TextAlignmentOptions.Center }
            : Btn(Tr("Look.Use"), small, 0.36f, Green, () => { Looks.Use(d); _status = string.Format(Tr("Look.Used"), Looks.Label(d)); Applied(); }));
        parts.Add(Btn(Tr(d.Builtin ? "Look.Base" : "Look.Edit"), small, 0.36f, Blue, () => Edit(d.Builtin ? null : d, d)));
        if (!d.Builtin) parts.Add(Btn(Tr(_drop == d ? "Look.DropSure" : "Look.Drop"), small, 0.36f, Red, () =>
        {
            if (_drop != d) { _drop = d; return; }
            _drop = null;
            bool used = Looks.InUse(d);
            Looks.Drop(d);
            _status = string.Format(Tr("Look.Dropped"), d.Name);
            if (used) Applied();
        }));
        row.Add(parts, 0.08f, 0.08f);
        return row;
    }

    private static Widget Sample(LookDesign d, float w, float h)
    {
        if (d.Kind == LookKind.Message)
        {
            return new Box(new Label(Patches.SystemChatStylePatch.Restyle(Looks.TitleOf(d)), 1f) { Plain = true, NoWrap = true, Width = w - 0.1f, MinFontSize = 0.45f, TextAlign = TextAlignmentOptions.Center, Color = Color.black })
            { Raw = true, Size = new Vector2(w, h), Padding = new Vector2(0.05f, 0.02f), Color = Dim, Fill = Color.white };
        }
        var back = d.Color("base") ?? new Color(0.06f, 0.07f, 0.15f);
        var button = d.Color("button") ?? new Color(0.15f, 0.19f, 0.35f);
        float r = 0.08f * d.Number("round") / 100f;
        var inside = new Stack(true,
            new Label(Tr("Look.SampleHead"), 1f) { Raw = true, Plain = true, Bold = true, NoWrap = true, Width = w * 0.4f, MinFontSize = 0.6f, Color = d.Color("head") ?? new Color(0.58f, 0.82f, 1f) },
            new Box(new Label(Tr("Look.SampleButton"), 0.95f) { Raw = true, Plain = true, NoWrap = true, Width = w * 0.38f, MinFontSize = 0.6f, TextAlign = TextAlignmentOptions.Center, Color = Looks.TextOn(button, d.Color("ink")) })
            { Raw = true, Radius = Math.Max(0.02f, r), Size = new Vector2(w * 0.42f, h - 0.12f), Padding = new Vector2(0.02f, 0.01f), Color = d.Color("line") ?? button, Fill = button }) { Gap = 0.06f };
        return new Box(inside) { Raw = true, Radius = Math.Max(0.02f, r), Size = new Vector2(w, h), Padding = new Vector2(0.06f, 0.02f), Color = d.Color("line") ?? new Color(0.3f, 0.32f, 0.37f), Fill = back };
    }

    private static void Edit(LookDesign old, LookDesign from)
    {
        _old = old;
        _work = CopyOf(from, old != null ? old.Name : Looks.FreeName(_kind, from.Builtin ? Tr("Look.Mine") : from.Name));
        _status = "";
        _drop = null;
        _picked = _imageFor = "";
        Looks.Try(_work);
    }

    private static void Pick(string key, Color fallback)
    {
        _picked = _picked == key ? "" : key;
        Color.RGBToHSV(_work.Color(key) ?? fallback, out _h, out _s, out _v);
    }

    private static Color Usual(string key) => (_work.Kind, key) switch
    {
        (LookKind.Ui, "base") => new Color(0.06f, 0.07f, 0.15f),
        (LookKind.Ui, "button") => new Color(0.15f, 0.19f, 0.35f),
        (LookKind.Ui, "line") => new Color(0.3f, 0.32f, 0.37f),
        (LookKind.Ui, "head") => new Color(0.58f, 0.82f, 1f),
        (LookKind.Message, "color") => HtmlColor.Parse("#aaaaff", Color.white),
        (LookKind.Message, "color2") => _work.Color("color") ?? HtmlColor.Parse("#aaaaff", Color.white),
        (LookKind.Message, "ink") => new Color(0.12f, 0.12f, 0.12f),
        _ => Color.white,
    };

    private static Widget EditView()
    {
        const float labelW = 1.75f, viewH = 0.62f;
        var page = new Stack(false) { Gap = Pad, Width = W, Align = Align.Start };
        page.Add(new Stack(true,
            new Label(Tr("Look.Name"), 1.3f) { Color = SubText, Width = 0.62f, NoWrap = true, MinFontSize = 0.8f },
            new TextField(new Vector2(2.35f, BarH), _work.Name, "") { MaxLength = Looks.NameMax, OnChange = s => { if (_work != null) _work.Name = s ?? ""; }, OnSubmit = TextField.Blur, OnCancel = TextField.Blur },
            Sample(_work, Inner - 0.62f - 2.35f - 0.16f, viewH - 0.1f)) { Gap = 0.08f });

        var list = new Stack(false) { Gap = 0.07f, Width = ListW, Align = Align.Start };
        if (_work.Kind == LookKind.Ui) list.Add(Btn(Tr("Look.PlaceOpen"), ListW - 0.1f, 0.4f, TabColor, () => { TextField.Blur(); LookLayout.Open(); }));
        foreach (var part in Looks.PartsOf(_work.Kind))
        {
            var p = part;
            if (PlatformInfo.Touch && (p.Type == LookField.Image || p.Key == "imgalpha")) continue;
            string name = Tr($"Look.{(_work.Kind == LookKind.Ui ? "Ui" : "Msg")}Part.{p.Key}");
            if (p.Key == "title") list.Add(new Label(Tr("Look.SharedHead"), 1.2f) { Color = Gold, Width = ListW, NoWrap = true, MinFontSize = 0.7f });
            if (p.Key == "ink" && _work.Kind == LookKind.Message) list.Add(new Label(Tr("Look.OwnHead"), 1.2f) { Color = Gold, Width = ListW, NoWrap = true, MinFontSize = 0.7f });
            var row = new Stack(true, new Label(name, 1.3f) { Width = labelW, NoWrap = true, MinFontSize = 0.75f }) { Gap = 0.08f };
            const float right = ListW - labelW - 0.2f;
            switch (p.Type)
            {
                case LookField.Color:
                    bool open = _picked == p.Key, set = _work.Color(p.Key) != null;
                    var now = _work.Color(p.Key) ?? Usual(p.Key);
                    var swatch = new Box(null) { Raw = true, Size = new Vector2(0.5f, 0.32f), Color = Color.white, Fill = now };
                    var hex = new Label(set ? Looks.Hex(now) : Tr("Look.AsIs"), 1.25f) { Width = 1.1f, NoWrap = true, MinFontSize = 0.7f, Color = set ? Color.white : SubText };
                    row.Add(swatch).Add(hex).Add(Btn(Tr(open ? "Look.CloseColor" : "Look.PickColor"), 1.05f, 0.34f, open ? TabColor : Blue, () => Pick(p.Key, Usual(p.Key))));
                    if (set) row.Add(Btn(Tr("Look.Undo"), 1.05f, 0.34f, Dim, () => { _work.Put(p.Key, null); _picked = ""; Looks.Try(_work); }));
                    list.Add(row);
                    if (!open) break;
                    _swatch = swatch;
                    _hex = hex;
                    list.Add(Bar("Look.Hue", _h, v => _h = v));
                    list.Add(Bar("Look.Sat", _s, v => _s = v));
                    list.Add(Bar("Look.Val", _v, v => _v = v));
                    var code = new TextField(new Vector2(1.5f, 0.34f), Looks.Hex(now), "#ffffff") { MaxLength = 7 };
                    code.OnSubmit = () => Act(TextField.Blur);
                    code.OnCancel = TextField.Blur;
                    code.OnChange = s =>
                    {
                        s = (s ?? "").Trim();
                        if (!s.StartsWith('#')) s = "#" + s;
                        if (s.Length != 7 || !HtmlColor.TryParse(s, out var c)) return;
                        Color.RGBToHSV(c, out _h, out _s, out _v);
                        _work.Put(p.Key, Looks.Hex(c));
                        Paint(c);
                    };
                    list.Add(new Stack(true, new Label(Tr("Look.Hex"), 1.15f) { Color = SubText, Width = labelW, NoWrap = true, TextAlign = TextAlignmentOptions.Right, MinFontSize = 0.7f }, code) { Gap = 0.1f });
                    break;
                case LookField.Percent:
                    var number = new Label(_work.Number(p.Key) + "%", 1.25f) { Width = 0.6f, NoWrap = true };
                    row.Add(new Slider(right - 0.7f, (_work.Number(p.Key) - p.Min) / (float)(p.Max - p.Min), v =>
                    {
                        int n = Mathf.RoundToInt(Mathf.Lerp(p.Min, p.Max, v) / 5f) * 5;
                        if (_work == null) return v;
                        if (n != _work.Number(p.Key)) { _work.Put(p.Key, n == p.Normal ? null : n.ToString()); number.SetText(n + "%"); _changed = true; }
                        return (n - p.Min) / (float)(p.Max - p.Min);
                    }) { Color = TabColor }).Add(number);
                    list.Add(row);
                    break;
                case LookField.Text:
                    row.Add(new TextField(new Vector2(right, 0.36f), _work.Text(p.Key), Tr("Look.TitleHint")) { MaxLength = Looks.TitleMax, OnChange = s => _work?.Put(p.Key, Looks.Clean(s, Looks.TitleMax)), OnSubmit = () => Act(TextField.Blur), OnBlur = () => _changed = true, OnCancel = TextField.Blur });
                    list.Add(row);
                    break;
                case LookField.Image:
                    var file = _work.Text(p.Key);
                    row.Add(Btn(file.Length > 0 ? file : Tr("Look.ChooseImage"), right - 1.13f, 0.34f, Blue, () => _imageFor = p.Key));
                    row.Add(Btn(Tr("Look.Undo"), 1.05f, 0.34f, Dim, () => { _work.Put(p.Key, null); Looks.Try(_work); }));
                    list.Add(row);
                    break;
                case LookField.Choice:
                    var chosen = _work.Text(p.Key).Length == 0 ? p.Choices[0] : _work.Text(p.Key);
                    row.Add(Btn(Tr("Look.Frame." + chosen), right, 0.34f, Blue, () =>
                    {
                        var next = p.Choices[(Array.IndexOf(p.Choices, chosen) + 1) % p.Choices.Length];
                        _work.Put(p.Key, next == p.Choices[0] ? null : next);
                        Looks.Try(_work);
                    }));
                    list.Add(row);
                    break;
                default:
                    bool flag = _work.Flag(p.Key);
                    row.Add(Btn(Tr(flag ? "Look.On" : "Look.Off"), 1.05f, 0.34f, flag ? Green : Dim, () => { _work.Put(p.Key, flag ? null : "1"); Looks.Try(_work); }));
                    list.Add(row);
                    break;
            }
        }
        page.Add(new ScrollView(new Vector2(W, H - viewH - BarH - Pad * 2f), new Stack(true, new Spacer(0.1f, 0.01f), list) { Gap = 0f, Align = Align.Start }) { Tag = "lookedit" });
        float bw = (Inner - 0.1f) / 2f;
        page.Add(new Stack(true, Btn(Tr("Look.SaveUse"), bw, BarH, Green, SaveWork), Btn(Tr("Look.Cancel"), bw, BarH, Dim, () =>
        {
            TextField.Blur();
            _work = _old = null;
            Looks.Try(null);
        })) { Gap = 0.1f });
        return page;
    }

    private static Widget ImageView()
    {
        const int cols = 4;
        const float cell = (ListW - 0.3f) / cols;
        var files = LookImages.Files();
        var page = new Stack(false) { Gap = Pad, Width = W, Align = Align.Start };
        page.Add(new Label(Tr(files.Length == 0 ? "Look.NoImages" : "Look.PickImage"), 1.2f) { Color = SubText, Width = Inner, MaxLines = 2, MinFontSize = 0.7f });
        var list = new Stack(false) { Gap = 0.08f, Width = ListW, Align = Align.Start };
        for (int i = 0; i < files.Length; i += cols)
        {
            var row = new Stack(true) { Gap = 0.08f };
            foreach (var name in files.Skip(i).Take(cols))
            {
                var file = name;
                var sprite = LookImages.Whole(file);
                Widget face = new Label(sprite ? file : Tr("Look.BadImage"), 0.9f) { Width = cell - 0.1f, NoWrap = true, MinFontSize = 0.5f, TextAlign = TextAlignmentOptions.Center };
                if (sprite)
                {
                    var b = sprite.bounds.size;
                    float k = Mathf.Min((cell - 0.16f) / b.x, 0.62f / b.y);
                    face = new Stack(false, new Box(null) { Raw = true, Skin = sprite, Color = Color.white, Size = new Vector2(b.x * k, b.y * k) }, face) { Gap = 0.04f };
                }
                row.Add(new Button(face, () => Act(() =>
                {
                    if (!sprite) return;
                    _work.Put(_imageFor, file);
                    _imageFor = "";
                    Looks.Try(_work);
                }))
                { Size = new Vector2(cell, 0.95f), Padding = new Vector2(0.05f, 0.03f), Color = _work.Text(_imageFor) == file ? TabColor : Dim, Fill = Color.black });
            }
            list.Add(row);
        }
        page.Add(new ScrollView(new Vector2(W, H - 0.4f - BarH - Pad * 2f), new Stack(true, new Spacer(0.1f, 0.01f), list) { Gap = 0f, Align = Align.Start }) { Tag = "lookimages" });
        float bw = (Inner - 0.2f) / 3f;
        page.Add(new Stack(true,
            Btn(Tr("Look.OpenFolder"), bw, BarH, Green, () => LookImages.OpenFolder()),
            Btn(Tr("Look.ReloadImages"), bw, BarH, Blue, () => { LookImages.Reload(); Looks.Try(_work); }),
            Btn(Tr("Look.Back"), bw, BarH, Dim, () => _imageFor = "")) { Gap = 0.1f });
        return page;
    }

    internal static void SaveNow()
    {
        if (_work != null) SaveWork();
    }

    private static Widget Bar(string key, float value, Action<float> put) => new Stack(true,
        new Label(Tr(key), 1.15f) { Color = SubText, Width = 1.75f, NoWrap = true, TextAlign = TextAlignmentOptions.Right, MinFontSize = 0.7f },
        new Slider(3.4f, value, v =>
        {
            if (_work == null || _picked.Length == 0 || Mathf.Abs(v - value) < 0.002f) return v;
            value = v;
            put(v);
            var c = Color.HSVToRGB(Mathf.Min(_h, 0.999f), _s, _v);
            _work.Put(_picked, Looks.Hex(c));
            Paint(c);
            _changed = true;
            return v;
        }) { Color = TabColor }) { Gap = 0.1f };

    private static void Paint(Color c)
    {
        if (_swatch?.FillRenderer) _swatch.FillRenderer.color = c;
        _hex?.SetText(Looks.Hex(c));
    }

    private static void SaveWork()
    {
        TextField.Blur();
        var d = _work;
        d.Name = Looks.FreeName(d.Kind, d.Name, _old);
        _changed = false;
        if (_old != null) Looks.Replace(_old, d);
        else if (!Looks.Keep(d)) { _status = string.Format(Tr("Look.Full"), Looks.MineMax); _work = null; Looks.Try(null); return; }
        _work = _old = null;
        Looks.Use(d);
        _status = string.Format(Tr("Look.Saved"), d.Name);
        Logger.Info($"デザインを保存: {d.Code}", "Looks");
        Applied();
    }

    private static void Paste()
    {
        if (Looks.Parse(GameApiCompat.ReadClipboard()) is not { } d) { _status = Tr("Look.BadCode"); return; }
        d.Name = Looks.FreeName(d.Kind, d.Name);
        if (!Looks.Keep(d)) { _status = string.Format(Tr("Look.Full"), Looks.MineMax); return; }
        _kind = d.Kind;
        _status = string.Format(Tr("Look.Pasted"), d.Name);
    }

    private static void Applied()
    {
        if (_kind == LookKind.Ui) GameSettingMenuPatch.Restyle();
    }

    private static Button Btn(string text, float w, float h, Color c, Action act, Color? fill = null) =>
        new(new Label(text, 1.3f) { Width = w - 0.12f, MinFontSize = 0.7f, NoWrap = true, TextAlign = TextAlignmentOptions.Center }, () => Act(act))
        {
            Size = new Vector2(w, h),
            Padding = new Vector2(0.05f, 0.02f),
            Color = c,
            Fill = fill ?? PageLook.Fill(c),
        };

    private static void Act(Action act)
    {
        try { act(); }
        catch (Exception e) { Logger.Exception(e, "LookPage"); }
        Refresh();
    }

    private static string Tr(string key) => Translator.GetString(key);
}
