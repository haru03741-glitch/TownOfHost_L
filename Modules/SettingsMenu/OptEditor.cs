using TownOfHostL.Roles.Core;
// Based on https://github.com/haru03741-glitch/More-Roles-Plus src/Options/OptEditor.cs (GPL-3.0),
// which is based on https://github.com/Dolly1016/Nebula-Public NebulaPluginNova/Configuration/ConfigurationVariations.cs (GPL-3.0)
using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;

namespace TownOfHostL.SettingsUI;

internal sealed class OptEditor
{
    public static readonly Color OnColor = new(0.35f, 1f, 0.45f, 1f);
    public static readonly Color OffColor = new(1f, 0.38f, 0.38f, 1f);
    public static readonly Color Dim = new(0.45f, 0.45f, 0.48f, 1f);
    public static readonly Color ChangedColor = new(1f, 0.72f, 0.3f, 1f);
    public const float NameW = 2.72f, ValueW = 1.25f, FontSize = 1.7f, StepW = 0.42f, RowH = 0.4f, ResetW = 0.6f;
    private const float RepeatSeconds = 0.08f;
    private const int ShiftStep = 5, FastFrom = 60;

    private readonly List<(MenuOpt opt, Label name, Label value, CheckFace check, Button minus, Button plus, Button reset)> _rows = new();

    internal static readonly string ChangedMark = $"<size=60%> <color=#{TownOfHostL.Platform.HtmlColor.ToRgb(ChangeDot.Color)}>●</color></size>";

    private static string NameText(MenuOpt opt, string label = null) => (label ?? opt.Label) + (opt.Changed ? ChangedMark : "");
    private readonly Dictionary<Label, string> _labels = new();
    private readonly List<MenuOpt> _watched = new();
    private bool[] _shown;
    private readonly Action _onShownChanged;
    private readonly Action<MenuOpt> _onChanged;

    private readonly Func<bool> _canEdit;

    internal static int Busy;

    public OptEditor(Action onShownChanged, Action<MenuOpt> onChanged = null, Func<bool> canEdit = null)
    {
        _onShownChanged = onShownChanged;
        _onChanged = onChanged;
        _canEdit = canEdit;
    }

    public void Watch(IEnumerable<MenuOpt> opts)
    {
        _watched.Clear();
        _watched.AddRange(opts);
        _shown = new bool[_watched.Count];
        for (int i = 0; i < _watched.Count; i++) _shown[i] = _watched[i].Shown;
    }

    public void Clear()
    {
        _rows.Clear();
        _labels.Clear();
    }

    public static void Step(MenuOpt opt, int delta)
    {
        bool shift = !opt.IsToggle && (Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift));
        bool fine = Input.GetKey(KeyCode.LeftControl) || Input.GetKey(KeyCode.RightControl);
        bool fast = shift || HoldPress.Fast && opt.Count / opt.Stride > FastFrom;
        Busy++;
        try
        {
            if (opt.Step(fast ? delta * ShiftStep : delta, shift || HoldPress.Repeating, fine)) AfterStep(opt);
        }
        finally { Busy--; }
    }

    public static void AfterStep(MenuOpt opt)
    {
        SettingsPages.AfterEdited(opt);
        SettingsPages.RefreshMarks();
    }

    private const float ShrinkLimit = 0.78f;
    public const float NarrowFont = 1.35f, NarrowStepW = 0.3f, NarrowValueW = 0.74f, NarrowRowH = 0.34f;

    private const float CheckSize = 0.3f, NarrowCheckW = 0.52f;

    private CheckFace AddCheck(Stack row, MenuOpt opt, bool editable, Vector2 hit, Align align)
    {
        bool on = opt.Index != 0;
        if (editable)
        {
            var box = new CheckBox(hit, CheckSize, on, () => Changed(opt, 1), align);
            row.Add(box);
            return box.Face;
        }
        var face = new CheckFace(CheckSize, on, CheckFace.DimFrame);
        float room = hit.x - CheckSize;
        if (align == Align.Center) row.Add(new Spacer(room / 2f - row.Gap, 0.1f)).Add(face).Add(new Spacer(room / 2f - row.Gap, 0.1f));
        else row.Add(new Spacer(room - row.Gap, 0.1f)).Add(face);
        return face;
    }

    public Widget NarrowRow(MenuOpt opt, bool editable, float width, float indent = 0f, Color? nameColor = null, bool help = true)
    {
        opt.Sync();
        editable &= !opt.Fixed;
        var info = help ? InfoButton(opt) : null;
        const float gap = 0.06f;
        float controls = opt.IsToggle ? NarrowCheckW : NarrowStepW * 2f + NarrowValueW + gap * 2f;
        bool choose = editable && opt.IsToggle && opt.Item?.PickToggles != null && opt.Index != 0;
        if (choose) controls += ChooseW + gap;
        float infoW = info != null ? InfoW + gap : 0f;
        float nameW = width - indent - controls - gap - infoW;
        float need = Label.Measure(opt.Label, NarrowFont, true);
        bool twoLines = need * ShrinkLimit > nameW;
        if (twoLines) nameW = width - indent - infoW;
        var name = new Label(NameText(opt), NarrowFont) { Width = nameW, NoWrap = !twoLines, Bold = true, Color = nameColor ?? Color.white, MinFontSize = twoLines ? 0f : NarrowFont * ShrinkLimit };
        SettingDemo.Register(opt, name, width - indent, twoLines ? NarrowRowH + 0.03f : 0f);
        var head = new Stack(true) { Gap = gap, Align = Align.Start };
        if (indent > 0f) head.Add(new Spacer(indent - gap, 0.1f));
        head.Add(name);
        if (info != null) head.Add(info);
        Widget row = head;
        var ctl = head;
        if (twoLines)
        {
            ctl = new Stack(true) { Gap = gap, Align = Align.Start };
            ctl.Add(new Spacer(width - controls - gap, 0.1f));
            row = new Stack(false, head, ctl) { Gap = 0.03f, Width = width, Align = Align.Start };
        }

        if (opt.IsToggle)
        {
            if (choose) ctl.Add(ChooseButton(opt, ChooseW, NarrowRowH, NarrowFont * 0.85f));
            _rows.Add((opt, name, null, AddCheck(ctl, opt, editable, new Vector2(NarrowCheckW, NarrowRowH), Align.End), null, null, null));
            return row;
        }

        var val = new Label(opt.Display(), NarrowFont) { Width = editable ? NarrowValueW : controls, TextAlign = TextAlignmentOptions.Center, Bold = true, Color = Color.white, MaxLines = 2, MinFontSize = 0.9f };
        if (editable) Typable(opt, val, NarrowRowH);
        if (!editable)
        {
            ctl.Add(val);
            _rows.Add((opt, name, val, null, null, null, null));
            return row;
        }
        if (opt.Item is FilterOptionItem)
        {
            val.Width = controls - 0.12f;
            ctl.Add(PickButton(opt, val, controls, NarrowRowH));
            _rows.Add((opt, name, val, null, null, null, null));
            return row;
        }
        if (opt.Commands != null)
        {
            ctl.Add(CommandButton(opt, val, controls, NarrowRowH));
            _rows.Add((opt, name, val, null, null, null, null));
            return row;
        }
        if (RolePickMenu.HasChoices(opt))
        {
            ctl.Add(ChoiceButton(opt, val, controls, NarrowRowH));
            _rows.Add((opt, name, val, null, null, null, null));
            return row;
        }
        var minus = new Button("-", () => Changed(opt, -1), NarrowFont) { Size = new Vector2(NarrowStepW, NarrowRowH), Repeat = RepeatSeconds };
        var plus = new Button("+", () => Changed(opt, 1), NarrowFont) { Size = new Vector2(NarrowStepW, NarrowRowH), Repeat = RepeatSeconds };
        ctl.Add(minus).Add(val).Add(plus);
        _rows.Add((opt, name, val, null, minus, plus, null));
        return row;
    }

    private const float RowW = NameW + 0.2f + StepW * 2f + ValueW + ResetW + 0.08f * 5f;

    public Widget Row(MenuOpt opt, bool editable, float indent = 0f, Color? nameColor = null, float width = 0f, string label = null)
    {
        opt.Sync();
        editable &= !opt.Fixed;
        var info = InfoButton(opt);
        float nameW = NameW - indent - (info != null ? InfoW + 0.08f : 0f);
        if (width > 0f) nameW -= RowW - width + (indent > 0f ? 0.08f : 0f);
        var name = new Label(NameText(opt, label), FontSize) { Width = nameW, Bold = true, Color = nameColor ?? Color.white };
        if (label != null) _labels[name] = label;
        SettingDemo.Register(opt, name, (width > 0f ? width : RowW) - indent);
        var colon = new Label(":", FontSize) { Width = 0.2f, TextAlign = TextAlignmentOptions.Center };
        var row = new Stack(true) { Gap = 0.08f, Align = Align.Start };
        if (indent > 0f) row.Add(new Spacer(indent, 0.1f));
        row.Add(name);
        if (info != null) row.Add(info);
        row.Add(colon);

        if (opt.IsToggle)
        {
            if (editable) row.Add(new Spacer(StepW, 0.1f));
            var check = AddCheck(row, opt, editable, new Vector2(ValueW, RowH), Align.Center);
            Button treset = null;
            if (editable && opt.Item?.PickToggles != null && opt.Index != 0)
                row.Add(ChooseButton(opt, StepW + 0.08f + ResetW, RowH - 0.04f, FontSize * 0.8f));
            else
            {
                treset = editable ? ResetButton(opt) : null;
                if (treset != null) row.Add(new Spacer(StepW, 0.1f)).Add(treset);
            }
            _rows.Add((opt, name, null, check, null, null, treset));
            return row;
        }

        var val = new Label(opt.Display(), FontSize) { Width = ValueW, TextAlign = TextAlignmentOptions.Center, Bold = true, Color = Color.white, MaxLines = 2, MinFontSize = 0.9f };
        if (editable) Typable(opt, val, RowH);
        if (!editable)
        {
            row.Add(val);
            _rows.Add((opt, name, val, null, null, null, null));
            return row;
        }
        if (opt.Item is FilterOptionItem)
        {
            float pw = StepW * 2f + ValueW + 0.16f;
            val.Width = pw - 0.12f;
            row.Add(PickButton(opt, val, pw, RowH - 0.04f));
            var preset = ResetButton(opt);
            if (preset != null) row.Add(preset);
            _rows.Add((opt, name, val, null, null, null, preset));
            return row;
        }
        if (opt.Commands != null)
        {
            row.Add(CommandButton(opt, val, StepW * 2f + ValueW + 0.16f, RowH - 0.04f));
            _rows.Add((opt, name, val, null, null, null, null));
            return row;
        }
        var minus = new Button("-", () => Changed(opt, -1), FontSize) { Size = new Vector2(StepW, RowH - 0.04f), Repeat = RepeatSeconds };
        var plus = new Button("+", () => Changed(opt, 1), FontSize) { Size = new Vector2(StepW, RowH - 0.04f), Repeat = RepeatSeconds };
        row.Add(minus).Add(ChoiceButton(opt, val, ValueW, RowH - 0.04f)).Add(plus);
        var reset = ResetButton(opt);
        if (reset != null) row.Add(reset);
        _rows.Add((opt, name, val, null, minus, plus, reset));
        return row;
    }

    // 画面パックの行。大きさと並びは TOH-K の設定画面の行と同じ (画面の 1 = 本編の座標の 1)
    // sub = 役職の行の名前の下に小さく出す物 (入っているパックと出どころ)・open = 名前を押した時・side = 「?」の左に置く小さなボタン
    public Widget StyleRow(RowLook look, MenuOpt opt, bool editable, float pitch, int depth, string label = null, Color? color = null,
        Widget sub = null, Action open = null, Button side = null, Picture mark = null)
    {
        opt.Sync();
        editable &= !opt.Fixed;
        var c = color ?? opt.NameColor;
        bool own = color != null;
        float shrink = look.Slab ? 1f : RowLook.Shrink[Math.Min(depth, RowLook.Shrink.Length - 1)];
        float plateW = look.PlateW * shrink, plateX = look.PlateX + (look.Slab ? 0f : (look.PlateW - plateW) / 2f);
        string plain = (label ?? opt.PlainLabel).RemoveHtmlTags();
        var info = InfoButton(opt);
        const float sq = RowLook.Square, gap = 0.03f;
        float used = 0.05f + (info != null ? sq + gap : 0f) + (side != null ? sq + gap : 0f) + (mark != null ? mark.Size.x + gap : 0f);
        var ink = look.Name(depth, c, own);
        var name = new Label(plain + (opt.Changed ? ChangedMark : ""), (plain.Length >= 30 && sub == null ? 1.05f : sub != null ? 1.7f : own || depth == 0 ? 1.65f : 1.5f) * look.Font)
        {
            Width = plateW - used - 0.1f, Bold = !look.Slab, NoWrap = sub != null || plain.Length < 30, MinFontSize = 0.85f,
            Color = ink, Plain = ink.r * 0.3f + ink.g * 0.59f + ink.b * 0.11f < 0.5f, TextAlign = look.Slab ? TextAlignmentOptions.Right : TextAlignmentOptions.Left,
        };
        _labels[name] = plain;
        SettingDemo.Register(opt, name, RowLook.W - 0.3f);
        Widget text = sub == null ? name : new Stack(false, name, sub) { Gap = 0f, Width = name.Width };
        if (sub != null) { name.Align = Align.Start; sub.Align = Align.Start; }
        var face = new Stack(true, text) { Gap = gap, Align = Align.Start };
        if (side != null) face.Add(side);
        if (info != null)
        {
            info.Size = new Vector2(sq, sq);
            info.Radius = 0.03f;
            info.Color = Color.white;
            info.Fill = Color.white;
            if (info.Content is Label q) { q.Color = Color.black; q.Bold = true; q.Plain = true; q.FontSize = 1.8f; }
            face.Add(info);
        }
        if (mark != null) face.Add(mark);
        var plate = look.Plate(depth, c, own);
        Box bar = open != null
            ? new Button(face, open) { Hover = Color.Lerp(plate, Color.white, 0.35f) }
            : new Box(face);
        float barH = sub != null ? RowLook.WideH : RowLook.H;
        bar.Size = new Vector2(plateW, look.Slab ? pitch + 0.01f : barH);
        bar.Padding = new Vector2(0.06f, 0f);
        bar.Color = plate;
        bar.Fill = plate;
        bar.Radius = look.Slab ? 0.02f : 0.08f;

        float top = pitch - RowLook.Pitch;
        var row = new Layers(RowLook.W, pitch);
        row.Add(bar, plateX, look.Slab ? 0f : top + (RowLook.Pitch - barH) / 2f);
        void Put(Widget w, float x, float h) => row.Add(w, x, top + (RowLook.Pitch - h) / 2f);

        var val = new Label(opt.Display(), 1.65f) { Width = look.ValueW - 0.12f, TextAlign = TextAlignmentOptions.Center, Bold = true, NoWrap = true, MinFontSize = 0.7f };
        bool picks = editable && opt.Item is FilterOptionItem, toggles = editable && opt.Item?.PickToggles != null && opt.Index != 0;
        if (editable && !picks) Typable(opt, val, RowLook.H);
        Put(new Box(editable && opt.Commands != null ? CommandButton(opt, val, look.ValueW - 0.02f, RowLook.ValueH - 0.02f, true) : ChoiceButton(opt, val, look.ValueW - 0.02f, RowLook.ValueH - 0.02f, editable, true)) { Size = new Vector2(look.ValueW, RowLook.ValueH), Padding = new Vector2(0.01f, 0.01f), Color = Color.white, Fill = Color.black, Radius = 0.045f }, look.ValueX, RowLook.ValueH);
        if (!editable)
        {
            _rows.Add((opt, name, val, null, null, null, null));
            return row;
        }
        const string pick = "<rotate=-20>ρ</rotate>";
        if (opt.Commands != null)
        {
            Put(StyleSquare(pick, () => OpenCommands(opt)), look.PlusX, sq);
            _rows.Add((opt, name, val, null, null, null, null));
            return row;
        }
        float repeat = opt.IsToggle ? 0f : RepeatSeconds;
        var minus = StyleSquare(picks ? "←" : "-", picks ? () => Picked(opt, 0) : () => Changed(opt, -1), picks ? 0f : repeat);
        var plus = picks ? StyleSquare(pick, () => { if (_canEdit == null || _canEdit()) RolePickMenu.Open(opt, Picked); })
            : toggles ? StyleSquare(pick, () => { if (_canEdit == null || _canEdit()) RolePickMenu.OpenToggles(opt, Picked); })
            : StyleSquare("+", () => Changed(opt, 1), repeat);
        Put(minus, look.MinusX, sq);
        Put(plus, look.PlusX, sq);
        bool marks = !picks && !toggles;
        _rows.Add((opt, name, val, null, marks ? minus : null, marks ? plus : null, null));
        return row;
    }

    public static Button StyleSquare(string text, Action act, float repeat = 0f) =>
        new(new Label(text, 1.8f) { Bold = true, Plain = true, Color = Color.black, TextAlign = TextAlignmentOptions.Center }, act)
        { Size = new Vector2(RowLook.Square, RowLook.Square), Padding = Vector2.zero, Color = Color.white, Fill = Color.white, Repeat = repeat, Radius = 0.03f };

    private const float InfoW = 0.3f;

    private static readonly Color PickColor = new(0.55f, 0.8f, 1f, 1f);

    private Button PickButton(MenuOpt opt, Label val, float w, float h)
    {
        Button b = null;
        b = new Button(val, () =>
        {
            if (_canEdit != null && !_canEdit()) return;
            RolePickMenu.Open(opt, Picked);
        })
        { Size = new Vector2(w, h), Padding = new Vector2(0.06f, 0.02f), Color = PickColor };
        return b;
    }

    private void OpenCommands(MenuOpt opt)
    {
        if (_canEdit != null && !_canEdit()) return;
        CommandPickMenu.Open(opt, Picked);
    }

    private Button CommandButton(MenuOpt opt, Label val, float w, float h, bool bare = false)
    {
        val.Width = w - 0.1f;
        val.NoWrap = true;
        val.MinFontSize = 0.6f;
        return new Button(val, () => OpenCommands(opt))
        { Size = new Vector2(w, h), Padding = new Vector2(0.04f, 0.01f), Color = bare ? Color.black : PickColor, Fill = bare ? Color.black : new Color(0.05f, 0.05f, 0.07f, 1f) };
    }

    private Widget ChoiceButton(MenuOpt opt, Label val, float w, float h, bool editable = true, bool bare = false)
    {
        if (!editable || !RolePickMenu.HasChoices(opt)) return val;
        val.Width = w - 0.1f;
        val.NoWrap = true;
        val.MinFontSize = 0.6f;
        return new Button(val, () =>
        {
            if (_canEdit != null && !_canEdit()) return;
            RolePickMenu.OpenChoices(opt, Picked);
        })
        { Size = new Vector2(w, h), Padding = new Vector2(0.04f, 0.01f), Color = bare ? Color.black : PickColor, Fill = bare ? Color.black : new Color(0.05f, 0.05f, 0.07f, 1f) };
    }

    private const float ChooseW = 0.75f;

    private Button ChooseButton(MenuOpt opt, float w, float h, float font)
        => new(new Label(Translator.GetString("RolePick.Choose"), font) { Bold = true, Width = w - 0.1f, NoWrap = true, MinFontSize = 0.6f, TextAlign = TextAlignmentOptions.Center, Color = Color.white }, () =>
        {
            if (_canEdit != null && !_canEdit()) return;
            RolePickMenu.OpenToggles(opt, Picked);
        })
        { Size = new Vector2(w, h), Padding = new Vector2(0.05f, 0.02f), Color = PickColor };

    private void Picked(MenuOpt opt, int index)
    {
        if (_canEdit != null && !_canEdit()) return;
        int before = opt.Index;
        Busy++;
        try
        {
            if (!opt.Restore(index)) return;
            AfterStep(opt);
        }
        finally { Busy--; }
        OptHistory.Push(opt, before);
        Edited(opt);
    }

    public const float PlatePad = 0.08f;
    private static readonly Color PlateColor = new(0.16f, 0.17f, 0.2f, 1f), StripeColor = new(0.23f, 0.24f, 0.28f, 1f);

    public static Widget Plated(Widget row, float width, int k)
    {
        row.Align = Align.Start;
        return new Plate(row) { Width = width, Padding = new Vector2(PlatePad, 0.025f), Align = Align.Start, Color = k % 2 == 1 ? StripeColor : PlateColor };
    }

    private void Typable(MenuOpt opt, Label val, float h)
    {
        if (!opt.Numeric) return;
        val.HitHeight = h;
        val.OnDoubleClick = l => BeginInput(opt, l, h);
    }

    private sealed class Typing
    {
        public OptEditor Editor;
        public MenuOpt Opt;
        public Label Label;
        public TextField Field;
        public GameObject Go;
        public readonly List<int> Slots = new();
    }

    private static Typing _typing;

    private void BeginInput(MenuOpt opt, Label label, float h)
    {
        if (_canEdit != null && !_canEdit()) return;
        var t = label.Built;
        if (!t) return;
        EndInput(false);
        var e = new Typing { Editor = this, Opt = opt, Label = label };
        var ctx = new BuildCtx(e.Slots, t.gameObject.layer) { ClickMask = label.ClickMask };
        float w = Math.Max(t.rectTransform.sizeDelta.x, 0.6f);
        var field = new TextField(new Vector2(w, h - 0.02f), opt.InputText()) { FontSize = label.FontSize, MaxLength = 16, Selected = true };
        var go = field.Build(t.transform.parent, ctx, w, out _);
        go.transform.localPosition = t.transform.localPosition + new Vector3(0f, 0f, -0.05f);
        UiScreen.Order(go.transform, t.sortingOrder + 1);
        if (label.ClickMask) ScrollView.Masked(go.transform);
        e.Field = field;
        e.Go = go;
        _typing = e;
        t.gameObject.SetActive(false);
        field.OnSubmit = () => EndInput(true);
        field.OnBlur = () => EndInput(true);
        field.OnCancel = () => EndInput(false);
        field.Focus();
    }

    internal static void EndInput(bool commit)
    {
        var e = _typing;
        if (e == null) return;
        _typing = null;
        e.Field.OnBlur = null;
        if (TextField.Focused == e.Field) TextField.Blur();
        bool alive = e.Go && e.Go.activeInHierarchy;
        UiActions.Release(e.Slots);
        if (e.Go)
        {
            if (PassiveButtonManager.InstanceExists && PassiveButtonManager.Instance.currentOver
                && PassiveButtonManager.Instance.currentOver.transform.IsChildOf(e.Go.transform))
                PassiveButtonManager.Instance.currentOver = null;
            UnityEngine.Object.Destroy(e.Go);
        }
        if (e.Label.Built) e.Label.Built.gameObject.SetActive(true);
        if (commit && alive) e.Editor.Typed(e.Opt, e.Field.Value);
        else e.Editor.Refresh();
    }

    internal static bool IsTyping => _typing != null;

    private void Typed(MenuOpt opt, string input)
    {
        if (_canEdit != null && !_canEdit()) { Refresh(); return; }
        int index = opt.IndexForInput(input);
        int before = opt.Index;
        if (index < 0) { Refresh(); return; }
        Busy++;
        try
        {
            if (!opt.Restore(index)) { Refresh(); return; }
            AfterStep(opt);
        }
        finally { Busy--; }
        OptHistory.Push(opt, before);
        Edited(opt);
    }

    private static readonly bool Touch = OperatingSystem.IsAndroid();

    private static Button InfoButton(MenuOpt opt)
    {
        if (!opt.HasDetail) return null;
        Button b = null;
        b = new Button("?", () =>
        {
            if (!Touch) return;
            var t = b.BackRenderer ? b.BackRenderer.transform : null;
            if (Tooltip.ShownFor(t)) Tooltip.Hide();
            else Tooltip.Show(t, opt.Detail());
            SettingDemo.Tapped(opt);
        }, 1.2f)
        {
            Size = new Vector2(InfoW, InfoW),
            Padding = Vector2.zero,
            Color = InfoColor,
            OnHover = () =>
            {
                _infoHover = (opt, b);
                if (!Touch && b.BackRenderer) Tooltip.Show(b.BackRenderer.transform, opt.Detail());
            },
            OnUnhover = () =>
            {
                if (_infoHover.opt == opt) _infoHover = default;
                if (!Touch) Tooltip.Hide();
            },
        };
        return b;
    }

    private static (MenuOpt opt, Button button) _infoHover;

    internal static void Tick()
    {
        var (opt, b) = _infoHover;
        if (opt == null || !Input.GetMouseButtonDown(1)) return;
        if (b == null || !b.BackRenderer || !b.BackRenderer.gameObject.activeInHierarchy) { _infoHover = default; return; }
        if (opt.Item == null || !RoleIds.TryParse(opt.Item.Name, true, out TownOfHostL.Roles.Core.CustomRoles role) || !RoleIds.Exists(role))
        {
            var detail = opt.Detail();
            if (!string.IsNullOrEmpty(detail)) TownOfHostL.Modules.HostNote.PostSystem(Translator.GetString("SettingDetail.ChatTitle"), detail);
            return;
        }
        Modules.RoleShare.Post(role);
    }

    private static readonly Color InfoColor = new(0.55f, 0.8f, 1f, 1f);

    private Button ResetButton(MenuOpt opt) =>
        opt.HasDefault ? new Button(Translator.GetString("SettingsUI.Reset"), () => Reset(opt), 1.15f) { Size = new Vector2(ResetW, RowH - 0.04f), Color = opt.Changed ? ChangedColor : Dim } : null;

    private void Reset(MenuOpt opt)
    {
        if (_canEdit != null && !_canEdit()) return;
        int before = opt.Index;
        Busy++;
        try
        {
            if (!opt.ResetToDefault()) return;
            AfterStep(opt);
        }
        finally { Busy--; }
        OptHistory.Push(opt, before);
        Edited(opt);
    }

    private void Changed(MenuOpt opt, int delta)
    {
        if (_canEdit != null && !_canEdit()) return;
        opt.Sync();
        int before = opt.Index;
        Step(opt, delta);
        if (opt.Index != before) OptHistory.Push(opt, before);
        Edited(opt);
        if (opt.Item?.PickToggles != null && before == 0 && opt.Index != 0) RolePickMenu.OpenToggles(opt, Picked);
    }

    private void Edited(MenuOpt opt)
    {
        _onChanged?.Invoke(opt);
        SettingDemo.Edited(opt);
        if (ShownChanged() && _onShownChanged != null)
        {
            HoldPress.Later(_onShownChanged);
            if (!HoldPress.Down) return;
        }
        Refresh();
    }

    internal bool ShownChanged()
    {
        if (_shown == null) return false;
        bool changed = false;
        for (int i = 0; i < _watched.Count; i++)
        {
            bool s = _watched[i].Shown;
            if (s != _shown[i]) changed = true;
            _shown[i] = s;
        }
        return changed;
    }

    public int RowCount => _rows.Count;

    public void Refresh() => Refresh(0);

    public void Refresh(int from)
    {
        for (int i = from; i < _rows.Count; i++)
        {
            var (opt, name, value, check, minus, plus, reset) = _rows[i];
            opt.Sync();
            bool changed = opt.Changed;
            reset?.SetColor(changed ? ChangedColor : Dim);
            var nt = name.Built;
            string ns = NameText(opt, _labels.TryGetValue(name, out var lb) ? opt.Item?.funcOptionName != null ? opt.PlainLabel : lb : null);
            if (nt && ns != name.Content) { name.Content = ns; nt.text = ns; }
            if (check != null)
            {
                check.Set(opt.Index != 0, true);
                continue;
            }
            value.SetText(opt.Display());
            minus?.SetColor(opt.Count > 1 ? Color.white : Dim);
            plus?.SetColor(opt.Count > 1 ? Color.white : Dim);
        }
    }
}

internal static class OptHistory
{
    private const int Max = 50;
    private static readonly List<List<(MenuOpt opt, int index)>> Steps = new();
    private static List<(MenuOpt opt, int index)> _group;

    public static bool Any => Steps.Count > 0;

    public static void Clear()
    {
        Steps.Clear();
        _group = null;
        _lastAt = -100f;
    }

    public static void Push(MenuOpt opt, int before)
    {
        if (_group != null) { _group.Add((opt, before)); return; }
        float now = Time.unscaledTime;
        bool same = Steps.Count > 0 && Steps[^1].Count == 1 && Steps[^1][0].opt == opt && now - _lastAt < MergeSeconds;
        _lastAt = now;
        if (same) return;
        Add(new List<(MenuOpt, int)> { (opt, before) });
    }

    private const float MergeSeconds = 0.6f;
    private static float _lastAt = -100f;

    public static void BeginGroup() => _group = new List<(MenuOpt, int)>();

    public static void EndGroup()
    {
        var g = _group;
        _group = null;
        if (g != null && g.Count > 0) Add(g);
    }

    private static void Add(List<(MenuOpt, int)> step)
    {
        if (Steps.Count >= Max) Steps.RemoveAt(0);
        Steps.Add(step);
    }

    public static List<MenuOpt> Undo()
    {
        var done = new List<MenuOpt>();
        if (Steps.Count == 0) return done;
        var step = Steps[^1];
        Steps.RemoveAt(Steps.Count - 1);
        _lastAt = -100f;
        for (int i = step.Count - 1; i >= 0; i--)
        {
            var (opt, index) = step[i];
            if (opt.Restore(index)) OptEditor.AfterStep(opt);
            done.Add(opt);
        }
        return done;
    }
}
