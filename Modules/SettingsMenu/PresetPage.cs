// Based on https://github.com/haru03741-glitch/More-Roles-Plus src/Options/PresetPage.cs (GPL-3.0)
using System;
using System.Collections.Generic;
using System.Linq;
using TMPro;
using UnityEngine;
using Object = UnityEngine.Object;

namespace TownOfHostL.SettingsUI;

// 設定画面の「プリセット」の頁。上の 4 つのボタンで中身を切り替える (見せるボタンを、今やりたい事の分だけにする)
//   保存した物: 名前と説明文の欄・保存したプリセットの枠 (今の設定のままの物は金の縁)・今の設定を保存・前の試合と同じ設定に戻す (Modules/SettingRewind)
//   渡す・もらう: 番号 (Modules/SettingShare)・コード・ファイル (他の MOD からも = ForeignImport)
//   おまかせ: 方針・作る・整える・毎試合入れ替え (Modules/AutoPreset)
//   バックアップ: 一覧から選んで戻す・★ で消えないようにする (Modules/PresetBackup)
// 消す・プリセットも戻すは 2 回押した時だけ動く。押すたびに頁を作り直す (スクロールの位置は残す)
internal static class PresetPage
{
    public static readonly Color TabColor = new(0.45f, 0.85f, 0.6f);

    // 頁の置き場 (ほかの頁と同じ)
    private static float H => PageLook.H;
    private const float W = 6.3f;
    private const float NameW = 1.9f, DescW = 4.05f, NameH = 0.42f, Gap = 0.12f, SlotH = 1.3f, BarH = 0.4f;
    private const int Cols = 3;
    private const int MaxNote = 60;   // 枠に出す取り込みの結果の長さ

    private static readonly Color SubText = new(0.78f, 0.8f, 0.86f, 1f);
    private static readonly Color Gold = new(1f, 0.82f, 0.2f, 1f);
    private static readonly Color Dim = new(0.42f, 0.42f, 0.45f, 1f);
    private static readonly Color Blue = new(0.4f, 0.75f, 1f), Green = new(0.45f, 0.9f, 0.55f), Red = new(1f, 0.45f, 0.45f);
    // 枠に置く絵 (左の列のクルーの絵を並び順で回す。同じような名前の並びでも、絵で見分けられるように)
    private static readonly string[] SlotArt = { "Presets", "Game", "ImpostorRoles", "CrewmateRoles", "NeutralRoles", "MadmateRoles", "UnitRoles", "Addons", "ModMainSettings" };

    private static GameObject _root;
    private static UiScreen _screen;
    private static IntPtr _menu;
    private static string _nameText = "";
    private static string _descText = "";
    private static string _armedFile, _wasArmed;   // 「プリセットも戻す」を 1 回押したバックアップ
    private static string _numText = "";   // 友達の番号 (作った時は自分の番号)
    private static string _status = "";
    private static List<string> _names = new();
    private static string _current;   // 今の値と同じプリセット (無ければ null)
    private static int _armed = -1;

    public static bool Built => _root && _screen != null && _screen.Alive;

    public static void Forget()
    {
        _screen?.Clear();
        _screen = null;
        if (_root) Object.Destroy(_root);
        _root = null;
        _menu = IntPtr.Zero;
        _armed = -1;
        _armedFile = null;
        _status = "";
        _nameText = "";
        _descText = "";
        _numText = "";
    }

    public static void Build(GameOptionsMenu m)
    {
        // 同じ画面を出し直しただけなら、中身だけ新しくする (外でプリセットのファイルが増えているかもしれない)
        if (Built && m && _menu == m.Pointer) { Refresh(); return; }
        Forget();
        if (!m || !UiAssets.Box) return;
        // 画面の元の中身 (本編の行の一覧・スクロール) は使わない。コントローラーで閉じるボタンだけ残す
        for (int i = 0; i < m.transform.childCount; i++)
        {
            var c = m.transform.GetChild(i);
            if (c.name != "CloseButton") c.gameObject.SetActive(false);
        }
        _root = Widget.Node("Tohl_presetpage", m.transform, m.gameObject.layer);
        PageLook.Place(_root);
        _root.AddComponent<UnityEngine.Rendering.SortingGroup>().sortingOrder = 5;
        SettingsCover.Add(_root);
        _menu = m.Pointer;
        _screen = new UiScreen(_root.transform) { MaxWidth = W, BaseOrder = 1 };
        TownOfHostL.Modules.PresetBackup.Daily();
        TownOfHostL.Modules.AutoPreset.FetchStats();
        Refresh();
    }

    // 外 (ほかの頁・コマンド・取り消し) で値を変えた後: 金の縁を付け直す
    // (見えていない間は何もしない。出す時に Show が付け直す)
    public static void RefreshFromOutside()
    {
        if (Built && _root.activeInHierarchy) Refresh();
    }

    // 頁を出した時 (別の頁で値を変えていたかもしれない)
    public static void Show()
    {
        if (Built) Refresh();
    }

    private static void Refresh()
    {
        if (!Built) return;
        _names = PresetStore.Names();
        _current = null;
        foreach (var n in _names)
            if (PresetStore.Matches(n)) { _current = n; break; }
        _screen.Set(Page());
    }

    private enum View { Saved, Share, Auto, Backup }
    private static View _view;
    private const float TabH = 0.44f, StatusH = 0.3f, Pad = 0.12f, Inner = W - 0.2f, ListW = Inner - 0.1f;

    private static Widget Page()
    {
        float tw = (Inner - 0.1f * 3) / 4f;
        var tabs = new Stack(true) { Gap = 0.1f };
        foreach (var v in new[] { View.Saved, View.Share, View.Auto, View.Backup }) tabs.Add(TabButton(v, tw));
        var page = new Stack(false, tabs) { Gap = Pad, Width = W, Align = Align.Start };
        float h = H - TabH - Pad;
        string status = _status.Length > 0 ? _status : _view == View.Saved && _names.Count == 0 ? Tr("PresetPage.NoSaved") : "";
        if (status.Length > 0)
        {
            page.Add(new Label(status, 1.5f) { Color = Gold, Width = Inner, MaxLines = 2, MinFontSize = 1f });
            h -= StatusH + Pad;
        }
        // 中身が短い時も、上のタブの位置が動かないように、残りの高さの枠に入れる
        page.Add(new Layers(W, h).Add(_view switch { View.Share => ShareView(h), View.Auto => new ScrollView(new Vector2(W, h), AutoView()) { Tag = "auto" }, View.Backup => BackupView(h), _ => SavedView(h) }, 0f, 0f));
        return page;
    }

    private static Button TabButton(View v, float w)
    {
        bool on = v == _view;
        return new Button(new Label(Tr($"PresetPage.Tab.{v}"), 1.5f) { Bold = true, NoWrap = true, Width = w - 0.14f, MinFontSize = 0.9f, TextAlign = TextAlignmentOptions.Center, Color = on ? TabColor : Color.white },
            () => Act(() => { _view = v; _status = ""; }))
        {
            Size = new Vector2(w, TabH),
            Padding = new Vector2(0.06f, 0.02f),
            Color = on ? TabColor : Dim,
            Fill = on ? Color.Lerp(Color.black, TabColor, 0.25f) : PageLook.Fill(Dim),
        };
    }

    // ---- 保存した物 ----

    private static Widget SavedView(float h)
    {
        var field = new TextField(new Vector2(NameW, NameH), _nameText, Tr("PresetPage.NameHint")) { MaxLength = 30, OnChange = s => _nameText = s ?? "", OnSubmit = () => Click(0), OnCancel = TextField.Blur };
        // 説明文の欄: 保存する時にプリセットへ付く (空なら前の説明文を残す)。読み込んだ時にチャットへ出す (Modules/PresetDescription)
        var desc = new TextField(new Vector2(DescW, NameH), _descText, Tr("PresetPage.DescHint")) { MaxLength = TownOfHostL.Modules.PresetDescription.MaxLength, OnChange = s => _descText = s ?? "", OnSubmit = () => Click(0), OnCancel = TextField.Blur };
        var col = new Stack(false, new Stack(true, field, desc) { Gap = 0.15f }) { Gap = Pad, Width = W, Align = Align.Start };
        h -= NameH + Pad;

        // 前の試合と違う設定にしている時・戻した後だけ出す
        bool restore = TownOfHostL.Modules.SettingRewind.CanRestore, undo = TownOfHostL.Modules.SettingRewind.CanUndo;
        if (restore || undo) h -= BarH + Pad;

        float slotW = (ListW - Gap * (Cols - 1)) / Cols;
        var grid = new Stack(false) { Gap = Gap, Width = ListW, Align = Align.Start };
        Stack row = null;
        for (int i = 0; i <= _names.Count; i++)
        {
            if (i % Cols == 0) { row = new Stack(true) { Gap = Gap, Align = Align.Start }; grid.Add(row); }
            row.Add(i < _names.Count ? Slot(i, slotW) : SaveSlot(slotW));
        }
        col.Add(new ScrollView(new Vector2(W, h), Indent(grid)) { Tag = "presets" });

        if (restore || undo)
        {
            float bw = restore && undo ? (Inner - 0.1f) / 2f : Inner;
            var bar = new Stack(true) { Gap = 0.1f };
            if (restore) bar.Add(BarButton(Tr("SettingRewind.Button"), bw, Gold, () => Say(TownOfHostL.Modules.SettingRewind.Restore())));
            if (undo) bar.Add(BarButton(Tr("SettingRewind.UndoButton"), bw, Blue, () => Say(TownOfHostL.Modules.SettingRewind.Undo())));
            col.Add(bar);
        }
        return col;
    }

    // 一覧の左の端を、上のタブと同じ所にそろえる
    private static Widget Indent(Widget list) => new Stack(true, new Spacer(0.1f, 0.01f), list) { Gap = 0f, Align = Align.Start };

    // ---- 渡す・もらう ----

    private static Widget ShareView(float h)
    {
        float sh = (h - Pad * 2) / 3f;
        float w3 = (Inner - 0.24f - 0.1f * 2) / 3f;
        var number = new TextField(new Vector2(w3, BarH), _numText, Tr("SettingShare.Hint")) { MaxLength = 16, OnChange = s => _numText = s ?? "", OnSubmit = LoadNumber, OnCancel = TextField.Blur };
        return new Stack(false,
            Section(sh, Gold, "PresetPage.ByNumber",
                BarButton(Tr("SettingShare.Make"), w3, Gold, MakeNumber),
                number,
                BarButton(Tr("SettingShare.Load"), w3, Green, LoadNumber)),
            Section(sh, Blue, "PresetPage.ByCode",
                BarButton(Tr("PresetPage.CopyCode"), w3, Blue, () => Say(PresetStore.CopyCode(SayLater))),
                BarButton(Tr("PresetPage.PasteCode"), w3, Green, () => Say(PresetStore.PasteCode(SayLater))),
                BarButton(Tr("PresetPage.SaveCode"), w3, Dim, () => Say(PresetStore.SaveCode(_nameText.Trim(), SayLater)))),
            Section(sh, Dim, "PresetPage.ByFile",
                BarButton(Tr("PresetPage.OpenFolder"), w3, Dim, () => Say(PresetStore.OpenShare())),
                BarButton(Tr("PresetPage.Import"), w3, Green, () => Say(PresetStore.Import())),
                BarButton(Tr("PresetPage.ImportMods"), w3, Green, () => Say(ForeignImport.ImportAll())))) { Gap = Pad, Width = W, Align = Align.Start };
    }

    // 見出し・1 行の説明・ボタンを 1 つの枠にまとめる
    private static Widget Section(float h, Color c, string key, params Widget[] buttons)
    {
        var box = new Layers(Inner, h);
        box.Add(new Box(null) { Size = new Vector2(Inner, h), Color = Color.Lerp(c, Color.black, 0.45f), Fill = PageLook.Panel }, 0f, 0f);
        var row = new Stack(true) { Gap = 0.1f };
        foreach (var b in buttons) row.Add(b);
        box.Add(new Stack(false,
            new Label(Tr(key), 1.6f) { Bold = true, NoWrap = true, Width = Inner - 0.24f, MinFontSize = 1f },
            new Label(Tr(key + "Info"), 1.15f) { Color = SubText, Width = Inner - 0.24f, MinFontSize = 0.8f, MaxLines = 2 }) { Gap = 0.02f, Width = Inner - 0.24f, Align = Align.Start }, 0.12f, 0.05f);
        box.Add(row, 0.12f, 0.07f, false, true);
        return box;
    }

    private static void MakeNumber()
    {
        Say(Tr("SettingShare.Making"));
        TownOfHostL.Modules.SettingShare.Make((s, num) =>
        {
            Say(s);
            if (num != null) _numText = num;
            Refresh();
        });
    }

    private static void LoadNumber()
    {
        Say(Tr("SettingShare.Loading"));
        TownOfHostL.Modules.SettingShare.Load(_numText, SayLater, true);
        Refresh();
    }

    // ---- おまかせ ----

    private static Widget AutoView()
    {
        var now = TownOfHostL.Modules.AutoPreset.CurrentStyle;
        float cw = (Inner - 0.1f * 2) / 3f;
        var cards = new Stack(true) { Gap = 0.1f };
        foreach (var style in new[] { TownOfHostL.Modules.AutoPreset.Style.Balance, TownOfHostL.Modules.AutoPreset.Style.Easy, TownOfHostL.Modules.AutoPreset.Style.Party })
        {
            var v = style;
            bool on = v == now;
            cards.Add(new Button(new Stack(false,
                new Label(TownOfHostL.Modules.AutoPreset.StyleName(v), 1.6f) { Bold = true, NoWrap = true, Width = cw - 0.2f, TextAlign = TextAlignmentOptions.Center, Color = on ? TabColor : Color.white },
                new Label(Tr($"EasyPage.Style.{v}"), 1.1f) { Width = cw - 0.2f, MaxLines = 3, MinFontSize = 0.75f, Color = SubText, TextAlign = TextAlignmentOptions.Center }) { Gap = 0.03f, Width = cw - 0.2f },
                () => Act(() => { TownOfHostL.Modules.AutoPreset.CurrentStyle = v; _status = ""; }))
            {
                Size = new Vector2(cw, 0.86f),
                Color = on ? TabColor : Dim,
                Fill = on ? Color.Lerp(Color.black, TabColor, 0.25f) : PageLook.Fill(Dim),
            });
        }
        bool reroll = TownOfHostL.Modules.AutoPreset.RerollEachGame;
        var col = new Stack(false, cards,
            Line(Tr("AutoPreset.Make"), Gold, "AutoPreset.MakeInfo", () => SayLong(TownOfHostL.Modules.AutoPreset.Generate())),
            Line(Tr("AutoPreset.Rebalance"), Green, "AutoPreset.RebalanceInfo", () => SayLong(TownOfHostL.Modules.AutoPreset.Rebalance())),
            Line(Tr(reroll ? "AutoPreset.RerollOn" : "AutoPreset.RerollOff"), reroll ? Green : Dim, "AutoPreset.RerollOnInfo", () =>
            {
                TownOfHostL.Modules.AutoPreset.RerollEachGame = !TownOfHostL.Modules.AutoPreset.RerollEachGame;
                Say(Tr(TownOfHostL.Modules.AutoPreset.RerollEachGame ? "AutoPreset.RerollOnInfo" : "AutoPreset.RerollOffInfo"));
            })) { Gap = Pad, Width = W, Align = Align.Start };
        bool lottery = TownOfHostL.Modules.RandomPreset.Enabled;
        col.Add(Line(Tr(lottery ? "RandomPreset.On" : "RandomPreset.Off"), lottery ? Green : Dim, "RandomPreset.Info", () =>
        {
            TownOfHostL.Modules.RandomPreset.Enabled = !TownOfHostL.Modules.RandomPreset.Enabled;
            _status = "";
        }));
        // 役職の出現率と、全部の設定をまとめて変える
        float bw = (Inner - 0.1f * 3) / 4f;
        col.Add(new Stack(true,
            BarButton(Tr("PresetPage.AllRandom"), bw, Blue, () => Bulk(() => SettingsPages.SetChances(null))),
            BarButton(Tr("PresetPage.All100"), bw, Green, () => Bulk(() => SettingsPages.SetChances(100))),
            BarButton(Tr("PresetPage.All0"), bw, Dim, () => Bulk(() => SettingsPages.SetChances(0))),
            BarButton(Tr(_resetAsk ? "PresetPage.ResetReally" : "PresetPage.ResetAll"), bw, Red, () =>
            {
                if (!_wasResetAsk) { _resetAsk = true; return; }
                Bulk(() => string.Format(Tr("PresetPage.ResetDone"), SettingsPages.ResetAll()));
            })) { Gap = 0.1f });
        if (TownOfHostL.Modules.AutoPreset.CanUndo)
            col.Add(Line(Tr("AutoPreset.Undo"), Blue, "AutoPreset.UndoInfo", () => Say(TownOfHostL.Modules.AutoPreset.Undo())));
        return col;
    }

    private static bool _resetAsk, _wasResetAsk;
    private static void Bulk(Func<string> change) => Say(SettingsPages.HostCanEdit() ? change() : Tr("PresetPage.OnlyHost"));

    // ボタンと、その右に何が起きるかの説明
    private static Widget Line(string text, Color c, string info, Action act) => new Stack(true,
        BarButton(text, 1.75f, c, act),
        new Label(Tr(info), 1.2f) { Color = SubText, Width = Inner - 1.75f - 0.15f, MaxLines = 2, MinFontSize = 0.85f }) { Gap = 0.15f };

    // ---- バックアップ ----

    private const float BackupH = 0.5f;

    private static Widget BackupView(float h)
    {
        const float makeW = 1.75f, openW = 1.2f;
        var top = new Stack(true,
            BarButton(Tr("PresetBackup.Make"), makeW, Gold, MakeBackup),
            new Label(string.Format(Tr("PresetBackup.Info"), TownOfHostL.Modules.PresetBackup.Keep), 1.15f) { Color = SubText, Width = Inner - makeW - openW - 0.2f, MaxLines = 2, MinFontSize = 0.8f },
            BarButton(Tr("PresetPage.OpenFolder"), openW, Dim, TownOfHostL.Modules.PresetBackup.OpenFolder)) { Gap = 0.1f };
        var files = TownOfHostL.Modules.PresetBackup.List();
        var list = new Stack(false) { Gap = 0.07f, Width = ListW, Align = Align.Start };
        if (files.Count == 0) list.Add(new Label(Tr("PresetBackup.None"), 1.4f) { Color = SubText, Width = Inner });
        // ★ を付けた物を上に集める (それぞれ新しい順)
        foreach (var f in files.OrderByDescending(TownOfHostL.Modules.PresetBackup.IsStarred)) list.Add(BackupRow(f));
        return new Stack(false, top, new ScrollView(new Vector2(W, h - BarH - Pad), Indent(list)) { Tag = "backups" }) { Gap = Pad, Width = W, Align = Align.Start };
    }

    private static Widget BackupRow(string file)
    {
        const float starW = 0.42f, setW = 1.35f, allW = 1.35f;
        bool star = TownOfHostL.Modules.PresetBackup.IsStarred(file);
        var row = new Layers(ListW, BackupH);
        row.Add(new Box(null) { Size = new Vector2(ListW, BackupH), Color = star ? Gold : Dim, Fill = star ? new Color(0.16f, 0.13f, 0.04f) : PageLook.Panel }, 0f, 0f);
        float textW = ListW - starW - setW - allW - 0.4f;
        row.Add(new Stack(true,
            new Button(new Label("★", 1.7f) { Width = starW - 0.08f, Color = star ? Gold : new Color(0.32f, 0.32f, 0.35f), TextAlign = TextAlignmentOptions.Center }, () => Act(() =>
            {
                bool on = TownOfHostL.Modules.PresetBackup.ToggleStar(file);
                Say(string.Format(Tr(on ? "PresetBackup.Starred" : "PresetBackup.Unstarred"), TownOfHostL.Modules.PresetBackup.When(file)));
            })) { Size = new Vector2(starW, 0.36f), Padding = new Vector2(0.02f, 0.01f), Color = star ? Gold : Dim },
            new Stack(false,
                new Label(TownOfHostL.Modules.PresetBackup.When(file), 1.45f) { Bold = true, NoWrap = true, Width = textW, MinFontSize = 0.9f },
                new Label(TownOfHostL.Modules.PresetBackup.About(file), 1.05f) { Color = SubText, NoWrap = true, Width = textW, MinFontSize = 0.7f }) { Gap = 0f, Width = textW, Align = Align.Start },
            SmallAct(Tr("PresetBackup.RestoreSettings"), setW, Green, () => Say(TownOfHostL.Modules.PresetBackup.RestoreSettings(file))),
            SmallAct(Tr(_armedFile == file ? "PresetBackup.Really" : "PresetBackup.RestoreAll"), allW, _armedFile == file ? Red : Blue, () => RestoreAll(file))) { Gap = 0.08f }, 0.07f, 0.07f);
        return row;
    }

    private static void MakeBackup()
    {
        try { Say(string.Format(Tr("PresetBackup.Made"), TownOfHostL.Modules.PresetBackup.When(TownOfHostL.Modules.PresetBackup.Make("manual")))); }
        catch (Exception e) { Say(string.Format(Tr("PresetBackup.CouldntMake"), e.Message)); }
    }

    private static void RestoreAll(string file)
    {
        if (_wasArmed != file) { _armedFile = file; Say(string.Format(Tr("PresetBackup.PressAgain"), TownOfHostL.Modules.PresetBackup.When(file))); return; }
        int n = TownOfHostL.Modules.PresetBackup.Restore(file);
        Say(n < 0 ? Tr("PresetBackup.CouldntRestore") : string.Format(Tr("PresetBackup.Restored"), n, TownOfHostL.Modules.PresetBackup.RestoredCurrentName));
    }

    private static Widget Slot(int n, float w)
    {
        string name = _names[n];
        bool current = name == _current;
        var slot = new Layers(w, SlotH);
        slot.Add(new Box(null) { Size = new Vector2(w, SlotH), Color = current ? Gold : Color.white, Fill = current ? new Color(0.16f, 0.13f, 0.04f) : PageLook.Panel }, 0f, 0f);
        var sp = GameSettingMenuPatch.CrewArt(SlotArt[n % SlotArt.Length]);
        if (sp) slot.Add(new Picture(sp, 0.75f, 0.68f) { Fit = true, Color = new Color(1f, 1f, 1f, 0.9f) }, 0.06f, 0.06f, true);

        float textW = w - 0.2f;
        var at = PresetStore.SavedAt(name);
        var text = new Stack(false, new Label(name, 1.8f) { Bold = true, Width = textW - 0.6f, MinFontSize = 1.1f, Align = Align.Start }) { Gap = 0f, Width = textW };
        // くじの印のボタンを置く間は、日付と説明文の行を空ける
        bool lottery = TownOfHostL.Modules.RandomPreset.Enabled;
        if (current) text.Add(new Label(Tr("PresetPage.Current"), 1.0f) { Color = Gold, Width = textW, Align = Align.Start });
        else if (!lottery && at is DateTime t) text.Add(new Label(string.Format(Tr("PresetPage.SavedAt"), t.ToString("M/d HH:mm")), 1.0f) { Color = SubText, Width = textW, Align = Align.Start });
        var d = PresetStore.Description(name);
        if (lottery) { }
        else if (d.Length > 0) text.Add(new Label(d.Replace("\n", " "), 0.9f) { Color = SubText, Width = textW, MinFontSize = 0.6f, Align = Align.Start });
        // 説明文の無い物は、他の MOD から取り込んだ時の結果 (無い役職など) を、絵に重ならない幅で出す。全文は読み込んだ時に出る
        else if (PresetStore.ImportNote(name) is { Length: > 0 } note)
            text.Add(new Label(note.Length > MaxNote ? note[..MaxNote] + "…" : note, 0.9f) { Color = SubText, Width = textW - 0.75f, MinFontSize = 0.6f, Align = Align.Start });
        slot.Add(text, 0.1f, 0.1f);
        // くじ引きが ON の間は、この物をくじに入れるかを選べる
        if (lottery)
        {
            bool inside = TownOfHostL.Modules.RandomPreset.Includes(name);
            slot.Add(SmallAct(Tr(inside ? "RandomPreset.In" : "RandomPreset.Out"), 0.8f, inside ? Green : Dim, () => TownOfHostL.Modules.RandomPreset.Toggle(name)), 0.1f, 0.5f, false, true);
        }

        int id = 100 + n * 4;
        float bw = (w - 0.2f - 0.06f * 3) / 4f;
        string del = _armed == n ? Tr("PresetPage.Really") : Tr("PresetPage.Delete");
        var buttons = new Stack(true,
            SmallButton(Tr("PresetPage.Load"), id, bw, Green),
            SmallButton(Tr("PresetPage.Export"), id + 1, bw, Dim),
            SmallButton(Tr("PresetPage.Code"), id + 3, bw, Blue),
            SmallButton(del, id + 2, bw, Red)) { Gap = 0.06f };
        slot.Add(buttons, 0.1f, 0.1f, false, true);
        return slot;
    }

    private static Button SmallButton(string text, int id, float w, Color c) =>
        new(new Label(text, 1.1f) { Width = w - 0.08f, MinFontSize = 0.7f, TextAlign = TextAlignmentOptions.Center }, () => Click(id))
        {
            Size = new Vector2(w, 0.32f),
            Padding = new Vector2(0.04f, 0.02f),
            Color = c,
            Fill = PageLook.Fill(c),
        };

    private static Button SmallAct(string text, float w, Color c, Action act) =>
        new(new Label(text, 1.2f) { Width = w - 0.1f, MinFontSize = 0.8f, NoWrap = true, TextAlign = TextAlignmentOptions.Center }, () => Act(act))
        {
            Size = new Vector2(w, 0.36f),
            Padding = new Vector2(0.04f, 0.02f),
            Color = c,
            Fill = PageLook.Fill(c),
        };

    // 大きなボタン (字は枠に収まるまで縮める)
    private static Button BarButton(string text, float w, Color c, Action act) =>
        new(new Label(text, 1.4f) { Width = w - 0.16f, MinFontSize = 0.9f, TextAlign = TextAlignmentOptions.Center }, () => Act(act))
        {
            Size = new Vector2(w, BarH),
            Padding = new Vector2(0.06f, 0.03f),
            Color = c,
            Fill = PageLook.Fill(c),
        };

    // 押した時の仕事をして、頁を作り直す。2 回押す物の印は、ほかの所を押したら外れる
    private static void Act(Action act)
    {
        _armed = -1;
        _wasArmed = _armedFile;
        _armedFile = null;
        _wasResetAsk = _resetAsk;
        _resetAsk = false;
        try { act(); }
        catch (Exception e) { Logger.Exception(e, "PresetPage"); }
        Refresh();
    }

    private static Widget SaveSlot(float w) =>
        new Button(new Label("＋ " + Tr("PresetPage.SaveCurrent"), 1.5f) { Width = w - 0.3f, MinFontSize = 1f, Color = SubText, TextAlign = TextAlignmentOptions.Center }, () => Click(0))
        {
            Size = new Vector2(w, SlotH),
            Color = Dim,
        };

    private static void Say(string s)
    {
        _status = s ?? "";
        Logger.Info($"プリセット: {s}", "PresetPage");
    }

    // 鯖の返事やパックの受け取りの後で出す文
    private static void SayLater(string s) { Say(s); Refresh(); }

    // 長い知らせ: 頁には 1 行目だけ出し、全部はホストのチャットへ出す
    private static void SayLong(string s)
    {
        s ??= "";
        int nl = s.IndexOf('\n');
        Say(nl < 0 ? s : s[..nl] + " " + Tr("AutoPreset.SeeChat"));
        if (nl >= 0 && PlayerControl.LocalPlayer) Utils.SendMessage(s, PlayerControl.LocalPlayer.PlayerId, Tr("AutoPreset.Title"));
    }

    private static void Click(int id)
    {
        try { DoClick(id); }
        catch (Exception e) { Logger.Exception(e, "PresetPage"); }
    }

    // 枠のボタン: 0 = 今の設定を保存・100 + 枠 * 4 + (0 読み込む・1 書き出す・2 消す・3 コード)
    private static void DoClick(int id)
    {
        int armed = _armed;
        _armed = -1;
        _armedFile = null;
        switch (id)
        {
            case 0:
                Say(PresetStore.Save(_nameText.Trim(), _descText.Trim()));
                break;
            default:
            {
                int n = (id - 100) / 4, kind = (id - 100) % 4;
                if (n < 0 || n >= _names.Count) break;
                string name = _names[n];
                if (kind == 0) Say(PresetStore.LoadAsking(name, SayLater));
                else if (kind == 1) Say(PresetStore.Export(name));
                else if (kind == 3) Say(PresetStore.CopyCode(name, SayLater));
                else if (kind == 2)
                {
                    if (armed != n) { _armed = n; Say(string.Format(Tr("PresetPage.PressAgain"), name)); }
                    else Say(PresetStore.Delete(name));
                }
                break;
            }
        }
        Refresh();
    }

    private static string Tr(string key) => Translator.GetString(key);
}
