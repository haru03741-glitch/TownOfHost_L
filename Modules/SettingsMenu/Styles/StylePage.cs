// 並べ方は https://github.com/hamodayo/TownOfHost-hamo と https://github.com/KYMario/TownOfHost-K の Patches/GameOptions/MenuPatch.cs (どちらも GPL-3.0) の設定画面に合わせている
using System;
using System.Collections.Generic;
using System.Linq;
using TMPro;
using UnityEngine;
using AmongUs.GameOptions;
using TownOfHostL.Modules;
using TownOfHostL.Roles.Core;
using Object = UnityEngine.Object;

namespace TownOfHostL.SettingsUI;

// 画面パック (hamo・TOH-K) の設定画面の中身。上に絵の札・下に見出しと行で、名前を押すとその役職の設定だけを出す。色と並べ方は SharedStyle が決める
internal static class StylePage
{
    public static SharedStyle Look => MenuStyle.Now as SharedStyle;

    public const int PresetTab = 0;

    private static readonly Vector3 Center = new(4.5f, -2.29f, -6f);
    private const float BarW = 0.17f;
    public const float W = RowLook.W + BarW + 0.06f, H = 4.33f, TopH = 0.72f;
    private const float ListH = H - TopH - 0.07f;
    public const float ListW = RowLook.W;
    private const int FirstRows = 9;
    private const float PumpMs = 6f, ArmSeconds = 3f;

    public static readonly Color LineColor = new(0.45f, 0.47f, 0.5f, 1f);
    private static readonly Color HeadFill = new Color32(92, 112, 132, 255), GameHead = new(0.75f, 0.75f, 0.75f), Teal = new(0.29f, 0.5f, 0.47f);

    private static UiScreen _top, _list;
    private static GameObject _root;
    private static IntPtr _menu;
    private static ScrollView _view;
    private static int _tab = 1;
    private static string _query = "";
    private static CustomRoles? _role;
    private static bool _onlyOn, _tools;
    private static Sprite _headArt;
    private static readonly HashSet<string> Opened = new();
    private static readonly List<Func<Widget>> Queue = new();
    private static int _next;
    private static readonly OptEditor Editor = new(Rebuild, Edited, SettingsPages.CanEdit);
    private static readonly Dictionary<MenuOpt, (RoleEntry entry, bool on)> Lit = new();
    private static int _topKey;

    public static bool Built => _root && _list != null && _list.Alive;
    public static bool OnlyOn => _onlyOn;
    public static int Tab => ModGameOptionsMenu.TabIndex;
    public static int HitCount { get; private set; }

    public static bool Handles(int tab) => tab == 1 || tab == PresetTab
        || (tab >= ModGameOptionsMenu.FirstModTab && tab != ModGameOptionsMenu.PresetTab && tab != ModGameOptionsMenu.PlayTab
            && tab != ModGameOptionsMenu.EasyTab && tab != ModGameOptionsMenu.WordsTab && tab != ModGameOptionsMenu.LookTab && tab != ModGameOptionsMenu.AddonTab && tab != ModGameOptionsMenu.ModeratorTab);

    public static void Build(GameOptionsMenu m)
    {
        if (Built && m && _menu == m.Pointer) return;
        Forget();
        if (!m || !UiAssets.Box) return;
        for (int i = 0; i < m.transform.childCount; i++)
        {
            var c = m.transform.GetChild(i);
            if (c.name != "CloseButton") c.gameObject.SetActive(false);
        }
        _root = Widget.Node("Tohl_stylepage", m.transform, m.gameObject.layer);
        _root.transform.localPosition = Center;
        _root.AddComponent<UnityEngine.Rendering.SortingGroup>().sortingOrder = 5;
        SettingsCover.Add(_root);
        _menu = m.Pointer;
        var head = m.categoryHeaderOrigin;
        if (head && head.Background) _headArt = head.Background.sprite;
        var top = Widget.Node("Top", _root.transform, m.gameObject.layer);
        top.transform.localPosition = new Vector3(0f, H / 2f - TopH / 2f, 0f);
        _top = new UiScreen(top.transform) { MaxWidth = W, BaseOrder = 1 };
        var list = Widget.Node("List", _root.transform, m.gameObject.layer);
        list.transform.localPosition = new Vector3(0f, -H / 2f + ListH / 2f, 0f);
        _list = new UiScreen(list.transform) { MaxWidth = W, BaseOrder = 1 };
        Rebuild();
    }

    public static void Forget()
    {
        _view?.Remember();
        _view = null;
        _top?.Clear();
        _list?.Clear();
        _top = _list = null;
        if (_root) Object.Destroy(_root);
        _root = null;
        _menu = IntPtr.Zero;
        Editor.Clear();
        Queue.Clear();
        Lit.Clear();
        _next = 0;
    }

    public static void Reset()
    {
        Forget();
        _role = null;
        _tools = false;
        _query = "";
    }

    public static void Show(int tab, string query)
    {
        query ??= "";
        RedrawTop();
        bool same = tab == _tab && query == _query && !_tools;
        _tools = false;
        if (!same || _role != null) _role = null;
        else if (Built) { RefreshFromOutside(); return; }
        _tab = tab;
        _query = query;
        if (Built) Rebuild();
    }

    public static void OpenTools()
    {
        if (!Built || !_root.activeInHierarchy) GameSettingMenuPatch.Open(ModGameOptionsMenu.FirstModTab);
        if (!Built) return;
        _tools = true;
        _role = null;
        Rebuild();
    }

    public static void RedrawTop()
    {
        if (Built) _top.Set(Look.TopRow());
        PageLook.RedrawTop();
    }

    public static void ToggleOnlyOn()
    {
        _onlyOn = !_onlyOn;
        Rebuild();
    }

    public static void RefreshFromOutside()
    {
        if (!Built || OptEditor.Busy > 0) return;
        if (_tab == PresetTab || _tools) return;
        if (Editor.ShownChanged() || LitChanged() || (_tab == 1 && _topKey != SettingsPages.TopKey())) HoldPress.Later(Rebuild);
        else Editor.Refresh();
    }

    public static void Tick()
    {
        if (!Built || !_root.activeInHierarchy) return;
        Pump();
    }

    private static string Tag => $"style:{(_tools ? "tools" : _tab)}:{_role}:{_query}";
    public static string Tr(string key) => Translator.GetString(key);

    public static void Rebuild()
    {
        if (!Built) return;
        _view?.Remember();
        Editor.Clear();
        Queue.Clear();
        Lit.Clear();
        _next = 0;
        HitCount = 0;
        _topKey = SettingsPages.TopKey();
        _top.Set(Look.TopRow());

        bool edit = SettingsPages.CanEdit();
        var watch = new List<MenuOpt>();
        if (_tools) Tools();
        else if (_role is CustomRoles role && Find(role) is RoleEntry open) RolePageOf(open, edit, watch);
        else if (_tab == PresetTab) Presets();
        else if (_tab == ModGameOptionsMenu.SearchTab) Search(edit, watch);
        else if (_tab == ModGameOptionsMenu.ActiveTab) Active(edit, watch);
        else if (RoleTab(out var tab)) Roles(tab, edit, watch);
        else Sections(edit, watch);
        Editor.Watch(watch);
        if (RoleSet.NoneOn && !_tools && _query.Length == 0 && (_tab == ModGameOptionsMenu.ActiveTab || RoleTab(out _))) Queue.Insert(0, () => AddonsPage.NoPackNote(ListW - 0.4f));
        if (Queue.Count == 0) Queue.Add(() => new Label(Tr(_query.Length > 0 ? "MenuStyle.NoHit" : "MenuStyle.Empty"), 1.6f) { Width = ListW - 0.4f, Color = LineColor, TextAlign = TextAlignmentOptions.Center });

        var rows = new Stack(false) { Gap = 0f, Width = ListW, Align = Align.Start };
        rows.Add(new Spacer(0.1f, 0.12f));
        float seen = ScrollView.RememberedY(Tag);
        int first = seen < 0.01f ? FirstRows : (int)((seen + ListH) / 0.4f) + 4;
        while (_next < Queue.Count && _next < first) rows.Add(Queue[_next++]());
        _view = new ScrollView(new Vector2(W, ListH), rows) { Tag = Tag, BarW = BarW, BarColor = Teal, Rail = true };
        _list.Set(_view);
        Editor.Refresh();
    }

    private static void Pump()
    {
        if (_next >= Queue.Count || _view == null) return;
        var sw = System.Diagnostics.Stopwatch.StartNew();
        do
        {
            var chunk = new Stack(false) { Gap = 0f, Width = ListW, Align = Align.Start };
            for (int i = 0; i < 3 && _next < Queue.Count; i++) chunk.Add(Queue[_next++]());
            _view.Append(chunk, 0f);
        }
        while (_next < Queue.Count && sw.Elapsed.TotalMilliseconds < PumpMs);
    }

    private static void Edited(MenuOpt opt)
    {
        if (Lit.TryGetValue(opt, out var l) && l.entry.On != l.on) HoldPress.Later(Rebuild);
    }

    private static bool LitChanged()
    {
        foreach (var (entry, on) in Lit.Values)
            if (entry.On != on) return true;
        return false;
    }

    public static bool RoleTab(out TabGroup tab)
    {
        tab = TabGroup.Addons;
        int g = _tab - ModGameOptionsMenu.FirstModTab;
        if (g < 0 || _tab >= ModGameOptionsMenu.SearchTab || (TabGroup)g == TabGroup.ModMainSettings) return false;
        tab = (TabGroup)g;
        return true;
    }

    private static RoleEntry Find(CustomRoles role) => RoleCatalog.Tabs.SelectMany(RoleCatalog.Of).FirstOrDefault(e => e.Role == role);

    private static bool Usable(MenuOpt o) => !_onlyOn || o.IsText || o.Changed;

    private static Widget Head(string title, Color color, bool? open = null, Action click = null, Color? fill = null, float below = 0f)
    {
        const float w = 2.06f, h = 0.31f, left = 0.03f, x = 0.13f;
        float wide = _tab == 1 && !_tools ? 2.6f : w;
        var back = fill ?? (_tab == 1 && !_tools ? GameHead : HeadFill);
        string mark = open == null ? "" : open.Value ? "<color=#ffffff>[-]</color> " : "<color=#ffffff>[+]</color> ";
        var label = new Label(mark + title, 1.6f) { Bold = true, NoWrap = true, Width = wide - x - 0.3f, MinFontSize = 0.8f, Color = color == Color.white ? Color.white : MenuOpt.Readable(color) };
        label.Align = Align.Start;
        Box tab = click != null ? new Button(label, click) { Hover = Color.Lerp(back, Color.white, 0.25f) } : new Box(label);
        tab.Size = new Vector2(wide, h);
        tab.Padding = new Vector2(x, 0f);
        tab.Color = back;
        tab.Fill = back;
        tab.Radius = 0.03f;
        tab.Skin = _headArt;
        var all = new Layers(ListW, RowLook.Pitch + below);
        all.Add(new Picture(UiAssets.Blank, ListW - 0.1f, 0.014f) { Color = LineColor }, left, 0.1f);
        all.Add(tab, left, 0.1f);
        return all;
    }

    private static void Sections(bool edit, List<MenuOpt> watch)
    {
        if (_tab == 1)
        {
            VanillaGame.Rebuild();
            Queue.Add(MapTop);
            foreach (var g in SettingsPages.GameGroups()) AddGroup(g.Title, Color.white, g.Opts, edit, watch, null);
            return;
        }
        var groups = _tab == ModGameOptionsMenu.ModeTab ? SettingsPages.ModeGroups() : _tab == ModGameOptionsMenu.AssignTab ? SettingsPages.AssignGroups() : SettingsPages.GeneralGroups();
        bool main = _tab == ModGameOptionsMenu.FirstModTab;
        if (main)
        {
            Queue.Add(() => Head(Look.TitleOf(TabGroup.ModMainSettings), new Color(0f, 0.757f, 1f), below: 0.1f));
            if (!SettingsViewer.On && (!Modules.Net.RemoteSettings.Allowed || Modules.Net.RemoteSettings.MayPreset)) Queue.Add(() => PresetRow(edit));
            if (Look.OneMainPage) groups = SettingsPages.ModeGroups().Concat(groups).Concat(SettingsPages.AssignGroups()).ToList();
        }
        if (_tab == ModGameOptionsMenu.ModeTab || main && Look.OneMainPage) Queue.Add(() => SettingsPages.SeekerTop(edit) ?? new Spacer(0.1f, 0.02f));
        foreach (var g in groups) AddGroup(g.Title, g.Color, g.Opts, edit, watch, null);
    }

    private static void AddGroup(string title, Color color, List<MenuOpt> opts, bool edit, List<MenuOpt> watch, string key)
    {
        watch.AddRange(opts);
        var shown = opts.Where(o => o.Shown && Usable(o)).ToList();
        if (!shown.Any(o => !o.IsText)) return;
        bool open = true;
        if (key != null)
        {
            open = Opened.Contains(key);
            Queue.Add(() => Head(title, color, open, () => Flip(key)));
            if (!open) return;
        }
        else Queue.Add(() => Head(title, color));
        foreach (var o in shown) Queue.Add(() => OptRow(o, edit));
    }

    private static Widget OptRow(MenuOpt o, bool edit)
    {
        if (o.IsText)
        {
            var c = o.NameColor;
            return new Stack(true, new Spacer(0.15f + o.Depth * 0.15f, 0.34f), new Label(o.Label, 1.5f) { Bold = true, Width = ListW - 0.5f, Color = c == Color.white ? LineColor : MenuOpt.Readable(c) }) { Gap = 0f, Align = Align.Start };
        }
        var look = _tab == 1 && !_tools || o is VanillaMenuOpt ? RowLook.Game : Look.Row;
        var row = Editor.StyleRow(look, o, edit, RowLook.Pitch, o.Depth);
        var map = SpawnMapView.After(o, ListW, edit);
        return map == null ? row : new Stack(false, row, map) { Gap = 0.05f, Width = ListW, Align = Align.Start };
    }

    private static Widget MapTop()
    {
        var picker = SettingsPages.GameTab ? SettingsPages.GameTab.MapPicker : null;
        var icons = picker ? picker.AllMapIcons : null;
        if (icons == null || icons.Count == 0) return new Spacer(0.1f, 0.02f);
        int cur = (int)GameMap.Current;
        const float bw = 4.7f, bh = 0.52f, bx = (ListW - bw) / 2f, size = 0.55f, y = 0.6f;
        var all = new Layers(ListW, 1.25f);
        float x = 1.9f;
        void Add(Sprite art, int id, bool flip)
        {
            bool on = id == cur;
            var face = new Layers(size, size)
                .Add(new Picture(UiAssets.Circle, size, size) { Color = Color.white }, 0f, 0f)
                .Add(new Picture(UiAssets.Circle, size - 0.05f, size - 0.05f) { Color = on ? new Color(0.17f, 0.9f, 0.78f) : new Color(0.24f, 0.25f, 0.27f) }, 0.025f, 0.025f)
                .Add(new Picture(art, size - 0.17f, size - 0.17f) { Fit = true, FlipX = flip }, 0.085f, 0.085f);
            all.Add(new Button(face, () => SettingsPages.PickMap(id)) { Size = new Vector2(size, size), Padding = Vector2.zero, Color = Color.clear, Fill = Color.clear, Hover = new Color(1f, 1f, 1f, 0.25f) }, x, y);
            x += 0.625f;
        }
        foreach (var icon in icons)
        {
            if (icon == null || !icon.MapIcon) continue;
            int id = (int)icon.Name;
            bool skeld = icon.Name == MapNames.Skeld;
            if (id == cur || skeld && cur == DleksMap.MapId)
            {
                all.Add(new Picture(icon.MapImage, bw, bh) { FlipX = id != cur }, bx, 0f);
                if (icon.NameImage) all.Add(new Picture(icon.NameImage, 1.8f, bh - 0.06f) { Fit = true }, (ListW - 1.8f) / 2f, 0.03f);
            }
            Add(icon.MapIcon, id, false);
            if (skeld) Add(icon.MapIcon, DleksMap.MapId, true);
        }
        all.Add(new Plate(new Label(Tr("MenuStyle.Map"), 1.5f) { Width = 0.8f, NoWrap = true, TextAlign = TextAlignmentOptions.Center }) { Width = 0.95f, Color = new Color(0.12f, 0.12f, 0.13f), Radius = 0.03f, Padding = new Vector2(0.05f, 0.09f) }, bx, y + 0.08f);
        return all;
    }

    // 保存したプリセットを左右で選んで読み込む行 (TOH-K の一番上の「プリセット」)
    private static Widget PresetRow(bool edit)
    {
        bool remote = Modules.Net.RemoteSettings.Allowed;
        var names = remote ? Modules.Net.RemoteSettings.HostPresets : PresetStore.Names();
        int now = names.FindIndex(remote ? n => n == Modules.Net.RemoteSettings.AskedPreset : PresetStore.Matches);
        var row = new Layers(ListW, RowLook.Pitch);
        const float mid = RowLook.Pitch / 2f;
        var c = new Color(1f, 1f, 0.86f);
        var look = Look.Row;
        var name = new Label(Tr("MenuStyle.PresetRow"), 1.65f) { Bold = true, NoWrap = true, Width = 2f, Plain = true, Color = new Color(0.45f, 0.4f, 0.02f) };
        var face = new Stack(true, name) { Gap = 0.03f, Align = Align.Start };
        row.Add(new Box(face) { Size = new Vector2(look.PlateW, RowLook.H), Padding = new Vector2(0.06f, 0f), Color = c, Fill = c, Radius = 0.08f }, look.PlateX, mid - RowLook.H / 2f);
        string text = names.Count == 0 ? Tr("MenuStyle.NoPreset") : now < 0 ? Tr("MenuStyle.OwnPreset") : names[now];
        row.Add(new Box(new Label(text, 1.4f) { Bold = true, NoWrap = true, Width = look.ValueW - 0.12f, MinFontSize = 0.6f, TextAlign = TextAlignmentOptions.Center })
        { Size = new Vector2(look.ValueW, RowLook.ValueH), Padding = new Vector2(0.06f, 0.02f), Color = Color.white, Fill = Color.black, Radius = 0.045f }, look.ValueX, mid - RowLook.ValueH / 2f);
        if (!edit || names.Count == 0) return row;
        void Load(int step)
        {
            if (!SettingsPages.CanEdit()) return;
            int next = now < 0 ? step > 0 ? 0 : names.Count - 1 : (now + step + names.Count) % names.Count;
            if (remote)
            {
                Modules.Net.RemoteSettings.SendPreset(names[next]);
                MenuHints.Say(string.Format(Tr("RemoteSettings.PresetAsked"), names[next]));
                Rebuild();
                return;
            }
            PresetBackup.Auto("load");
            MenuHints.Say(PresetStore.LoadAsking(names[next], text => { MenuHints.Say(text.Split('\n')[0].RemoveHtmlTags()); Rebuild(); }).Split('\n')[0].RemoveHtmlTags());
            Rebuild();
        }
        row.Add(OptEditor.StyleSquare("-", () => Load(-1)), look.MinusX, mid - RowLook.Square / 2f);
        row.Add(OptEditor.StyleSquare("+", () => Load(1)), look.PlusX, mid - RowLook.Square / 2f);
        return row;
    }

    private static readonly (string key, Color color, string[] roles)[] Sets =
    {
        ("SheriffMad", new Color32(74, 92, 20, 255), new[] { "Sheriff", "MadSnitch", "EvilHacker", "EvilTracker" }),
        ("Many", new Color32(74, 0, 20, 255), new[] { "Jumper", "EvilSatellite", "MadGuardian", "SwitchSheriff", "PonkotuTeller", "Insider", "Stolener", "Snowman", "Walker", "Jackal", "Jester" }),
        ("Sudden", new Color32(82, 60, 32, 255), new[] { "Jumper", "Evilgambler", "EvilHacker", "Mole", "QuickKiller", "Sniper", "UltraStar", "Shyboy", "DoppelGanger", "Terrorist", "Vulture" }),
    };

    // 本編のプリセットの絵の札と、TOH-K の色の付いたボタン
    private static void Presets()
    {
        Queue.Add(() =>
        {
            const float bw = 2.15f, bh = 0.42f, bx = ListW - bw - 0.05f, cardW = 1.52f, cardH = 1.95f;
            var all = new Layers(ListW, 3.5f);
            void Card(string from, string text, RulesPresets preset, float x)
            {
                var art = VanillaArt.Get(from);
                var face = new Layers(cardW, cardH);
                if (art) face.Add(new Picture(art, cardW - 0.04f, cardH - 0.04f) { Fit = true }, 0.02f, 0.02f);
                face.Add(new Label(text, 1.6f) { Width = cardW - 0.1f, NoWrap = true, MinFontSize = 0.8f, Bold = true, TextAlign = TextAlignmentOptions.Center }, 0.05f, 0.08f, bottom: true);
                all.Add(new Button(face, () => Bulk(() => Vanilla(preset))) { Size = new Vector2(cardW, cardH), Padding = Vector2.zero, Color = Teal, Fill = new Color(0.1f, 0.1f, 0.11f), Radius = 0.03f }, x, 0.1f);
            }
            Card(VanillaArt.PresetCore, Tr("MenuStyle.Core"), RulesPresets.Standard, 0.1f);
            Card(VanillaArt.PresetRoles, Tr("MenuStyle.Roles"), RulesPresets.StandardRoles, 1.72f);
            int n = 0;
            void Color_(string key, Color c, Func<string> act) => all.Add(
                new Button(new Label(Tr("MenuStyle.Set." + key), 1.6f) { Bold = true, NoWrap = true, Width = bw - 0.2f, MinFontSize = 0.8f, TextAlign = TextAlignmentOptions.Right }, () => Bulk(act))
                { Size = new Vector2(bw, bh), Padding = new Vector2(0.1f, 0.02f), Color = c, Fill = c, Radius = 0.05f }, bx, 0.1f + 0.48f * n++);
            Color_("Reset", new Color32(78, 52, 120, 255), () => SetRoles(_ => false));
            Color_(Sets[0].key, Sets[0].color, () => SetRoles(Named(0)));
            Color_(Sets[1].key, Sets[1].color, () => SetRoles(Named(1)));
            Color_("All", new Color32(24, 16, 84, 255), () => SetRoles(o => o.Tab is TabGroup.ImpostorRoles or TabGroup.MadmateRoles or TabGroup.CrewmateRoles or TabGroup.NeutralRoles));
            Color_("AllSub", new Color32(24, 36, 38, 255), () => SetRoles(_ => true));
            Color_(Sets[2].key, Sets[2].color, () => SetRoles(Named(2)));
            all.Add(new Button(new Label(Tr("MenuStyle.SavedPresets"), 1.6f) { Bold = true, NoWrap = true, Width = 2.9f, MinFontSize = 0.8f, TextAlign = TextAlignmentOptions.Center }, () => GameSettingMenuPatch.Open(ModGameOptionsMenu.PresetTab))
            { Size = new Vector2(3.14f, 0.42f), Padding = new Vector2(0.1f, 0.02f), Color = new Color(0.16f, 0.36f, 0.6f), Fill = new Color(0.16f, 0.36f, 0.6f), Radius = 0.05f }, 0.1f, 2.2f);
            return all;
        });
    }

    private static Func<OptionItem, bool> Named(int set)
    {
        var picks = new HashSet<OptionItem>();
        foreach (var n in Sets[set].roles)
            if (Enum.TryParse<CustomRoles>(n, out var role) && Options.CustomRoleSpawnChances.TryGetValue(role, out var o)) picks.Add(o);
        return picks.Contains;
    }

    private static string SetRoles(Func<OptionItem, bool> on)
    {
        PresetBackup.Auto("auto");
        int changed = 0;
        SettingsPages.Batch(() =>
        {
            foreach (var o in Options.CustomRoleSpawnChances.Values)
                if (o.Tab != TabGroup.ModMainSettings && MenuOpt.IsEnabled(o) && MenuOpt.Of(o).Restore(on(o) ? MenuOpt.Of(o).Count - 1 : 0)) changed++;
        });
        return string.Format(Tr("MenuStyle.Changed"), changed);
    }

    private static string Vanilla(RulesPresets preset)
    {
        var o = GameOptionsManager.Instance?.CurrentGameOptions;
        if (o == null) return "";
        PresetBackup.Auto("auto");
        o.SetRecommendations(GameData.Instance ? GameData.Instance.PlayerCount : 4, AmongUsClient.Instance.NetworkMode == NetworkModes.OnlineGame, preset);
        VanillaGame.Dirty = true;
        SettingsPages.RefreshAllSafe();
        return Tr("MenuStyle.VanillaSet");
    }

    private static void Tools()
    {
        Queue.Add(() => Head(Tr("MenuStyle.Tools"), new Color(0.55f, 0.8f, 1f), below: 0.05f));
        var list = new List<(string icon, string name, string text, Action act)>();
        void Page(string icon, string key, int tab, string info = null)
        {
            if (GameSettingMenuPatch.Available(tab)) list.Add((icon, Tr("MenuCat." + key), Tr("MenuDescriptionText." + (info ?? key)), () => GameSettingMenuPatch.Open(tab)));
        }
        Page(VanillaArt.Runner, "Play", ModGameOptionsMenu.PlayTab);
        Page(VanillaArt.Runner, "Easy", ModGameOptionsMenu.EasyTab);
        Page(VanillaArt.Crowd, "Active", ModGameOptionsMenu.ActiveTab);
        Page(VanillaArt.Cog, "Assign", ModGameOptionsMenu.AssignTab);
        Page(VanillaArt.Cog, "Addon", ModGameOptionsMenu.AddonTab);
        Page(VanillaArt.Crowd, "Moderator", ModGameOptionsMenu.ModeratorTab);
        Page(VanillaArt.Copy, "Words", ModGameOptionsMenu.WordsTab);
        Page(VanillaArt.Cog, "Look", ModGameOptionsMenu.LookTab);
        Page(VanillaArt.Copy, "Presets", ModGameOptionsMenu.PresetTab);
        if (GameSettingMenuPatch.Available(ModGameOptionsMenu.ModeTab)) list.Add((VanillaArt.Cog, SettingsPages.ModeTitle(), Tr("MenuDescriptionText.Mode"), () => GameSettingMenuPatch.Open(ModGameOptionsMenu.ModeTab)));
        list.Add((VanillaArt.Copy, Tr("MenuStyle.Undo"), Tr("MenuStyle.UndoInfo"), Undo));
        list.Add((VanillaArt.Copy, Tr("MenuStyle.Dict"), Tr("MenuStyle.DictInfo"), RoleDictionary.Toggle));
        list.Add((VanillaArt.Cog, Tr("MenuStyle.Report"), Tr("MenuStyle.ReportInfo"), ReportWindow.Toggle));
        const float w = 3.0f, h = 0.72f;
        foreach (var pair in list.Chunk(2))
            Queue.Add(() =>
            {
                var row = new Layers(ListW, h + 0.1f);
                for (int i = 0; i < pair.Length; i++)
                {
                    var (icon, name, text, act) = pair[i];
                    var words = new Stack(false,
                        new Label(name, 1.8f) { Bold = true, NoWrap = true, Width = w - 0.8f, MinFontSize = 1f, Align = Align.Start },
                        new Label(text, 1.15f) { Width = w - 0.8f, MaxLines = 2, MinFontSize = 0.8f, Color = new Color(0.78f, 0.82f, 0.88f), Align = Align.Start }) { Gap = 0.02f, Width = w - 0.8f };
                    row.Add(new Button(new Stack(true, VanillaArt.Icon(icon, 0.4f, Color.white), words) { Gap = 0.12f, Align = Align.Start }, act)
                    { Size = new Vector2(w, h), Padding = new Vector2(0.12f, 0.02f), Color = Teal, Fill = new Color(0.12f, 0.15f, 0.17f), Radius = 0.05f }, 0.06f + (w + 0.1f) * i, 0f);
                }
                return row;
            });
    }

    private static void Undo()
    {
        if (SettingsViewer.On) { MenuHints.Say(SettingsPages.CannotEdit); return; }
        if (!SettingsPages.CanEdit() || !OptHistory.Any) { MenuHints.Say(Tr("MenuStyle.NoUndo")); return; }
        OptEditor.Busy++;
        List<MenuOpt> done;
        try { done = OptHistory.Undo(); }
        finally { OptEditor.Busy--; }
        SettingsPages.RefreshAll();
        MenuHints.Say(string.Format(Tr("MenuStyle.Undone"), string.Join("・", done.Take(3).Select(o => o.PlainLabel))));
    }

    private static void Flip(string key)
    {
        if (!Opened.Remove(key)) Opened.Add(key);
        Rebuild();
    }

    private static List<RoleEntry> EntriesOf(TabGroup tab)
    {
        return RoleCatalog.Of(tab).Where(e => e.Listed).ToList();
    }

    private static string KeyOf(int row) => $"{_tab}:{row}";

    private static void Roles(TabGroup tab, bool edit, List<MenuOpt> watch)
    {
        var entries = EntriesOf(tab);
        var color = MenuStyle.TabColor(_tab);
        Queue.Add(() => Head(Look.TitleOf(tab), color, below: 0.05f));
        foreach (var g in entries.Where(e => !e.IsRole)) AddGroup(g.Title, g.Color, g.Opts, edit, watch, Look.Folds ? $"{_tab}:g:{g.Title}" : null);
        foreach (var rows in entries.Where(e => e.IsRole).GroupBy(e => RoleRows.Of(e.Role.Value, e.Title)).OrderBy(g => g.Key))
        {
            var on = rows.Where(e => !_onlyOn || e.On).ToList();
            foreach (var e in rows) Watch(e, watch);
            if (on.Count == 0) continue;
            int row = rows.Key;
            bool open = !Look.Folds || _onlyOn || Opened.Contains(KeyOf(row));
            Queue.Add(() => Head(RoleRows.Name(row), RoleRows.Color(row), Look.Folds ? open : null, Look.Folds ? () => Flip(KeyOf(row)) : null));
            if (!open) continue;
            foreach (var e in on) RoleRow(e, edit);
        }
    }

    private static void Active(bool edit, List<MenuOpt> watch)
    {
        foreach (var tab in RoleCatalog.Tabs)
        {
            var all = EntriesOf(tab).Where(e => e.IsRole).ToList();
            foreach (var e in all) Watch(e, watch);
            var on = all.Where(e => e.On).ToList();
            if (on.Count == 0) continue;
            int num = ModGameOptionsMenu.FirstModTab + (int)tab;
            Queue.Add(() => Head(Tr($"MenuCat.{tab}"), MenuStyle.TabColor(num)));
            foreach (var e in on) RoleRow(e, edit);
        }
    }

    private static void Watch(RoleEntry e, List<MenuOpt> watch)
    {
        watch.Add(e.Chance);
        if (e.Count != null) watch.Add(e.Count);
    }

    private static Widget PackLine(CustomRoles role)
    {
        var line = new Stack(true) { Gap = 0.04f, Align = Align.Start };
        foreach (var (name, color) in RoleSet.PackTags(role))
            line.Add(new Plate(new Label($"<color={color}>{(name.Length > 14 ? name[..14] + "…" : name)}</color>", 1.1f) { Bold = true, NoWrap = true }) { Padding = new Vector2(0.05f, 0.002f), Radius = 0.03f, Color = new Color(0.1f, 0.11f, 0.14f) });
        var from = RoleFrom.GetText(role, true);
        if (!string.IsNullOrEmpty(from)) line.Add(new Label(from.RemoveHtmlTags(), 0.95f) { Bold = true, NoWrap = true, Plain = true, Color = new Color(0.25f, 0.27f, 0.32f) });
        return line.Children.Count == 0 ? null : line;
    }

    private static Widget NameRow(RoleEntry e, bool edit, float pitch, Action open)
        => Editor.StyleRow(Look.Row, e.Chance, edit, pitch, 0, e.Title, e.Color == Color.white ? new Color(0.55f, 0.55f, 0.6f) : e.Color, PackLine(e.Role.Value), open, Look.SideButton(e, open), SharedStyle.MarkOf(e));

    private static void RoleRow(RoleEntry e, bool edit)
    {
        var role = e.Role.Value;
        Lit[e.Chance] = (e, e.On);
        Queue.Add(() =>
        {
            var name = NameRow(e, edit, RowLook.WidePitch, () => { _role = role; Rebuild(); });
            if (!e.On || e.Count == null) return name;
            return new Stack(false, name, Editor.StyleRow(Look.Row, e.Count, edit, RowLook.Pitch, 1)) { Gap = 0f, Width = ListW, Align = Align.Start };
        });
    }

    private static void RolePageOf(RoleEntry e, bool edit, List<MenuOpt> watch)
    {
        watch.AddRange(e.Opts);
        var team = RoleTab(out _) ? MenuStyle.TabColor(_tab) : Color.white;
        Action back = () => { _role = null; Rebuild(); };
        Queue.Add(() =>
        {
            var all = new Layers(ListW, RowLook.Pitch);
            all.Add(Head(e.Title, e.Color, fill: Color.Lerp(HeadFill, team, 0.16f)), 0f, 0f);
            all.Add(MenuStyle.Text(Tr("MenuStyle.Back"), 0.9f, Teal, back, 0.3f), 1.35f, 0.13f, right: true);
            if (edit) all.Add(MenuStyle.Text(Tr("MenuStyle.ResetRole"), 1.2f, new Color(0.45f, 0.3f, 0.1f), () => ResetRole(e), 0.3f), 0.1f, 0.13f, right: true);
            if (edit && RoleBrowser.CanReword(e)) all.Add(MenuStyle.Text(Tr("SettingsUI.Reword"), 0.9f, new Color(0.35f, 0.24f, 0.1f), () => RoleBrowser.Reword(e), 0.3f), 2.3f, 0.13f, right: true);
            return all;
        });
        if (e.Blurb.Length > 0) Queue.Add(() => new Stack(true, new Spacer(0.15f, 0.1f), new Label(e.Blurb, 1.45f) { Width = ListW - 0.3f, Color = new Color(0.85f, 0.87f, 0.9f) }) { Gap = 0f, Align = Align.Start });
        Queue.Add(() => NameRow(e, edit, RowLook.WidePitch, back));
        if (e.Count != null && e.Count.Shown) Queue.Add(() => Editor.StyleRow(Look.Row, e.Count, edit, RowLook.Pitch, 1));
        var rest = e.Opts.Where(o => o != e.Chance && o != e.Count && o.Shown).ToList();
        if (rest.Count == 0) return;
        Queue.Add(() => Head("ROLE SETTING", Color.white, fill: Color.Lerp(Color.black, e.Color, 0.6f)));
        foreach (var o in rest)
        {
            if (o.IsText || o.Depth > 1) { Queue.Add(() => OptRow(o, edit)); continue; }
            Queue.Add(() => Editor.StyleRow(Look.RoleRow(e.Color), o, edit, RowLook.Pitch, 0));
        }
    }

    private static void ResetRole(RoleEntry e)
    {
        if (!SettingsPages.CanEdit()) return;
        OptHistory.BeginGroup();
        try
        {
            SettingsPages.Batch(() =>
            {
                foreach (var o in e.Opts)
                {
                    if (o == e.Chance || !o.Changed) continue;
                    int before = o.Index;
                    if (o.ResetToDefault()) OptHistory.Push(o, before);
                }
            });
        }
        finally { OptHistory.EndGroup(); }
        Rebuild();
        MenuHints.Say(Tr("MenuStyle.ResetRoleDone"));
    }

    private const int MaxHits = 80;

    private static void Search(bool edit, List<MenuOpt> watch)
    {
        var tokens = SettingsSearch.Tokens(_query);
        if (tokens.Length == 0) return;
        foreach (var tab in RoleCatalog.Tabs)
        {
            var hits = RoleCatalog.Of(tab).Where(e => e.IsRole && e.Listed && SettingsSearch.AllIn(tokens, SettingsSearch.Haystack(e.Title))).ToList();
            if (hits.Count == 0 || HitCount >= MaxHits) continue;
            int num = ModGameOptionsMenu.FirstModTab + (int)tab;
            Queue.Add(() => Head(Tr($"MenuCat.{tab}"), MenuStyle.TabColor(num)));
            foreach (var e in hits.Take(MaxHits - HitCount))
            {
                Watch(e, watch);
                RoleRow(e, edit);
                HitCount++;
            }
        }
        VanillaGame.Rebuild();
        foreach (var g in SettingsPages.GameGroups().Concat(SettingsPages.GeneralGroups()).Concat(SettingsPages.ModeGroups()).Concat(SettingsPages.AssignGroups()).Append(SettingsPages.ModeratorGroup()))
        {
            if (HitCount >= MaxHits) break;
            var hits = g.Opts.Where(o => !o.IsText && o.Shown && SettingsSearch.AllIn(tokens, SettingsSearch.Haystack(o))).Take(MaxHits - HitCount).ToList();
            if (hits.Count == 0) continue;
            HitCount += hits.Count;
            AddGroup(g.Title, g.Color, hits, edit, watch, null);
        }
    }

    private static IEnumerable<string> RowKeys()
    {
        if (!RoleTab(out var tab)) yield break;
        var entries = EntriesOf(tab);
        foreach (var g in entries.Where(e => !e.IsRole)) yield return $"{_tab}:g:{g.Title}";
        foreach (var r in entries.Where(e => e.IsRole).Select(e => RoleRows.Of(e.Role.Value, e.Title)).Distinct()) yield return KeyOf(r);
    }

    public static bool AllOpen()
    {
        bool any = false;
        foreach (var k in RowKeys())
        {
            if (!Opened.Contains(k)) return false;
            any = true;
        }
        return any;
    }

    public static void OpenAll(bool open)
    {
        foreach (var k in RowKeys())
            if (open) Opened.Add(k);
            else Opened.Remove(k);
        Rebuild();
    }

    private static Delegate _armed;
    private static float _armedAt = -100f;

    public static void Bulk(Func<string> act)
    {
        if (!SettingsPages.CanEdit()) { MenuHints.Say(SettingsPages.CannotEdit); return; }
        if (_armed?.Method != act.Method || Time.unscaledTime - _armedAt > ArmSeconds)
        {
            _armed = act;
            _armedAt = Time.unscaledTime;
            MenuHints.Say(Tr("MenuStyle.PressAgain"));
            return;
        }
        _armed = null;
        var said = act();
        Rebuild();
        if (!string.IsNullOrEmpty(said)) MenuHints.Say(said.Split('\n')[0].RemoveHtmlTags());
    }
}
