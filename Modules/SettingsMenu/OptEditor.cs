// Based on https://github.com/haru03741-glitch/More-Roles-Plus src/Options/OptEditor.cs (GPL-3.0),
// which is based on https://github.com/Dolly1016/Nebula-Public NebulaPluginNova/Configuration/ConfigurationVariations.cs (GPL-3.0)
using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;

namespace TownOfHostL.SettingsUI;

// 設定項目 1 つの編集の行 (「名前 : 値」と -/+、ON/OFF は押すと切り替わるチェックボックス)。
// 値は MenuOpt の 1 か所だけ。値を変えた時は字と縁の色だけ書き換え、行を作り直さない。
// 出る行が変わった時だけ onShownChanged を呼ぶ。
internal sealed class OptEditor
{
    public static readonly Color OnColor = new(0.35f, 1f, 0.45f, 1f);
    public static readonly Color OffColor = new(1f, 0.38f, 0.38f, 1f);
    public static readonly Color Dim = new(0.45f, 0.45f, 0.48f, 1f);
    public static readonly Color ChangedColor = new(1f, 0.72f, 0.3f, 1f);
    public const float NameW = 2.72f, ValueW = 1.25f, FontSize = 1.7f, StepW = 0.42f, RowH = 0.4f, ResetW = 0.6f;
    // ± を押し続けた時に 1 つ進める間隔 (秒)
    private const float RepeatSeconds = 0.12f;
    private const int ShiftStep = 5;

    private readonly List<(MenuOpt opt, Label name, Label value, CheckFace check, Button minus, Button plus, Button reset)> _rows = new();

    // 項目の名前の右の小さい点 (初期値から変えた項目・値の字は白のまま)
    internal static readonly string ChangedMark = $"<size=60%> <color=#{TownOfHostL.Platform.HtmlColor.ToRgb(ChangeDot.Color)}>●</color></size>";

    private static string NameText(MenuOpt opt, string label = null) => (label ?? opt.Label) + (opt.Changed ? ChangedMark : "");
    // 名前の字を差し替えた行 (検索で当たった所に色を付けた名前)。名前の部品 → 字
    private readonly Dictionary<Label, string> _labels = new();
    private readonly List<MenuOpt> _watched = new();
    private bool[] _shown;
    private readonly Action _onShownChanged;
    private readonly Action<MenuOpt> _onChanged;

    // canEdit = 押した時に、まだ値を変えてよいか (開いた後に試合が始まった時など)
    private readonly Func<bool> _canEdit;

    // 値を書き換えている間は 0 でない。その間に外から来る「値が変わった」の通知では、頁を作り直さない
    // (押したボタンごと頁を作り直すと、この編集の後始末が消えた行を触るため。作り直しは編集の後始末が 1 回だけ行う)
    internal static int Busy;

    public OptEditor(Action onShownChanged, Action<MenuOpt> onChanged = null, Func<bool> canEdit = null)
    {
        _onShownChanged = onShownChanged;
        _onChanged = onChanged;
        _canEdit = canEdit;
    }

    // 出る行が変わったかを見張る項目 (並べる候補を全部)。Rows を組む前に渡す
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

    // 値を 1 つ動かす。Shift を押している時は 5 倍幅 (端で止まる)
    public static void Step(MenuOpt opt, int delta)
    {
        bool shift = !opt.IsToggle && (Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift));
        Busy++;
        try
        {
            if (opt.Step(shift ? delta * ShiftStep : delta, shift)) AfterStep(opt);
        }
        finally { Busy--; }
    }

    // 押した以外の道 (既定へ戻す・取り消し) で値を変えた後も同じ後始末
    public static void AfterStep(MenuOpt opt)
    {
        SettingsPages.AfterEdited(opt);
        SettingsPages.RefreshMarks();
    }

    // 狭い欄 (設定画面の右の欄) の行: 字を小さく・「初期値」のボタンは無し (変えた項目は名前の右の点で分かり、戻すのは欄の下のボタン)。
    // 名前が 1 行に入らない時は、名前を上の段 (幅いっぱい)・値を下の段の右に置く
    private const float ShrinkLimit = 0.78f;
    public const float NarrowFont = 1.35f, NarrowStepW = 0.3f, NarrowValueW = 0.74f, NarrowRowH = 0.34f;

    // ON/OFF はチェックボックス。押せる所は箱より広い (狭い行 = 左へ広げて箱は + の列・広い行 = 値の欄いっぱいで箱はその中央)。
    // 編集できない時は、縁の暗い箱だけ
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
        // 少しだけはみ出す名前は字を縮めて 1 行に収め、それでも入らない時だけ 2 段にする
        float need = Label.Measure(opt.Label, NarrowFont, true);
        bool twoLines = need * ShrinkLimit > nameW;
        if (twoLines) nameW = width - indent - infoW;
        var name = new Label(NameText(opt), NarrowFont) { Width = nameW, NoWrap = !twoLines, Bold = true, Color = nameColor ?? Color.white, MinFontSize = twoLines ? 0f : NarrowFont * ShrinkLimit };
        var head = new Stack(true) { Gap = gap, Align = Align.Start };
        if (indent > 0f) head.Add(new Spacer(indent - gap, 0.1f));
        head.Add(name);
        if (info != null) head.Add(info);
        // 値の部品を足す先 (1 行なら名前の右・2 段なら下の段の右寄せ)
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
        var minus = new Button("-", () => Changed(opt, -1), NarrowFont) { Size = new Vector2(NarrowStepW, NarrowRowH), Repeat = RepeatSeconds };
        var plus = new Button("+", () => Changed(opt, 1), NarrowFont) { Size = new Vector2(NarrowStepW, NarrowRowH), Repeat = RepeatSeconds };
        ctl.Add(minus).Add(val).Add(plus);
        _rows.Add((opt, name, val, null, minus, plus, null));
        return row;
    }

    // 行の幅 (字下げ・? のボタン無し)。名前・「:」・- 値 +・「初期値」と、その間の 5 つの隙間
    private const float RowW = NameW + 0.2f + StepW * 2f + ValueW + ResetW + 0.08f * 5f;

    // width = 行に使える幅 (0 = 名前の欄を NameW のまま)。渡した時は名前の欄を縮めて、字下げしても幅に収める
    // label = 名前の字の差し替え (null = opt.Label)
    public Widget Row(MenuOpt opt, bool editable, float indent = 0f, Color? nameColor = null, float width = 0f, string label = null)
    {
        opt.Sync();
        editable &= !opt.Fixed;
        var info = InfoButton(opt);
        float nameW = NameW - indent - (info != null ? InfoW + 0.08f : 0f);
        if (width > 0f) nameW -= RowW - width + (indent > 0f ? 0.08f : 0f);
        var name = new Label(NameText(opt, label), FontSize) { Width = nameW, Bold = true, Color = nameColor ?? Color.white };
        if (label != null) _labels[name] = label;
        var colon = new Label(":", FontSize) { Width = 0.2f, TextAlign = TextAlignmentOptions.Center };
        var row = new Stack(true) { Gap = 0.08f, Align = Align.Start };
        if (indent > 0f) row.Add(new Spacer(indent, 0.1f));
        row.Add(name);
        if (info != null) row.Add(info);
        row.Add(colon);

        if (opt.IsToggle)
        {
            // 箱と「初期値」を、数値の行 (- 値 +) の値と「初期値」と同じ列に置く
            if (editable) row.Add(new Spacer(StepW, 0.1f));
            var check = AddCheck(row, opt, editable, new Vector2(ValueW, RowH), Align.Center);
            Button treset = null;
            // 子を選ぶ画面で選ぶ設定は、ON の間「初期値」の所に「選ぶ」を出す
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
        var minus = new Button("-", () => Changed(opt, -1), FontSize) { Size = new Vector2(StepW, RowH - 0.04f), Repeat = RepeatSeconds };
        var plus = new Button("+", () => Changed(opt, 1), FontSize) { Size = new Vector2(StepW, RowH - 0.04f), Repeat = RepeatSeconds };
        row.Add(minus).Add(val).Add(plus);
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
        Put(new Box(val) { Size = new Vector2(look.ValueW, RowLook.ValueH), Padding = new Vector2(0.06f, 0.02f), Color = Color.white, Fill = Color.black, Radius = 0.045f }, look.ValueX, RowLook.ValueH);
        if (!editable)
        {
            _rows.Add((opt, name, val, null, null, null, null));
            return row;
        }
        // 役職を選ぶ項目は、左で空にして、右で一覧を開く
        const string pick = "<rotate=-20>ρ</rotate>";
        var minus = StyleSquare(picks ? "←" : "-", picks ? () => Picked(opt, 0) : () => Changed(opt, -1), picks ? 0f : RepeatSeconds);
        var plus = picks ? StyleSquare(pick, () => { if (_canEdit == null || _canEdit()) RolePickMenu.Open(opt, Picked); })
            : toggles ? StyleSquare(pick, () => { if (_canEdit == null || _canEdit()) RolePickMenu.OpenToggles(opt, Picked); })
            : StyleSquare("+", () => Changed(opt, 1), RepeatSeconds);
        Put(minus, look.MinusX, sq);
        Put(plus, look.PlusX, sq);
        bool marks = !picks && !toggles;
        _rows.Add((opt, name, val, null, marks ? minus : null, marks ? plus : null, null));
        return row;
    }

    /// <summary>画面パックの白い小さな四角のボタン</summary>
    public static Button StyleSquare(string text, Action act, float repeat = 0f) =>
        new(new Label(text, 1.8f) { Bold = true, Plain = true, Color = Color.black, TextAlign = TextAlignmentOptions.Center }, act)
        { Size = new Vector2(RowLook.Square, RowLook.Square), Padding = Vector2.zero, Color = Color.white, Fill = Color.white, Repeat = repeat, Radius = 0.03f };

    private const float InfoW = 0.3f;

    private static readonly Color PickColor = new(0.55f, 0.8f, 1f, 1f);

    // 役職の一覧を開くボタン (中身は値の字)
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

    private const float ChooseW = 0.75f;

    private Button ChooseButton(MenuOpt opt, float w, float h, float font)
        => new(new Label(Translator.GetString("RolePick.Choose"), font) { Bold = true, Width = w - 0.1f, NoWrap = true, MinFontSize = 0.6f, TextAlign = TextAlignmentOptions.Center, Color = Color.white }, () =>
        {
            if (_canEdit != null && !_canEdit()) return;
            RolePickMenu.OpenToggles(opt, Picked);
        })
        { Size = new Vector2(w, h), Padding = new Vector2(0.05f, 0.02f), Color = PickColor };

    // 一覧で選んだ値を書く (± で変えた時と同じ後始末)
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

    // 行の地: 角の丸い板で包み、1 行おきに少し明るくする (k = 節の中で何行目か)
    public const float PlatePad = 0.08f;
    // 地と縞の明るさ: 板の黒 (15) と地、地と縞の差をそれぞれコントラスト比 1.3 ほどに (淡いと暗い画面で縞が消える)
    private static readonly Color PlateColor = new(0.16f, 0.17f, 0.2f, 1f), StripeColor = new(0.23f, 0.24f, 0.28f, 1f);

    public static Widget Plated(Widget row, float width, int k)
    {
        row.Align = Align.Start;
        return new Plate(row) { Width = width, Padding = new Vector2(PlatePad, 0.025f), Align = Align.Start, Color = k % 2 == 1 ? StripeColor : PlateColor };
    }

    // 数値の値の欄: すばやく 2 回押すと字を打ち込む欄になる (Enter か欄の外を押すと決める・Esc でやめる)。
    // 打った数は範囲の中のいちばん近い、± で選べる値に寄せる (全角・単位付きでもよい)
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
        // スクロール欄の中なら、欄の外へはみ出さないよう行と同じく切り抜く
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

    // 打ち込む欄を閉じる。commit なら打った数を値にする (欄が見えなくなった時はやめる)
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

    // 打ち込み中か (設定画面を閉じる Esc は、欄をやめるだけにする)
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

    // 項目に長い説明がある時だけ、名前の後ろに「?」の箱。PC は当てると・スマホは押すと札が出る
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

    // 今カーソルを当てている「?」の項目 (右クリックで役職の説明をチャットに出すため)
    private static (MenuOpt opt, Button button) _infoHover;

    // 毎フレーム: 役職の「?」に当てている間の右クリック = その役職の説明と今の設定を、システムメッセージで自分にだけ出す
    // (左クリック・当てた時の札はそのまま)
    internal static void Tick()
    {
        var (opt, b) = _infoHover;
        if (opt == null || !Input.GetMouseButtonDown(1)) return;
        // 頁を作り直して「?」が消えた後に残った印では出さない
        if (b == null || !b.BackRenderer || !b.BackRenderer.gameObject.activeInHierarchy) { _infoHover = default; return; }
        if (opt.Item == null || !Enum.TryParse(opt.Item.Name, true, out TownOfHostL.Roles.Core.CustomRoles role) || !Enum.IsDefined(typeof(TownOfHostL.Roles.Core.CustomRoles), role))
        {
            // 役職でない設定: 札と同じ詳しい説明を、チャットに自分にだけ出す (札が消えた後も読み返せるように)
            var detail = opt.Detail();
            if (!string.IsNullOrEmpty(detail)) TownOfHostL.Modules.HostNote.PostSystem(Translator.GetString("SettingDetail.ChatTitle"), detail);
            return;
        }
        // 役職: 役職のカードの「?」と同じく、ホストは部屋の全員へ・ほかは自分にだけ (連打は間をあける)
        Modules.RoleShare.Post(role);
    }

    private static readonly Color InfoColor = new(0.55f, 0.8f, 1f, 1f);

    // 既定へ戻すボタン (既定の時は暗く、押しても何もしない)。既定を持たない項目には付けない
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
        // 子を選ぶ画面で選ぶ設定は、ON にしたらそのまま選ぶ画面を開く
        if (opt.Item?.PickToggles != null && before == 0 && opt.Index != 0) RolePickMenu.OpenToggles(opt, Picked);
    }

    private void Edited(MenuOpt opt)
    {
        _onChanged?.Invoke(opt);
        if (ShownChanged()) { _onShownChanged?.Invoke(); return; }
        Refresh();
    }

    // 出る行が変わったか (外から値が変わった後の比べ直しにも使う)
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

    // 並んでいる行の字を今の値に (外から値を変えた後も)
    public void Refresh()
    {
        foreach (var (opt, name, value, check, minus, plus, reset) in _rows)
        {
            opt.Sync();
            bool changed = opt.Changed;
            reset?.SetColor(changed ? ChangedColor : Dim);
            var nt = name.Built;
            string ns = NameText(opt, _labels.TryGetValue(name, out var lb) ? lb : null);
            if (nt && ns != name.Content) { name.Content = ns; nt.text = ns; }
            if (check != null)
            {
                check.Set(opt.Index != 0, true);
                continue;
            }
            value.SetText(opt.Display());
            // 数値は端で止まるので、それ以上動かない側を暗くする
            minus?.SetColor(opt.WrapsAround || opt.Index > 0 ? Color.white : Dim);
            plus?.SetColor(opt.WrapsAround || opt.Index < opt.Count - 1 ? Color.white : Dim);
        }
    }
}

// 設定の値の取り消しの履歴。複数の頁が同じ項目を編集できるので 1 か所に持つ。
// 1 回の操作 (行の 1 押し・まとめて変える) が 1 段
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

    // 変える前の番号を積む。BeginGroup と EndGroup の間は 1 段にまとめる
    public static void Push(MenuOpt opt, int before)
    {
        if (_group != null) { _group.Add((opt, before)); return; }
        // 同じ項目を続けて動かした分 (± の長押し・連打) は 1 段にまとめ、最初の値へ戻す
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

    // 最後の 1 段を戻す。戻した項目を返す (無ければ空)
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
