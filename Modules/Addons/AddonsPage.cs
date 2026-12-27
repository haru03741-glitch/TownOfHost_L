using System;
using System.Collections.Generic;
using System.Linq;
using TMPro;
using UnityEngine;
using TownOfHostL.Modules;
using Object = UnityEngine.Object;

namespace TownOfHostL.SettingsUI;

// 設定画面の「アドオン」の頁。届いているアドオンを並べ、1 つずつ ON/OFF する。設定やプリセットが入っている物は、ボタンで部屋に当てはめる
internal static class AddonsPage
{
    public static readonly Color TabColor = new(0.62f, 0.7f, 1f);

    private static float H => PageLook.H;
    private const float W = 6.3f, ListW = W - 0.3f, ArmSeconds = 3f;
    private static readonly Color SubText = new(0.78f, 0.8f, 0.86f, 1f), Gold = new(1f, 0.82f, 0.2f, 1f), Dim = new(0.42f, 0.42f, 0.45f, 1f);
    private static readonly Color Green = new(0.45f, 0.9f, 0.55f), Blue = new(0.4f, 0.75f, 1f), Red = new(1f, 0.42f, 0.38f), Heart = new(1f, 0.45f, 0.6f);

    private static GameObject _root;
    private static UiScreen _screen;
    private static IntPtr _menu;
    private static string _status = "", _armed;
    private static float _armedAt = -100f;
    private const int PerPage = 12;
    private static int _page;
    private static Packs.Kind _kind = Packs.Kind.Role;
    private static readonly Packs.Kind[] Kinds = { Packs.Kind.Role, Packs.Kind.UI, Packs.Kind.Other };
    // 開いた時に ON だった物を上に並べる (押すたびに並びが変わらないよう、開いている間は変えない)
    private static HashSet<string> _top = new();

    public static bool Built => _root && _screen != null && _screen.Alive;

    public static void Forget()
    {
        _screen?.Clear();
        _screen = null;
        if (_root) Object.Destroy(_root);
        _root = null;
        _menu = IntPtr.Zero;
        _status = "";
        _armed = null;
    }

    public static void Build(GameOptionsMenu m)
    {
        Addons.Refresh();
        PackShop.Refresh();
        AddonStats.Refresh();
        _top = Addons.All.Where(a => a.On).Select(a => a.Id).ToHashSet();
        if (Built && m && _menu == m.Pointer) { Show(); return; }
        Forget();
        if (!m || !UiAssets.Box) return;
        for (int i = 0; i < m.transform.childCount; i++)
        {
            var c = m.transform.GetChild(i);
            if (c.name != "CloseButton") c.gameObject.SetActive(false);
        }
        _root = Widget.Node("Tohl_addonspage", m.transform, m.gameObject.layer);
        PageLook.Place(_root);
        _root.AddComponent<UnityEngine.Rendering.SortingGroup>().sortingOrder = 5;
        SettingsCover.Add(_root);
        _menu = m.Pointer;
        _screen = new UiScreen(_root.transform) { MaxWidth = W, BaseOrder = 1 };
        Show();
    }

    public static void Show()
    {
        if (!Built) return;
        // 届いた小さなアドオン (文や設定だけの物) は「その他」に並べる
        var list = (_kind == Packs.Kind.Other ? Addons.All : Enumerable.Empty<Addons.Addon>()).Where(a => a.InPeriod).OrderBy(a => _top.Contains(a.Id) ? 0 : 1).ToList();
        int pages = Math.Max(1, (list.Count + PerPage - 1) / PerPage);
        _page = Math.Clamp(_page, 0, pages - 1);
        var tabs = new Stack(true, new Label(Tr("MenuCat.Addon"), 2.1f) { Bold = true, NoWrap = true, Color = TabColor, Width = 1.9f }) { Gap = 0.1f };
        foreach (var kind in Kinds) tabs.Add(Btn(Tr("Packs.Kind." + kind), 1.3f, _kind == kind ? TabColor : Dim, () => { _kind = kind; _page = 0; _status = ""; }, _kind == kind ? Color.Lerp(Color.black, TabColor, 0.4f) : null));
        var page = new Stack(false,
            tabs,
            new Label(AddonStats.Error.Length > 0 ? AddonStats.Error : _status.Length > 0 ? _status : PackShop.Status.Length > 0 ? PackShop.Status : Tr("Packs.PageInfo"), 1.3f) { Color = AddonStats.Error.Length + _status.Length + PackShop.Status.Length > 0 ? Gold : SubText, Width = W - 0.2f, MaxLines = 2, MinFontSize = 0.9f }) { Gap = 0.08f, Width = W, Align = Align.Start };
        var rows = new Stack(false) { Gap = 0.1f, Width = ListW, Align = Align.Start };
        if (_page == 0)
        {
            string head = _kind == Packs.Kind.Role ? "Packs.Head" : "Packs.Head" + _kind;
            rows.Add(Head(head, head + "Info"));
            rows.Add(new Label(string.Format(Tr("Packs.Body"), Main.PluginVersion), 1.3f) { Bold = true, Width = ListW, NoWrap = true });
            foreach (var official in Packs.Officials.Where(o => o.Kind == _kind)) rows.Add(PackCard(official.Id));
            // ほかの人のパック。使っている物を上に
            foreach (var id in PackShop.Extras.Select(i => i.Id).Concat(Packs.Extras.Where(p => p.Test).Select(p => p.Id)).Where(id => Packs.KindOf(id) == _kind).OrderBy(id => Packs.IsLoaded(id) ? 0 : 1)) rows.Add(PackCard(id));
            if (_kind == Packs.Kind.Other) rows.Add(Head("Addons.Head", "Addons.PageInfo"));
        }
        if (_kind == Packs.Kind.Other && list.Count == 0) rows.Add(new Label(Tr("Addons.None"), 1.6f) { Color = SubText, Width = ListW, TextAlign = TextAlignmentOptions.Center });
        foreach (var a in list.Skip(_page * PerPage).Take(PerPage)) rows.Add(Card(a));
        if (pages > 1)
            page.Add(new Stack(true, Btn("<", 0.7f, _page > 0 ? TabColor : Dim, () => _page--), new Label($"{_page + 1} / {pages}", 1.4f) { Width = 1.2f, TextAlign = TextAlignmentOptions.Center }, Btn(">", 0.7f, _page < pages - 1 ? TabColor : Dim, () => _page++)) { Gap = 0.15f });
        page.Add(new ScrollView(new Vector2(W, H - (pages > 1 ? 1.4f : 0.95f)), rows) { Tag = $"addons{_kind}{_page}" });
        _screen.Set(new Layers(W, H).Add(page, 0f, 0f));
    }

    private static Widget Head(string title, string info) => new Stack(false,
        new Label(Tr(title), 1.6f) { Bold = true, Color = TabColor, Width = ListW },
        new Label(Tr(info), 1.15f) { Color = SubText, Width = ListW, MaxLines = 2, MinFontSize = 0.8f }) { Gap = 0.02f, Width = ListW, Align = Align.Start };

    // パック 1 つ。入れていなければ「入れる」、入れてあれば ON/OFF と「消す」
    // ON/OFF は、役職パックなら部屋の設定、UI パックならその見た目を選べるようにするか (いくつでも同時に ON にできる)。その他のパックは入れている間いつも使う
    private static Widget PackCard(string id)
    {
        bool official = Packs.OfficialOf(id) != null, loaded = Packs.IsLoaded(id), stopped = PackShop.IsStopped(id);
        var kind = Packs.KindOf(id);
        bool ui = kind == Packs.Kind.UI;
        bool on = loaded && (kind == Packs.Kind.Role ? RoleSet.IsOn(id) : !ui || Packs.UiOn(id));
        var item = PackShop.Find(id);
        var pack = official ? Packs.Trouble(id) : Packs.Get(id);
        const float btnW = 1.1f;
        float textW = ListW - btnW - 0.4f;
        var text = new Stack(false, new Label(PackShop.NameOf(id), 1.75f) { Bold = true, NoWrap = true, Width = textW, MinFontSize = 1f, Color = on ? Green : Color.white }) { Gap = 0.03f, Width = textW, Align = Align.Start };
        var desc = official ? Tr("Packs.Desc" + id) : item?.Desc ?? Tr("Packs.TestDesc");
        if (desc.Length > 0) text.Add(new Label(desc, 1.25f) { Color = SubText, Width = textW, MaxLines = 4 });
        int size = PackShop.SizeOf(id);
        string note = stopped ? Tr("Packs.Stopped")
            : loaded && PackShop.HasUpdate(id) ? Tr("Packs.CanUpdate")
            : loaded ? Tr(on ? "Packs.IsOn" : "Packs.IsOff")
            : pack is { Removed: false, State: Packs.State.OldVersion } && Packs.Mismatch(id) ? Tr("Packs.CannotUse")
            : pack is { Removed: false, State: Packs.State.OldVersion or Packs.State.Broken } ? string.Format(Tr("Packs.Broken"), pack.Error)
            : Tr("Packs.NotYetIn") + (size > 0 ? $"  ({Mathf.Max(1, size / 1024)} KB)" : "");
        if (RoleSet.CountOf(id) is > 0 and var count) note = string.Format(Tr("Packs.RoleCount"), count) + "   " + note;
        if (PackShop.MakerOf(id) is { Length: > 0 } by) note = string.Format(Tr("Addons.By"), by) + "   " + note;
        text.Add(new Label(note, 1.1f) { Color = stopped ? Red : Blue, Width = textW, MaxLines = 2, MinFontSize = 0.8f });
        // 対応している TOH-L の版。この TOH-L と違えば赤で知らせる
        string version = Packs.ForOf(id);
        bool mismatch = Packs.Mismatch(id);
        text.Add(new Label(version.Length == 0 ? Tr("Packs.ForUnknown") : string.Format(Tr("Packs.For"), version) + (mismatch ? "\n" + string.Format(Tr("Packs.Mismatch"), Main.PluginVersion) : ""), 1.1f) { Bold = mismatch, Color = mismatch ? Red : version.Length == 0 ? Gold : SubText, Width = textW, MaxLines = 3, MinFontSize = 0.8f });
        if (ui && on)
        {
            if (MenuStyle.Choices.Any(s => s.Pack == id)) text.Add(StyleRow("Packs.ScreenStyle", Main.SettingsStyle, id, textW, MenuStyle.Pick));
            if (MessageStyle.Choices.Any(s => s.Pack == id)) text.Add(StyleRow("Packs.MessageStyle", Main.MessageStyle, id, textW));
            if (id == Packs.UIHM) text.Add(StyleRow("Packs.MeetingStyle", Main.MeetingStyle, id, textW));
        }
        if (pack is not { Test: true }) text.Add(Counts(id));
        var buttons = new Stack(false) { Gap = 0.07f };
        if (stopped) buttons.Add(Btn(Tr("Packs.StopShort"), btnW, Red, () => { }));
        else if (loaded)
        {
            if (kind == Packs.Kind.Role || ui) buttons.Add(Btn(on ? "ON" : "OFF", btnW, on ? Green : Dim, () =>
            {
                if (ui)
                {
                    Packs.SetUi(id, !on);
                    MenuHints.Say(string.Format(Tr(on ? "Packs.UiTurnedOff" : "Packs.UiTurnedOn"), PackShop.NameOf(id)));
                    return;
                }
                if (GameStates.IsInGame) { _status = Tr("Addons.InGame"); return; }
                if (!SettingsPages.HostCanEdit()) { _status = Tr("PresetPage.OnlyHost"); return; }
                RoleSet.Set(id, !on);
                _status = !on && Packs.Mismatch(id) ? string.Format(Tr("Packs.MismatchOn"), PackShop.NameOf(id), Packs.ForOf(id), Main.PluginVersion) : string.Format(Tr(on ? "Addons.TurnedOff" : "Addons.TurnedOn"), PackShop.NameOf(id));
            }, on ? Color.Lerp(Color.black, Green, 0.3f) : null));
            if (PackShop.HasUpdate(id)) buttons.Add(Btn(Tr("Packs.Update"), btnW, Gold, () => { _status = ""; PackShop.Install(id); }));
            else if (pack is not { Test: true }) buttons.Add(Btn(Tr(_armed == "pack." + id && Time.unscaledTime - _armedAt <= ArmSeconds ? "Packs.RemoveSure" : "Packs.Remove"), btnW, Dim, () => RemoveTwice(id)));
        }
        else if (pack is not { Test: true }) buttons.Add(Btn(Tr(PackShop.Busy ? "Packs.Wait" : "Packs.Install"), btnW, PackShop.Busy ? Dim : Gold, () => { _status = ""; PackShop.Install(id); }));
        return new Box(new Stack(true, text, buttons) { Gap = 0.12f, Align = Align.Start }) { Padding = new Vector2(0.12f, 0.1f), MinSize = new Vector2(ListW, 0.6f), Color = stopped ? Red : on ? Green : Dim, Fill = PageLook.On ? PageLook.Panel : null };
    }

    // 設定画面・システムメッセージ・会議の画面を、そのパックの見た目にするか (別々に選べる)
    private static Widget StyleRow(string label, BepInEx.Configuration.ConfigEntry<string> config, string id, float w, Action<string> pick = null)
    {
        pick ??= v => config.Value = v;
        bool on = config.Value == id;
        return new Stack(true, new Label(Tr(label), 1.15f) { NoWrap = true, Width = w - 0.85f, MinFontSize = 0.7f },
            Btn(on ? "ON" : "OFF", 0.7f, on ? Blue : Dim, () => pick(on ? "" : id), on ? Color.Lerp(Color.black, Blue, 0.4f) : null)) { Gap = 0.08f };
    }

    // 入れた人の数と ♥。♥ は押すと付き、もう 1 度押すと外れる
    private static Widget Counts(string id)
    {
        var (dl, like) = AddonStats.Of(id);
        bool mine = AddonStats.IsLiked(id);
        return new Stack(true,
            Btn($"♥ {like}", 0.75f, mine ? Heart : Dim, () => { _status = ""; AddonStats.ToggleLike(id); }, mine ? Color.Lerp(Color.black, Heart, 0.35f) : null),
            new Label(string.Format(Tr("Packs.Downloads"), dl), 1.15f) { Color = SubText, NoWrap = true, Width = ListW - 1.5f - 0.75f - 0.12f }) { Gap = 0.12f };
    }

    // 1 度目は「もう 1 度で消す」に変わるだけ
    private static bool Sure(string id)
    {
        if (_armed == id && Time.unscaledTime - _armedAt <= ArmSeconds) { _armed = null; return true; }
        _armed = id;
        _armedAt = Time.unscaledTime;
        return false;
    }

    private static void RemoveTwice(string id)
    {
        if (GameStates.IsInGame) { _status = Tr("Addons.InGame"); return; }
        if (!Sure("pack." + id)) return;
        Packs.Remove(id);
        _status = string.Format(Tr("Packs.Removed"), PackShop.NameOf(id));
    }

    private static Widget Card(Addons.Addon a)
    {
        bool on = a.On;
        const float btnW = 1.1f;
        float textW = ListW - btnW - 0.4f;
        var text = new Stack(false, new Label(a.Name, 1.75f) { Bold = true, NoWrap = true, Width = textW, MinFontSize = 1f, Color = on ? Green : Color.white }) { Gap = 0.03f, Width = textW, Align = Align.Start };
        if (a.Desc.Length > 0) text.Add(new Label(a.Desc, 1.25f) { Color = SubText, Width = textW, MaxLines = 4 });
        text.Add(new Label((a.By.Length > 0 ? string.Format(Tr("Addons.By"), a.By) + "   " : "") + Contents(a), 1.1f) { Color = Blue, Width = textW, MaxLines = 2, MinFontSize = 0.8f });
        text.Add(Counts(a.Id));
        bool installed = Addons.IsInstalled(a);
        var buttons = new Stack(false, Btn(on ? "ON" : installed ? "OFF" : Tr("Packs.Install"), btnW, on ? Green : installed ? Dim : Gold, () =>
        {
            if (GameStates.IsInGame) { _status = Tr("Addons.InGame"); return; }
            Addons.Set(a, !a.On);
            _status = string.Format(Tr(a.On ? "Addons.TurnedOn" : "Addons.TurnedOff"), a.Name);
        }, on ? Color.Lerp(Color.black, Green, 0.3f) : null)) { Gap = 0.07f };
        if (a.HasSettings && installed) buttons.Add(Btn(Tr("Addons.Apply"), btnW, Gold, () => ApplyTwice(a)));
        if (installed) buttons.Add(Btn(Tr(_armed == "addon." + a.Id && Time.unscaledTime - _armedAt <= ArmSeconds ? "Packs.RemoveSure" : "Packs.Remove"), btnW, Dim, () =>
        {
            if (GameStates.IsInGame) { _status = Tr("Addons.InGame"); return; }
            if (!Sure("addon." + a.Id)) return;
            Addons.Uninstall(a);
            _status = string.Format(Tr("Packs.Removed"), a.Name);
        }));
        return new Box(new Stack(true, text, buttons) { Gap = 0.12f, Align = Align.Start }) { Padding = new Vector2(0.12f, 0.1f), MinSize = new Vector2(ListW, 0.6f), Color = on ? Green : Dim, Fill = PageLook.On ? PageLook.Panel : null };
    }

    private static void ApplyTwice(Addons.Addon a)
    {
        if (_armed != a.Id || Time.unscaledTime - _armedAt > ArmSeconds)
        {
            _armed = a.Id;
            _armedAt = Time.unscaledTime;
            _status = Tr("Addons.PressAgain");
            return;
        }
        _armed = null;
        _status = Addons.ApplySettings(a);
    }

    // 何が入っているか (種類ごとの数)
    private static string Contents(Addons.Addon a) =>
        string.Join("  ", a.Parts.GroupBy(p => p.Kind).Select(g => string.Format(Tr("Addons.Kind." + g.Key), g.Count())));

    private static Button Btn(string text, float w, Color c, Action act, Color? fill = null) =>
        new(new Label(text, 1.3f) { Bold = true, NoWrap = true, Width = w - 0.12f, MinFontSize = 0.7f, TextAlign = TextAlignmentOptions.Center }, () =>
        {
            try { act(); }
            catch (Exception e) { Logger.Exception(e, "AddonsPage"); }
            Show();
        })
        { Size = new Vector2(w, 0.36f), Padding = new Vector2(0.06f, 0.02f), Color = c, Fill = fill ?? PageLook.Fill(c) };

    private static string Tr(string key) => Translator.GetString(key);
}
