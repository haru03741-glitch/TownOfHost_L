using System;
using System.Collections.Generic;
using TMPro;
using TownOfHostL.Core.Modes;
using TownOfHostL.Modules;
using TownOfHostL.Roles;
using TownOfHostL.Roles.Core;
using UnityEngine;
using Object = UnityEngine.Object;

namespace TownOfHostL.SettingsUI;

// 「かんたん設定」の頁。はじめての人が、上から ①役職 ②試合の長さ を押すだけで始められるようにする。
// 右の欄は、今の設定のまま始めて大丈夫かを言葉で出す。値はほかの頁と同じ物を書くので、続きはくわしい頁で直せる。
internal static class EasyPage
{
    public static readonly Color TabColor = new(1f, 0.82f, 0.35f, 1f);

    private static readonly Vector3 Center = new(4.41f, -2.2f, -6f);
    private const float W = 6.3f, H = 4.15f, SideW = 2.1f, ListW = W - SideW - 0.15f;
    private const float Gap = 0.08f, HeadH = 0.27f, CardH = 0.8f, PaceH = 0.4f;
    private static readonly Color SubText = new(0.78f, 0.81f, 0.87f, 1f), Line = new(0.3f, 0.32f, 0.37f, 1f);
    private static readonly Color Good = new(0.45f, 0.9f, 0.55f, 1f), Warn = new(1f, 0.72f, 0.3f, 1f);

    private static readonly (AutoPreset.Style style, Color color)[] Styles =
    {
        (AutoPreset.Style.Easy, new Color(0.5f, 0.88f, 0.6f, 1f)),
        (AutoPreset.Style.Balance, new Color(0.5f, 0.75f, 1f, 1f)),
        (AutoPreset.Style.Party, new Color(1f, 0.62f, 0.8f, 1f)),
    };

    // 試合の長さ: 本編の設定をまとめて書く値 (キルの待ち時間・話し合い・投票・ショート・ロング・コモン)
    private static readonly (string key, float kill, float discuss, float vote, float shorts, float longs, float commons)[] Paces =
    {
        ("Short", 20f, 0f, 60f, 2f, 1f, 1f),
        ("Normal", 25f, 15f, 120f, 3f, 1f, 1f),
        ("Long", 30f, 30f, 180f, 4f, 2f, 2f),
    };

    private static GameObject _root;
    private static UiScreen _screen;
    private static Holder _steps, _side;
    private static IntPtr _menu;
    private static bool _dirty;
    private static AutoPreset.Style? _made;   // この画面で押した役職のそろえ方
    private static readonly OptEditor Editor = new(() => _dirty = true, _ => _dirty = true, SettingsPages.CanEdit);

    public static bool Built => _root && _screen != null && _screen.Alive;
    // 役職と会議のある、いつものモードの時だけ出す
    public static bool Usable => Options.CurrentGameMode == CustomGameMode.Standard && !SettingsPages.InVanillaHns;

    private static string Tr(string key) => Translator.GetString(key);

    public static void Forget()
    {
        _screen?.Clear();
        _screen = null;
        if (_root) Object.Destroy(_root);
        _root = null;
        _steps = _side = null;
        _menu = IntPtr.Zero;
        _made = null;
        Editor.Clear();
    }

    public static void Build(GameOptionsMenu m)
    {
        if (Built && m && _menu == m.Pointer) { _dirty = true; return; }
        Forget();
        if (!m || !UiAssets.Box) return;
        for (int i = 0; i < m.transform.childCount; i++)
        {
            var c = m.transform.GetChild(i);
            if (c.name != "CloseButton") c.gameObject.SetActive(false);
        }
        if (VanillaGame.All.Count == 0) VanillaGame.Rebuild();
        _root = Widget.Node("Tohl_easypage", m.transform, m.gameObject.layer);
        _root.transform.localPosition = Center;
        _root.AddComponent<UnityEngine.Rendering.SortingGroup>().sortingOrder = 5;
        SettingsCover.Add(_root);
        _menu = m.Pointer;
        _screen = new UiScreen(_root.transform) { MaxWidth = W, BaseOrder = 1 };
        _steps = new Holder(new Vector2(ListW, H), Steps());
        _side = new Holder(new Vector2(SideW, H), Side());
        _screen.Set(new Stack(true, _steps, _side) { Gap = 0.15f, Align = Align.Start });
        _dirty = false;
    }

    public static void RefreshFromOutside()
    {
        if (Built) _dirty = true;
    }

    private static int _people = -1;

    public static void Tick()
    {
        if (!Built || !_root.activeInHierarchy) return;
        // 人の出入りで、おすすめの人数と確認の文が変わる
        int people = PlayerCountComposition.CountedPlayers;
        if (people != _people) { _people = people; _dirty = true; }
        if (!_dirty || OptEditor.Busy > 0 || OptEditor.IsTyping) return;
        // ± を押し続けている間に行ごと作り直すと押しが切れるので、離してから
        if (Input.GetMouseButton(0)) { Editor.Refresh(); return; }
        _dirty = false;
        if (_steps?.Screen is { Alive: true } a) a.Set(Steps());
        if (_side?.Screen is { Alive: true } b) b.Set(Side());
    }

    // ---- 左: ① 役職・② 試合の長さ ----

    private static Widget Steps()
    {
        bool edit = SettingsPages.CanEdit();
        var col = new Stack(false) { Gap = Gap, Width = ListW };

        col.Add(Head("EasyPage.Step1", AutoPreset.CanUndo ? () => Do(() => { AutoPreset.Undo(); _made = null; }) : null));
        float w = (ListW - Gap * 2f) / 3f;
        var cards = new Stack(true) { Gap = Gap, Align = Align.Start };
        foreach (var (style, color) in Styles) cards.Add(StyleCard(style, color, w));
        col.Add(cards);

        col.Add(Head("EasyPage.Step2", OptHistory.Any ? () => Do(() => OptHistory.Undo()) : null));
        var paces = new Stack(true) { Gap = Gap, Align = Align.Start };
        for (int i = 0; i < Paces.Length; i++)
        {
            int n = i;
            bool on = IsPace(n);
            paces.Add(new Button(new Label(Tr("EasyPage.Pace." + Paces[n].key), 1.35f) { Bold = true, NoWrap = true, MinFontSize = 0.8f, Width = w - 0.14f, TextAlign = TextAlignmentOptions.Center, Color = on ? TabColor : Color.white },
                () => Do(() => SetPace(n)))
            {
                Size = new Vector2(w, PaceH),
                Padding = new Vector2(0.06f, 0.02f),
                Color = on ? TabColor : Line,
                Fill = on ? Color.Lerp(Color.black, TabColor, 0.25f) : null,
            });
        }
        col.Add(paces);

        var rows = new List<MenuOpt>();
        // 人数ごとの構成が ON の間は、本編のインポスターの人数は使われない (おまかせで役職を決めた後など)
        var imp = PlayerCountComposition.IsOn ? null : Find(StringNames.GameNumImpostors);
        foreach (var o in new[] { imp, Find(StringNames.GameKillCooldown), Find(StringNames.GamePlayerSpeed), Find(StringNames.GameVotingTime), PlayerCountTasks.IsOn ? null : Find(StringNames.GameShortTasks) })
            if (o != null) rows.Add(o);
        Editor.Clear();
        Editor.Watch(rows);
        int k = 0;
        var list = new Stack(false) { Gap = 0.03f, Width = ListW, Align = Align.Start };
        if (PlayerCountComposition.IsOn)
            list.Add(OptEditor.Plated(new Label(string.Format(Tr("EasyPage.ImpAuto"), Impostors(Judged)), OptEditor.NarrowFont) { Bold = true, Width = ListW - OptEditor.PlatePad * 2f, NoWrap = true, MinFontSize = 0.8f }, ListW, k++));
        foreach (var o in rows) list.Add(OptEditor.Plated(Editor.NarrowRow(o, edit, ListW - OptEditor.PlatePad * 2f), ListW, k++));
        col.Add(list);
        return col;
    }

    // 段の見出し。戻せる物がある時だけ、右に「戻す」
    private static Widget Head(string key, Action undo)
    {
        const float undoW = 0.62f;
        float textW = ListW - (undo != null ? undoW + 0.08f : 0f);
        var row = new Stack(true) { Gap = 0.08f, Align = Align.Center };
        row.Add(new Label(Tr(key), 1.45f) { Bold = true, NoWrap = true, MinFontSize = 0.8f, Width = textW, Color = TabColor });
        if (undo != null)
            row.Add(new Button(new Label(Tr("AutoPreset.Undo"), 1.1f) { NoWrap = true, MinFontSize = 0.7f, Width = undoW - 0.1f, TextAlign = TextAlignmentOptions.Center }, undo)
            { Size = new Vector2(undoW, HeadH), Padding = new Vector2(0.04f, 0.01f), Color = Color.white });
        else row.Add(new Spacer(0.01f, HeadH));
        return row;
    }

    private static Widget StyleCard(AutoPreset.Style style, Color c, float w)
    {
        bool on = _made == style;
        float tw = w - 0.16f;
        var text = new Stack(false,
            new Label(AutoPreset.StyleName(style), 1.5f) { Bold = true, NoWrap = true, MinFontSize = 0.9f, Width = tw, Color = c, TextAlign = TextAlignmentOptions.Center },
            new Label(Tr($"EasyPage.Style.{style}"), 1.05f) { Width = tw, MaxLines = 3, MinFontSize = 0.7f, Color = SubText, TextAlign = TextAlignmentOptions.Center })
        { Gap = 0.02f, Width = tw };
        return new Button(text, () => Do(() =>
        {
            AutoPreset.CurrentStyle = style;
            Logger.Info(AutoPreset.Generate().Replace("\n", " / "), nameof(EasyPage));
            _made = style;
        }))
        {
            Size = new Vector2(w, CardH),
            Padding = new Vector2(0.08f, 0.05f),
            Color = on ? c : Color.Lerp(c, Color.black, 0.45f),
            Fill = Color.Lerp(Color.black, c, on ? 0.3f : 0.12f),
        };
    }

    // 値を書く操作。書いている間の知らせでは作り直さず、終わってから 1 回だけ直す
    private static void Do(Action write)
    {
        if (!SettingsPages.CanEdit()) return;
        OptEditor.Busy++;
        try { write(); }
        catch (Exception e) { Logger.Exception(e, nameof(EasyPage)); }
        finally { OptEditor.Busy--; }
        SettingsPages.RefreshAllSafe();
        _dirty = true;
    }

    private static VanillaMenuOpt Find(StringNames title)
    {
        foreach (var sec in VanillaGame.All)
            foreach (var o in sec.Opts)
                if (o.SettingTitle == title) return o;
        return null;
    }

    private static IEnumerable<(VanillaMenuOpt opt, float value)> PaceValues(int n)
    {
        var p = Paces[n];
        yield return (Find(StringNames.GameKillCooldown), p.kill);
        yield return (Find(StringNames.GameDiscussTime), p.discuss);
        yield return (Find(StringNames.GameVotingTime), p.vote);
        yield return (Find(StringNames.GameShortTasks), p.shorts);
        yield return (Find(StringNames.GameLongTasks), p.longs);
        yield return (Find(StringNames.GameCommonTasks), p.commons);
    }

    private static int IndexFor(VanillaMenuOpt o, float value)
    {
        int best = 0;
        double near = double.MaxValue;
        for (int i = 0; i < o.Count; i++)
        {
            if (o.ValueAt(i) is not double v || Math.Abs(v - value) >= near) continue;
            near = Math.Abs(v - value);
            best = i;
        }
        return best;
    }

    private static bool IsPace(int n)
    {
        foreach (var (o, v) in PaceValues(n))
        {
            if (o == null) continue;
            if (Math.Abs(Value(o) - v) > 0.01f) return false;
        }
        return true;
    }

    private static float Value(VanillaMenuOpt o)
    {
        if (o == null) return 0f;
        o.Sync();
        return (float)(o.ValueAt(o.Index) ?? 0d);
    }

    private static void SetPace(int n)
    {
        OptHistory.BeginGroup();
        try
        {
            foreach (var (o, v) in PaceValues(n))
            {
                if (o == null) continue;
                o.Sync();
                int before = o.Index;
                if (!o.Restore(IndexFor(o, v))) continue;
                OptHistory.Push(o, before);
                OptEditor.AfterStep(o);
            }
        }
        finally { OptHistory.EndGroup(); }
    }

    // ---- 右: ③ このまま始めて大丈夫か ----

    // 確かめる時の人数 (集まる前は、始められる少なさの 4 人で見る)
    private static int Judged => Mathf.Clamp(PlayerCountComposition.CountedPlayers, 4, 15);

    private static int Impostors(int n) => PlayerCountComposition.IsOn
        ? PlayerCountComposition.Get(n, CustomRoleTypes.Impostor).max
        : (int)Value(Find(StringNames.GameNumImpostors));

    private static Widget Side()
    {
        var col = new Stack(false) { Gap = 0.09f, Width = SideW };
        int warn = 0;
        var lines = new List<Widget>();
        void Say(bool ok, string text)
        {
            if (!ok) warn++;
            string dot = TownOfHostL.Platform.HtmlColor.ToRgb(ok ? Good : Warn);
            lines.Add(new Label($"<color=#{dot}>●</color> {text}", 1.2f) { Width = SideW, Color = ok ? SubText : Color.white, MinFontSize = 0.8f });
        }

        int people = PlayerCountComposition.CountedPlayers, n = Judged, imp = Impostors(n);
        Say(people >= 4, string.Format(Tr(people >= 4 ? "EasyPage.People" : "EasyPage.FewPeople"), people));
        if (imp <= 0) Say(false, Tr("EasyPage.NoImp"));
        else if (imp * 2 >= n) Say(false, string.Format(Tr("EasyPage.ManyImp"), n, imp, AutoPreset.Teams(n, AutoPreset.Style.Balance).imp));
        else Say(true, string.Format(Tr("EasyPage.Imp"), imp));
        int roles = 0;
        foreach (var o in Options.CustomRoleSpawnChances.Values)
            if (o.Tab != TabGroup.Addons && o.IsShown() && o.GetInt() > 0) roles++;
        Say(roles > 0, string.Format(Tr(roles > 0 ? "EasyPage.Roles" : "EasyPage.NoRoles"), roles));
        float kill = Value(Find(StringNames.GameKillCooldown));
        if (kill < 10f) Say(false, Tr("EasyPage.FastKill"));
        if (!PlayerCountTasks.IsOn)
        {
            int tasks = (int)(Value(Find(StringNames.GameShortTasks)) + Value(Find(StringNames.GameLongTasks)) + Value(Find(StringNames.GameCommonTasks)));
            if (tasks == 0) Say(false, Tr("EasyPage.NoTasks"));
            else if (tasks > 12) Say(false, string.Format(Tr("EasyPage.ManyTasks"), tasks));
            else Say(true, string.Format(Tr("EasyPage.Tasks"), tasks));
        }

        col.Add(SectionPage.Hero(SideW, warn == 0 ? Good : Warn, Tr("EasyPage.Step3"), Tr(warn == 0 ? "EasyPage.Ready" : "EasyPage.Check")));
        foreach (var l in lines) col.Add(l);
        col.Add(new Spacer(SideW, 0.02f));
        // 5 個並ぶ時は、枠に収まるように少し低くする
        float h = SettingRewind.CanRestore && SettingRewind.CanUndo ? 0.3f : 0.36f;
        void Next(string key, int tab)
        {
            if (!GameSettingMenuPatch.Available(tab)) return;
            col.Add(new Button(new Label(Tr(key), 1.25f) { Bold = true, Width = SideW - 0.2f, MinFontSize = 0.8f, NoWrap = true, TextAlign = TextAlignmentOptions.Center },
                () => GameSettingMenuPatch.Open(tab)) { Size = new Vector2(SideW, h), Color = Line });
        }
        // 前の試合と同じ設定に戻す (戻した後は、やめて元に戻す)
        void Rewind(string key, Func<string> act) => col.Add(new Button(new Label(Tr(key), 1.25f) { Bold = true, Width = SideW - 0.2f, MinFontSize = 0.8f, NoWrap = true, TextAlign = TextAlignmentOptions.Center },
            () => Do(() => { act(); _made = null; })) { Size = new Vector2(SideW, h), Color = TabColor });
        if (SettingRewind.CanRestore) Rewind("SettingRewind.Button", SettingRewind.Restore);
        if (SettingRewind.CanUndo) Rewind("SettingRewind.UndoButton", SettingRewind.Undo);
        Next("EasyPage.ToActive", ModGameOptionsMenu.ActiveTab);
        Next("EasyPage.ToRules", 1);
        Next("EasyPage.ToSave", ModGameOptionsMenu.PresetTab);
        return col;
    }
}
