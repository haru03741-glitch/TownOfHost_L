// Based on https://github.com/haru03741-glitch/More-Roles-Plus src/Options/RoleBrowser.cs (GPL-3.0),
// which is based on https://github.com/Dolly1016/Nebula-Public NebulaPluginNova/Configuration/NebulaSettingMenu.cs (GPL-3.0)
using System;
using System.Collections.Generic;
using System.Text;
using TMPro;
using TownOfHostL.Roles.Core;
using UnityEngine;

namespace TownOfHostL.SettingsUI;

internal sealed class RoleEntry
{
    public TabGroup Tab;
    public CustomRoles? Role;
    public OptionItem Root;
    public string Title = "";
    public string Blurb = "";
    public Color Color = Color.white;
    public readonly List<MenuOpt> Opts = new();
    public MenuOpt Chance, Count;

    public bool IsRole => Chance != null;

    public bool Listed => IsRole ? MenuOpt.IsEnabled(Root) : Opts.Exists(o => !o.IsText && o.Shown);

    public bool On => Chance != null && Chance.Item.GetInt() > 0 && (Count == null || Count.Item.GetInt() > 0);

    public string Values
    {
        get
        {
            if (!On) return "OFF";
            string chance = $"{Chance.Item.GetInt()}%";
            return Count != null ? $"{chance}  {Count.Display()}" : chance;
        }
    }
}

internal sealed class ChanceOpt : MenuOpt
{
    public ChanceOpt(OptionItem item) : base(item) { }
    public override string Label => Translator.GetString("RoleBrowser.Chance");
    public override string PlainLabel => Label;
}

internal static class RoleCatalog
{
    public static readonly TabGroup[] Tabs =
    {
        TabGroup.ImpostorRoles, TabGroup.MadmateRoles, TabGroup.CrewmateRoles,
        TabGroup.NeutralRoles, TabGroup.UnitRoles, TabGroup.Addons, TabGroup.GhostRoles,
    };

    private static readonly Dictionary<TabGroup, List<RoleEntry>> Cache = new();

    public static void Clear() => Cache.Clear();
    public static int Version { get; private set; }

    public static void Touch(CustomRoles role)
    {
        foreach (var list in Cache.Values)
            foreach (var e in list)
                if (e.Role == role)
                {
                    e.Title = e.Root.GetName(disableColor: true).RemoveHtmlTags();
                    e.Blurb = Translator.GetString(role.Key() + "Info").RemoveHtmlTags();
                    e.Color = e.Root.NameColor;
                }
        Version++;
    }

    public static List<RoleEntry> Of(TabGroup tab)
    {
        if (!Cache.TryGetValue(tab, out var list)) Cache[tab] = list = Build(tab);
        return list;
    }

    private static List<RoleEntry> Build(TabGroup tab)
    {
        var roleOf = new Dictionary<OptionItem, CustomRoles>();
        foreach (var kv in Options.CustomRoleSpawnChances) roleOf[kv.Value] = kv.Key;

        var list = new List<RoleEntry>();
        RoleEntry group = null;
        RoleEntry lastRole = null;
        foreach (var o in OptionItem.AllOptions)
        {
            if (o.Tab != tab || o.Parent != null) continue;
            if (roleOf.TryGetValue(o, out var role))
            {
                group = null;
                list.Add(lastRole = RoleOf(o, role, tab));
                continue;
            }
            if (group == null && lastRole != null && o is not TextOptionItem && !o.IsHeader)
            {
                AddTree(lastRole, o);
                continue;
            }
            lastRole = null;
            if (group == null || o is TextOptionItem || o.IsHeader)
            {
                var color = o.NameColor;
                group = new RoleEntry
                {
                    Tab = tab,
                    Title = (o is TextOptionItem || o.IsHeader ? o.GetName(disableColor: true) : Translator.GetString("MenuCat." + tab)).RemoveHtmlTags(),
                    Blurb = o.IsHeader ? o.IsHeaderName.RemoveHtmlTags() : "",
                    Color = color == Color.white ? GameSettingMenuPatch.CatColor(tab) : color,
                };
                list.Add(group);
            }
            if (o is TextOptionItem)
            {
                foreach (var child in o.Children) AddTree(group, child);
                continue;
            }
            AddTree(group, o);
        }
        list.RemoveAll(e => !e.IsRole && e.Opts.Count == 0);
        return list;
    }

    private static RoleEntry RoleOf(OptionItem root, CustomRoles role, TabGroup tab)
    {
        var e = new RoleEntry
        {
            Tab = tab,
            Role = role,
            Root = root,
            Title = root.GetName(disableColor: true).RemoveHtmlTags(),
            Blurb = root.IsHeaderName.RemoveHtmlTags(),
            Color = root.NameColor,
        };
        e.Chance = new ChanceOpt(root);
        e.Opts.Add(e.Chance);
        foreach (var child in root.Children) AddTree(e, child);
        if (Options.CustomRoleCounts.TryGetValue(role, out var count)) e.Count = MenuOpt.Of(count);
        return e;
    }

    private static void AddTree(RoleEntry e, OptionItem o)
    {
        e.Opts.Add(MenuOpt.Of(o));
        foreach (var child in o.Children) AddTree(e, child);
    }
}

internal sealed class RoleBrowser
{
    private static readonly Color Gray = new(0.42f, 0.42f, 0.45f, 1f);
    private static readonly Color SubText = new(0.78f, 0.8f, 0.86f, 1f);
    private static readonly Color Highlight = new(1f, 0.88f, 0.4f, 1f);
    private const float ChipH = 0.36f;
    private const float CardGap = 0.07f, HeadH = 0.27f, StyleH = 0.34f;
    private const int SortCount = 3;
    private const int SummaryLines = 10;

    private readonly float W, H, ListW, SideW, CardW;
    private readonly string _tag;
    private readonly OptEditor _editor;

    public UiScreen ChipScreen;

    private TabGroup _team = TabGroup.ImpostorRoles;
    private bool _active;
    private readonly HashSet<RoleEntry> _kept = new();
    private RoleStyle? _style;
    private static readonly Dictionary<CustomRoles, int> LastChance = new();
    private int _sort;
    private int _bulkChance = 50, _bulkCount = 1;

    private UiScreen _screen;
    private RoleEntry _open;
    private RoleEntry _hover;
    private Holder _side;
    private float _sideH;
    private ScrollView _list, _sideList;
    private readonly List<RoleCard> _cards = new();
    private readonly List<(Label label, Func<string> text)> _heads = new();
    private readonly List<(RoleEntry e, Button card, Label values, Label name)> _hits = new();
    private bool _growIn;
    private readonly List<RoleEntry> _listed = new();
    private Button _resetBtn, _undoBtn;
    private Slider _slider;
    private MenuOpt _slideOpt;
    private float _slideAt;
    private bool _pendingSide;
    private bool _sideDirty;
    private RoleEntry _sideShown;
    private string _query = "";
    private string[] _tokens = Array.Empty<string>();

    public int HitCount { get; private set; }

    public RoleBrowser(float width, float height, string tag)
    {
        W = width;
        H = height;
        ListW = (float)Math.Round(width * 0.6f, 2);
        SideW = width - ListW - 0.15f;
        CardW = ListW - 0.18f;
        _tag = tag;
        _editor = new OptEditor(OnShownChanged, AfterEdit, CanEdit);
    }

    private static bool CanEdit() => SettingsPages.CanEdit();

    public bool Editable => CanEdit();
    public bool Searching => _tokens.Length > 0;

    public void Attach(UiScreen screen, TabGroup team, bool active, string query)
    {
        _screen = screen;
        _team = team;
        _active = active;
        _style = null;
        _kept.Clear();
        SetQueryText(query);
        _open = null;
        _hover = null;
        _growIn = true;
        Rebuild();
    }

    public void Detach()
    {
        _screen?.Clear();
        _screen = null;
        ChipScreen?.Clear();
        if (ChipScreen != null && ChipScreen.Root) UnityEngine.Object.Destroy(ChipScreen.Root.gameObject);
        ChipScreen = null;
        _side = null;
        _list = null;
        _sideList = null;
        _slider = null;
        _slideOpt = null;
        _resetBtn = _undoBtn = null;
        _cards.Clear();
        _hits.Clear();
        _listed.Clear();
        _heads.Clear();
        _kept.Clear();
        _editor.Clear();
        _parts.Clear();
        _nextPart = 0;
        _sideDirty = false;
        LastChance.Clear();
        _open = _hover = null;
        _tokens = Array.Empty<string>();
        _query = "";
        _pendingSide = false;
    }

    private void SetQueryText(string q)
    {
        _query = q ?? "";
        _tokens = SettingsSearch.Tokens(_query);
    }

    public void Show(TabGroup team, bool active, string query)
    {
        bool was = Searching;
        bool teamChanged = team != _team || active != _active;
        _team = team;
        _active = active;
        if (teamChanged)
        {
            _style = null;
            _kept.Clear();
        }
        SetQueryText(query);
        if (teamChanged || Searching != was)
        {
            _open = null;
            _hover = null;
            _growIn = teamChanged;
        }
        Rebuild();
    }

    public void Rebuild()
    {
        if (_screen == null || !_screen.Alive) return;
        _list?.Remember();
        _sideList?.Remember();
        _sideList = null;
        _cards.Clear();
        _hits.Clear();
        _listed.Clear();
        _heads.Clear();
        _editor.Clear();
        _side = null;
        _list = null;
        _slider = null;
        _resetBtn = _undoBtn = null;
        _pendingSide = false;
        _hover = null;
        ChipScreen?.Clear();
        _parts.Clear();
        _nextPart = 0;
        _screen.Set(_open != null && !SideEdit ? DetailPage(_open) : Searching ? SearchPage() : ListPage());
        if (_growIn)
        {
            _growIn = false;
            for (int i = 0; i < _cards.Count && i < 16; i++)
            {
                float delay = i / 2 * 0.025f;
                _cards[i].RiseIn(delay);
                _cards[i].GrowIn(delay);
            }
        }
    }

    private bool SideEdit => !Searching;

    private void OnShownChanged()
    {
        if (SideEdit && _open != null && _side != null) RefreshSide();
        else Rebuild();
    }

    private static string Tr(string key) => Translator.GetString(key);

    private Widget ListPage()
    {
        var cards = new Stack(false) { Gap = CardGap, Width = CardW };
        var visible = Visible();
        _listed.AddRange(visible);
        _parts.Clear();
        _nextPart = 0;
        bool heads = _active || _sort == 0 && _style == null;
        int at = 0;
        while (at < visible.Count)
        {
            int end = visible.Count;
            if (heads)
            {
                end = at + 1;
                while (end < visible.Count && GroupOf(visible[end]) == GroupOf(visible[at])) end++;
                int from = at, to = end;
                _parts.Add(() =>
                {
                    var head = GroupHead(visible, from, to);
                    return from == 0 ? head : new Stack(false, new Spacer(CardW, 0.02f), head) { Gap = CardGap, Width = CardW };
                });
            }
            for (int i = at; i < end; i += 2)
            {
                int n = i, last = end;
                _parts.Add(() => Row(visible, n, last));
            }
            at = end;
        }
        _listTag = $"{_tag}:{(_active ? "active" : _team)}:{_sort}:{_style}:{Compact}";
        int firstParts = ScrollView.RememberedY(_listTag) > 0.01f ? int.MaxValue : Compact ? 13 : 8;
        while (_nextPart < _parts.Count && _nextPart < firstParts) cards.Add(_parts[_nextPart++]());
        if (RoleSet.NoneOn) cards.Add(AddonsPage.NoPackNote(CardW));
        else if (visible.Count == 0)
            cards.Add(new Label(Tr(_active ? "RoleBrowser.NoActive" : "RoleBrowser.NoMatch"), 1.6f) { Color = SubText, Width = CardW, TextAlign = TextAlignmentOptions.Center });

        bool outside = ChipScreen != null && ChipScreen.Alive;
        if (outside) ChipScreen.Set(Chips(ChipScreen.MaxWidth));
        var styles = StyleBar();
        float listH = H - (styles != null ? StyleH + 0.08f : 0f) - (outside ? 0f : ChipH + 0.12f);
        _list = new ScrollView(new Vector2(ListW, listH), cards) { Tag = _listTag };
        _sideH = outside ? H : H - ChipH - 0.12f;
        _side = new Holder(new Vector2(SideW, _sideH), SideContent());
        Widget left = styles == null ? _list : new Stack(false, styles, _list) { Gap = 0.08f, Width = ListW };
        var body = new Stack(true, left, _side) { Gap = 0.15f, Align = Align.Start };
        if (outside) return body;
        return new Stack(false, Chips(W), body) { Gap = 0.12f, Width = W };
    }

    private static bool Compact => Main.CompactRoleCards.Value;

    private readonly List<Func<Widget>> _parts = new();
    private int _nextPart;
    private string _listTag;
    private const float PumpMs = 5f;

    private Widget Row(List<RoleEntry> list, int i, int end)
    {
        float half = (CardW - CardGap) / 2f;
        var line = new Stack(true) { Gap = CardGap, Align = Align.Start };
        line.Add(MakeCard(list[i], half));
        if (i + 1 < end) line.Add(MakeCard(list[i + 1], half));
        return new Stack(false, line) { Width = CardW };
    }

    private int _pumpRows = 3;

    private void Pump()
    {
        if (_nextPart >= _parts.Count || _list == null || Searching || _screen == null || !_screen.Alive || !_screen.Root.gameObject.activeInHierarchy) return;
        var sw = System.Diagnostics.Stopwatch.StartNew();
        var chunk = new Stack(false) { Gap = CardGap, Width = CardW };
        for (int k = 0; k < _pumpRows && _nextPart < _parts.Count; k++) chunk.Add(_parts[_nextPart++]());
        _list.Append(chunk, CardGap);
        double ms = sw.Elapsed.TotalMilliseconds;
        if (ms > PumpMs) _pumpRows = Math.Max(1, _pumpRows - 1);
        else if (ms < PumpMs / 2f) _pumpRows = Math.Min(6, _pumpRows + 1);
    }

    private RoleCard MakeCard(RoleEntry e, float width)
    {
        var card = new RoleCard(e, width, Compact, CompactMeter)
        {
            OnOpen = () => OnCard(e),
            OnToggle = Editable && e.IsRole && !e.Chance.Fixed ? () => Toggle(e) : null,
            OnHover = () => ShowSide(e),
            OnUnhover = () => { if (_hover == e) ShowSide(null); },
            Selected = () => _open == e,
        };
        _cards.Add(card);
        return card;
    }

    private int GroupOf(RoleEntry e) => _active ? Array.IndexOf(RoleCatalog.Tabs, e.Tab) : e.IsRole ? (int)StyleOf(e) : -1;

    private static RoleStyle StyleOf(RoleEntry e) => e.Role is CustomRoles r ? RoleStyles.Of(r) : RoleStyle.Other;

    private Widget GroupHead(List<RoleEntry> list, int from, int to)
    {
        var first = list[from];
        string icon = _active ? TeamIcon(first.Tab) : first.IsRole ? RoleStyles.Icon(StyleOf(first)) : VanillaArt.Cog;
        string name = _active ? Category(first) : first.IsRole ? RoleStyles.Name(StyleOf(first)) : Tr("RoleBrowser.Common");
        var c = MenuOpt.Readable(_active ? GameSettingMenuPatch.CatColor(first.Tab) : Color.Lerp(GameSettingMenuPatch.CatColor(_team), Color.white, 0.35f));
        bool active = _active;
        string Text()
        {
            if (!first.IsRole) return name;
            int on = 0;
            for (int i = from; i < to; i++) if (list[i].IsRole && list[i].On) on++;
            return $"{name}  <size=75%><color=#9AA3B5>{(active ? $"{on}" : $"{on} / {to - from}")}</color></size>";
        }
        var label = new Label(Text(), 1.5f) { Bold = true, Color = c, NoWrap = true };
        _heads.Add((label, Text));
        var line = new Stack(true) { Gap = 0.08f, Align = Align.Start };
        line.Add(VanillaArt.Icon(icon, HeadH - 0.03f, c));
        line.Add(label);
        return line;
    }

    internal static string TeamIcon(TabGroup tab) => tab switch
    {
        TabGroup.ImpostorRoles => VanillaArt.Impostor,
        TabGroup.MadmateRoles => VanillaArt.Viper,
        TabGroup.CrewmateRoles => VanillaArt.Angel,
        TabGroup.NeutralRoles => VanillaArt.Star,
        TabGroup.UnitRoles => VanillaArt.Crowd,
        TabGroup.Addons => VanillaArt.Camera,
        TabGroup.GhostRoles => VanillaArt.Ghost,
        _ => VanillaArt.Cog,
    };

    private Widget StyleBar()
    {
        if (_active) return null;
        var styles = new SortedSet<RoleStyle>();
        foreach (var e in RoleCatalog.Of(_team))
            if (e.IsRole && e.Listed) styles.Add(StyleOf(e));
        if (styles.Count < 3) { _style = null; return null; }
        const float gap = 0.025f, allW = 0.42f;
        float w = Math.Min((ListW - allW - gap * styles.Count) / styles.Count, 0.42f);
        var accent = GameSettingMenuPatch.CatColor(_team);
        var bar = new Stack(true) { Gap = gap, Align = Align.Start };
        bar.Add(StyleChip(new Label(Tr("RoleBrowser.All"), 1.2f) { Bold = true, NoWrap = true, Width = allW - 0.08f, MinFontSize = 0.7f, TextAlign = TextAlignmentOptions.Center }, null, allW, accent));
        foreach (var st in styles)
            bar.Add(StyleChip(VanillaArt.Icon(RoleStyles.Icon(st), Math.Min(w - 0.02f, StyleH - 0.07f), Color.white), st, w, accent));
        return new Stack(false, bar) { Width = ListW };
    }

    private Widget StyleChip(Widget face, RoleStyle? style, float w, Color accent)
    {
        bool on = _style == style;
        return new IconChip(new Vector2(w, StyleH), face, on, accent, () =>
        {
            Tooltip.Hide();
            _style = on ? null : style;
            _open = _hover = null;
            _growIn = true;
            Rebuild();
        })
        { Tip = style is RoleStyle s ? $"<b>{RoleStyles.Name(s)}</b>\n{Tr("RoleStyle." + s + ".Info")}" : null };
    }

    private Widget Chips(float width)
    {
        const float gap = 0.06f;
        var row = new Stack(true) { Gap = gap, Align = Align.Start };
        var ink = new Color(0.78f, 0.8f, 0.86f);
        float w = _active ? width : (width - gap) / 2f;
        if (!_active) row.Add(Chip(Tr("RoleBrowser.Sort" + _sort), ink, w, () => { _sort = (_sort + 1) % SortCount; Rebuild(); }));
        row.Add(Chip(Tr(Compact ? "RoleBrowser.ViewCompact" : "RoleBrowser.ViewFull"), ink, w, () => { Main.CompactRoleCards.Value = !Compact; Rebuild(); }));
        return row;
    }

    private static Widget Chip(string text, Color c, float width, Action click)
        => new IconChip(new Vector2(width, ChipH * 0.9f), new Label(text, 1.2f) { TextAlign = TextAlignmentOptions.Center, Bold = true, NoWrap = true, Color = c, Width = width - 0.12f, MinFontSize = 0.7f }, false, c, click);

    private List<RoleEntry> Visible()
    {
        var list = new List<RoleEntry>();
        if (_active)
        {
            foreach (var tab in RoleCatalog.Tabs)
                foreach (var e in RoleCatalog.Of(tab))
                {
                    if (!e.IsRole || !e.Listed) continue;
                    if (e.On) _kept.Add(e);
                    if (_kept.Contains(e)) list.Add(e);
                }
            return list;
        }
        foreach (var e in RoleCatalog.Of(_team))
        {
            if (!e.Listed) continue;
            if (_style != null && !(e.IsRole && StyleOf(e) == _style)) continue;
            list.Add(e);
        }
        if (list.Count < 2) return list;
        var order = new Dictionary<RoleEntry, int>();
        for (int i = 0; i < list.Count; i++) order[list[i]] = i;
        list.Sort((x, y) =>
        {
            int c = 0;
            if (_sort == 0) c = (x.IsRole ? (int)StyleOf(x) : int.MaxValue).CompareTo(y.IsRole ? (int)StyleOf(y) : int.MaxValue);
            else if (_sort == 1) c = (y.IsRole ? y.Chance.Item.GetInt() : -1).CompareTo(x.IsRole ? x.Chance.Item.GetInt() : -1);
            else if (_sort == 2) c = string.CompareOrdinal(SettingsSearch.Normalize(x.Title), SettingsSearch.Normalize(y.Title));
            return c != 0 ? c : order[x].CompareTo(order[y]);
        });
        return list;
    }

    private static Color CardColor(RoleEntry e) => e.IsRole && !e.On ? Color.Lerp(e.Color, Gray, 0.9f) : e.Color;
    private static Color NameColor(RoleEntry e) => e.IsRole && !e.On ? Color.Lerp(e.Color, Gray, 0.7f) : Color.Lerp(e.Color, Color.white, 0.2f);

    private static string CardValues(RoleEntry e) =>
        e.IsRole ? e.Values : string.Format(Tr("SettingsUI.Count"), CountShown(e));

    private static int CountShown(RoleEntry e)
    {
        int n = 0;
        foreach (var o in e.Opts)
            if (!o.IsText && o.Shown) n++;
        return n;
    }

    private static bool DetailChanged(RoleEntry e)
    {
        foreach (var o in e.Opts)
            if (o != e.Chance && o.Changed) return true;
        return false;
    }

    private static bool CompactMeter => Main.CompactCrewMeter.Value;

    private Widget HitCard(RoleEntry e, float width)
    {
        bool on = !e.IsRole || e.On;
        var name = new Label(e.Title, 1.9f) { Width = width - 1.75f, Bold = true, Color = NameColor(e), Align = Align.Start };
        string about = e.Role is CustomRoles r ? RoleStyles.Short(r) : e.Blurb;
        var desc = new Label(about, 1.15f) { Width = width - 1.75f, Color = on ? SubText : Gray, Align = Align.Start };
        var values = new Label(CardValues(e), 1.35f) { Width = 0.9f, TextAlign = TextAlignmentOptions.Right, Bold = true, Color = on ? Color.white : Gray };
        var text = new Stack(false, name) { Gap = 0.01f, Width = width - 1.75f };
        if (desc.Content.Length > 0) text.Add(desc);
        var body = new Stack(true, VanillaArt.Icon(e.Role is CustomRoles role ? RoleStyles.Icon(role) : VanillaArt.Cog, 0.34f, Color.Lerp(e.Color, Color.white, 0.25f), on ? 1f : 0.6f), text, values) { Gap = 0.1f };
        var card = new Button(body, () => OnCard(e))
        {
            Size = new Vector2(width, 0f),
            MinSize = new Vector2(width, 0.55f),
            Padding = new Vector2(0.14f, 0.07f),
            Color = CardColor(e),
            Badge = true,
            BadgeOn = DetailChanged(e),
        };
        _hits.Add((e, card, values, name));
        return card;
    }

    private void Toggle(RoleEntry e)
    {
        var c = e.Chance;
        if (c == null || !Editable || e.Role is not CustomRoles role) return;
        int next;
        bool countUp = false;
        if (e.On)
        {
            LastChance[role] = c.Index;
            next = 0;
        }
        else
        {
            next = c.Index > 0 ? c.Index : LastChance.TryGetValue(role, out int last) && last > 0 && last < c.Count ? last : c.Count - 1;
            countUp = e.Count != null && e.Count.Item.GetInt() <= 0;
        }
        OptHistory.BeginGroup();
        bool any;
        try
        {
            any = next != c.Index && SetIndex(c, next);
            if (countUp) any |= SetIndex(e.Count, e.Count.IndexForInput("1"));
        }
        finally { OptHistory.EndGroup(); }
        if (!any) return;
        AfterEdit(c);
        RefreshView();
    }

    private void OnCard(RoleEntry e)
    {
        if (SideEdit)
        {
            Select(_open == e ? null : e);
            return;
        }
        OpenDetail(e);
    }

    private void OpenDetail(RoleEntry e)
    {
        _list?.Remember();
        _open = e;
        Rebuild();
    }

    private void ShowSide(RoleEntry e)
    {
        _hover = e;
        if (SideEdit && _open != null) return;
        _sideDirty = true;
    }

    private void RefreshSide()
    {
        if (_side?.Screen == null || !_side.Screen.Alive) return;
        _sideList?.Remember();
        _sideList = null;
        _slider = null;
        _editor.Clear();
        _resetBtn = _undoBtn = null;
        _pendingSide = false;
        _sideDirty = false;
        _side.Screen.Set(SideContent());
    }

    private void Select(RoleEntry e)
    {
        _open = e;
        foreach (var card in _cards) card.PaintFrame();
        RefreshSide();
    }

    private Widget SideContent()
    {
        _sideShown = SideEdit && _open != null ? null : _hover;
        if (SideEdit && _open != null) return SideEditor(_open);
        if (_hover != null) return Summary(_hover);
        if (_active) return Lineup();
        if (Editable && HasRoles()) return Bulk();
        return new Stack(false,
            new Label(Tr("RoleBrowser.Hint"), 1.3f) { Color = SubText, Width = SideW, Align = Align.Start }) { Gap = 0.12f, Width = SideW };
    }

    private bool HasRoles()
    {
        foreach (var e in RoleCatalog.Of(_team))
            if (e.IsRole && e.Listed) return true;
        return false;
    }

    private static string Category(RoleEntry e) => Tr("MenuCat." + e.Tab);

    private static Widget Hero(float width, RoleEntry e, Widget tools = null, bool slide = true)
    {
        string sub = e.Role is CustomRoles r && RoleStyles.Of(r) != RoleStyle.Other ? $"{Category(e)} ・ {RoleStyles.Name(RoleStyles.Of(r))}" : Category(e);
        return new RoleHero(width, e.Color, e.Title, sub, e.Role is CustomRoles role ? RoleStyles.Icon(role) : VanillaArt.Cog, e.IsRole, tools, slide);
    }

    private Widget Summary(RoleEntry e)
    {
        var col = new Stack(false) { Gap = 0.03f, Width = SideW };
        col.Add(Hero(SideW, e));
        col.Add(new Spacer(0.1f, 0.03f));
        string about = e.Role is CustomRoles role ? RoleStyles.Short(role) : e.Blurb;
        if (about.Length > 0) col.Add(new Label(about, 1.3f) { Color = Color.white, Width = SideW, Align = Align.Start });
        col.Add(new Spacer(0.1f, 0.07f));
        int n = 0;        foreach (var opt in e.Opts)
        {
            if (opt.IsText || !opt.Shown) continue;
            if (n++ >= SummaryLines)
            {
                col.Add(new Label("…", 1.35f) { Width = SideW, Align = Align.Start, Color = SubText });
                break;
            }
            col.Add(new Label($"<color=#B4BAC8>{opt.Label}{(opt.Changed ? OptEditor.ChangedMark : "")}</color>  <b>{ValueText(opt)}</b>", 1.25f) { Width = SideW, Align = Align.Start, MinFontSize = 0.9f, NoWrap = true });
        }
        return col;
    }

    private static string ValueText(MenuOpt opt)
    {
        opt.Sync();
        if (opt.IsToggle)
            return $"<color=#{TownOfHostL.Platform.HtmlColor.ToRgb(opt.Index != 0 ? OptEditor.OnColor : OptEditor.OffColor)}>{opt.Display()}</color>";
        return opt.Display();
    }

    private Widget Lineup()
    {
        var col = new Stack(false) { Gap = 0.07f, Width = SideW };
        int all = 0;
        var rows = new Stack(false) { Gap = 0.07f, Width = SideW };
        foreach (var tab in RoleCatalog.Tabs)
        {
            int sure = 0, maybe = 0;
            foreach (var e in RoleCatalog.Of(tab))
            {
                if (!e.IsRole || !e.Listed || !e.On) continue;
                int people = e.Count?.Item.GetInt() ?? 1;
                if (e.Chance.Item.GetInt() >= 100) sure += people;
                else maybe += people;
                all++;
            }
            if (sure + maybe == 0) continue;
            var c = MenuOpt.Readable(GameSettingMenuPatch.CatColor(tab));
            var line = new Stack(true) { Gap = 0.08f, Align = Align.Start };
            line.Add(VanillaArt.Icon(TeamIcon(tab), 0.28f, c));
            var parts = new List<string>();
            if (sure > 0) parts.Add(string.Format(Tr("RoleBrowser.Sure"), sure));
            if (maybe > 0) parts.Add(string.Format(Tr("RoleBrowser.Maybe"), maybe));
            line.Add(new Stack(false,
                new Label(Tr("MenuCat." + tab), 1.3f) { Bold = true, Color = c, Width = SideW - 0.4f, Align = Align.Start },
                new Label(string.Join("   ", parts), 1.15f) { Width = SideW - 0.4f, Color = Color.white, Align = Align.Start }) { Gap = 0f, Width = SideW - 0.4f });
            rows.Add(line);
        }
        col.Add(SectionPage.Hero(SideW, new Color(0.55f, 0.9f, 0.6f), Tr("MenuCat.Active"), string.Format(Tr("RoleBrowser.ActiveCount"), all)));
        col.Add(rows);
        col.Add(new Label(Tr(all == 0 ? "RoleBrowser.ActiveEmptyHint" : "RoleBrowser.ActiveHint"), 1.15f) { Color = SubText, Width = SideW, Align = Align.Start });
        return col;
    }

    private Widget Bulk()
    {
        string team = Tr("MenuCat." + _team);
        var col = new Stack(false) { Gap = 0.08f, Width = SideW };
        string head = _style is RoleStyle st ? RoleStyles.Name(st) : Tr("RoleBrowser.BulkAll");
        string icon = _style is RoleStyle si ? RoleStyles.Icon(si) : TeamIcon(_team);
        col.Add(new RoleHero(SideW, GameSettingMenuPatch.CatColor(_team), team, head, icon, true, null, false));
        col.Add(new Label(string.Format(Tr("RoleBrowser.EnabledBig"), EnabledIn(), CountIn()), 2.2f) { Bold = true, Width = SideW, Align = Align.Start });
        col.Add(new Label(Tr("RoleBrowser.Hint"), 1.1f) { Color = SubText, Width = SideW, Align = Align.Start });
        col.Add(new Label(string.Format(Tr("RoleBrowser.BulkTeam"), CountIn()), 1.25f) { Bold = true, Width = SideW, Align = Align.Start });
        float third = (SideW - 0.16f) / 3f;
        col.Add(new Stack(true,
            new Button("0%", () => ApplyBulk(true, 0), 1.4f) { Size = new Vector2(third, 0.36f) },
            new Button("100%", () => ApplyBulk(true, 100), 1.4f) { Size = new Vector2(third, 0.36f) },
            new Button(new Label(Tr("SettingsUI.Undo"), 1.2f) { Width = third - 0.14f, NoWrap = true, MinFontSize = 0.6f, TextAlign = TextAlignmentOptions.Center }, Undo) { Size = new Vector2(third, 0.36f), Padding = new Vector2(0.05f, 0.02f), Color = UndoColor }) { Gap = 0.08f });
        col.Add(BulkStepper(string.Format(Tr("RoleBrowser.ChanceTo"), _bulkChance),
            () => { _bulkChance = Math.Max(0, _bulkChance - 10); ShowSide(null); },
            () => { _bulkChance = Math.Min(100, _bulkChance + 10); ShowSide(null); },
            () => ApplyBulk(true, _bulkChance)));
        col.Add(BulkStepper(string.Format(Tr("RoleBrowser.CountTo"), _bulkCount),
            () => { _bulkCount = Math.Max(1, _bulkCount - 1); ShowSide(null); },
            () => { _bulkCount = Math.Min(MaxBulkCount(), _bulkCount + 1); ShowSide(null); },
            () => ApplyBulk(false, _bulkCount)));
        return col;
    }

    private Widget BulkStepper(string label, Action minus, Action plus, Action apply)
    {
        const float step = 0.36f;
        return new Stack(true,
            new Button("-", minus, 1.5f) { Size = new Vector2(step, 0.36f) },
            new Button(new Label(label, 1.2f) { TextAlign = TextAlignmentOptions.Center, Width = SideW - step * 2f - 0.4f, MinFontSize = 0.8f }, apply) { Size = new Vector2(SideW - step * 2f - 0.16f, 0.36f) },
            new Button("+", plus, 1.5f) { Size = new Vector2(step, 0.36f) }) { Gap = 0.08f };
    }

    private IEnumerable<RoleEntry> TeamRoles()
    {
        foreach (var e in Visible()) if (e.IsRole) yield return e;
    }

    private int EnabledIn()
    {
        int n = 0;
        foreach (var e in TeamRoles()) if (e.On) n++;
        return n;
    }

    private int CountIn()
    {
        int n = 0;
        foreach (var _ in TeamRoles()) n++;
        return n;
    }

    private int MaxBulkCount()
    {
        int max = 1;
        foreach (var e in TeamRoles())
            if (e.Count != null && !e.Count.Fixed) max = Math.Max(max, (int)(e.Count.ValueAt(e.Count.Count - 1) ?? 1));
        return max;
    }

    private void ApplyBulk(bool chance, int value)
    {
        if (!Editable) return;
        int n = 0;
        OptHistory.BeginGroup();
        OptEditor.Busy++;
        try
        {
            foreach (var e in TeamRoles())
            {
                var opt = chance ? e.Chance : e.Count;
                if (opt == null || opt.Fixed) continue;
                int index = opt.IndexForInput(value.ToString());
                int before = opt.Index;
                if (index < 0 || !opt.Restore(index)) continue;
                OptHistory.Push(opt, before);
                OptEditor.AfterStep(opt);
                n++;
            }
        }
        finally
        {
            OptEditor.Busy--;
            OptHistory.EndGroup();
        }
        if (n == 0) return;
        AfterEdit(null);
        RefreshView();
    }

    private void Undo()
    {
        if (!OptHistory.Any || !Editable) return;
        OptEditor.Busy++;
        try { OptHistory.Undo(); }
        finally { OptEditor.Busy--; }
        AfterEdit(null);
        RefreshView();
    }

    private void ResetEntry(RoleEntry e)
    {
        if (!Editable) return;
        bool any = false;
        OptHistory.BeginGroup();
        OptEditor.Busy++;
        try
        {
            foreach (var opt in e.Opts)
            {
                int before = opt.Index;
                if (!opt.ResetToDefault()) continue;
                OptHistory.Push(opt, before);
                OptEditor.AfterStep(opt);
                any = true;
            }
        }
        finally
        {
            OptEditor.Busy--;
            OptHistory.EndGroup();
        }
        if (!any) return;
        AfterEdit(null);
        RefreshView();
    }

    private void SetChance(RoleEntry e, int value)
    {
        var opt = e.Chance;
        if (opt == null || !Editable) return;
        int index = opt.IndexForInput(value.ToString());
        if (index < 0 || !SetIndex(opt, index)) return;
        AfterEdit(opt);
        RefreshView();
    }

    private static bool SetIndex(MenuOpt opt, int index)
    {
        int before = opt.Index;
        OptEditor.Busy++;
        try
        {
            if (!opt.Restore(index)) return false;
            OptEditor.AfterStep(opt);
        }
        finally { OptEditor.Busy--; }
        OptHistory.Push(opt, before);
        return true;
    }

    private static float Frac(MenuOpt opt) => opt.Count > 1 ? opt.Index / (float)(opt.Count - 1) : 0f;

    private float SlideChance(RoleEntry e, float v)
    {
        var opt = e.Chance;
        if (opt == null) return v;
        if (!Editable) return Frac(opt);
        float now = Time.unscaledTime;
        bool sameDrag = _slideOpt == opt && now - _slideAt < 0.5f;
        _slideOpt = opt;
        _slideAt = now;
        int before = opt.Index;
        OptEditor.Busy++;
        try
        {
            if (!opt.Restore((int)Math.Round(v * (opt.Count - 1)))) return Frac(opt);
            OptEditor.AfterStep(opt);
        }
        finally { OptEditor.Busy--; }
        if (!sameDrag) OptHistory.Push(opt, before);
        AfterEdit(opt);
        _editor.Refresh();
        if (_editor.ShownChanged()) _pendingSide = true;
        return Frac(opt);
    }

    private static Color UndoColor => OptHistory.Any ? Color.white : OptEditor.Dim;

    private static Color ResetColor(RoleEntry e)
    {
        foreach (var opt in e.Opts)
            if (opt.Changed) return OptEditor.ChangedColor;
        return OptEditor.Dim;
    }

    private void AfterEdit(MenuOpt opt)
    {
        RefreshSideControls();
        RefreshCards();
        SettingsPages.RefreshOtherPages();
        GameSettingMenuPatch.RefreshCategoryLabels();
        if (opt?.Item is PresetOptionItem || opt?.Item == Options.GameMode) Rebuild();
    }

    private void RefreshSideControls()
    {
        if (_open == null) return;
        _resetBtn?.SetColor(ResetColor(_open));
        _undoBtn?.SetColor(UndoColor);
        if (_slider != null && _open.Chance != null) _slider.Show(Frac(_open.Chance));
    }

    public void RefreshCards()
    {
        foreach (var card in _cards) card.Refresh(true);
        foreach (var (label, text) in _heads)
        {
            if (!label.Built) continue;
            string t = text();
            if (t != label.Content) label.SetText(t);
        }
        foreach (var (e, card, values, name) in _hits)
        {
            if (!card.BackRenderer) continue;
            bool on = !e.IsRole || e.On;
            card.SetColor(CardColor(e));
            card.SetBadge(DetailChanged(e));
            if (values.Built)
            {
                string v = CardValues(e);
                if (v != values.Content) values.SetText(v);
                values.Built.color = on ? Color.white : Gray;
            }
            if (name.Built) name.Built.color = NameColor(e);
        }
    }

    public void RefreshFromOutside()
    {
        if (_screen == null || !_screen.Alive) return;
        RefreshView();
    }

    private void RefreshView()
    {
        if (_screen == null || !_screen.Alive) return;
        if (Searching || (_open != null && !SideEdit)) { Rebuild(); return; }
        var now = Visible();
        bool same = now.Count == _listed.Count;
        for (int i = 0; same && i < now.Count; i++)
            if (now[i] != _listed[i]) same = false;
        if (!same) { Rebuild(); return; }
        RefreshCards();
        if (_open != null || _hover != null || _side != null)
        {
            if (_open != null && _side != null && !_editor.ShownChanged())
            {
                _editor.Refresh();
                RefreshSideControls();
            }
            else RefreshSide();
        }
    }

    private Widget SideEditor(RoleEntry e)
    {
        _slider = null;
        bool edit = Editable;
        const float btn = 0.36f, gap = 0.05f;
        var tools = new Stack(true) { Gap = gap };
        var order = Visible();
        int at = order.IndexOf(e);
        if (at >= 0 && order.Count > 1)
        {
            var prev = order[(at + order.Count - 1) % order.Count];
            var next = order[(at + 1) % order.Count];
            tools.Add(new Button("◀", () => Select(prev), 1.3f) { Size = new Vector2(btn, btn), Padding = Vector2.zero });
            tools.Add(new Button("▶", () => Select(next), 1.3f) { Size = new Vector2(btn, btn), Padding = Vector2.zero });
        }
        tools.Add(new Button("×", () => Select(null), 1.5f) { Size = new Vector2(btn, btn), Padding = Vector2.zero });

        var col = new Stack(false) { Gap = 0.05f, Width = SideW };
        col.Add(Hero(SideW, e, tools, false));
        const float blurbH = 0.3f;
        string about = e.Role is CustomRoles cr ? RoleStyles.Short(cr) : e.Blurb;
        bool blurb = about.Length > 0;
        bool words = edit && CanReword(e);
        const float wordsW = 0.95f;
        if (edit && MadeFields(e, SideW) is { } fields) col.Add(fields);
        else if (blurb)
        {
            var text = new Label(about, 1.2f) { Color = SubText, Width = SideW - (words ? wordsW + 0.06f : 0f), MaxLines = 2, MinFontSize = 0.8f, Align = Align.Start };
            if (words) col.Add(new Stack(true, text, WordsButton(e, wordsW, blurbH, 1.1f)) { Gap = 0.06f, Align = Align.Start });
            else col.Add(text);
        }

        float rowW = SideW - 0.18f;
        var rows = new Stack(false) { Gap = 0.06f, Width = rowW };
        _editor.Watch(e.Opts);
        Stack core = null;
        float coreW = rowW - 0.1f;
        foreach (var opt in e.Opts)
        {
            if (!opt.Shown) continue;
            int indent = Math.Max(0, opt.Depth - (e.IsRole ? 1 : 0));
            if (opt.IsText)
            {
                rows.Add(new Label(opt.Label, OptEditor.NarrowFont) { Bold = true, Width = rowW - indent * 0.2f, Color = opt.NameColor == Color.white ? SubText : MenuOpt.Readable(opt.NameColor), Align = Align.Start });
                continue;
            }
            bool inCore = opt == e.Chance || opt == e.Count;
            var r = _editor.NarrowRow(opt, edit, inCore ? coreW : rowW, inCore ? 0f : indent * 0.2f, null, !inCore);
            r.Align = Align.Start;
            if (!inCore) { rows.Add(r); continue; }
            if (core == null)
            {
                core = new Stack(false) { Gap = 0.06f, Width = coreW };
                rows.Add(new Box(core) { Size = new Vector2(rowW, 0f), Padding = new Vector2(0.05f, 0.07f), Color = Color.Lerp(e.Color, Color.black, 0.25f), Hollow = true });
            }
            core.Add(r);
            if (opt == e.Chance && edit)
            {
                _slider = new Slider(coreW, Frac(opt), v => SlideChance(e, v)) { Color = e.Color };
                core.Add(_slider);
            }
        }
        if (core != null && edit && e.Chance != null)
        {
            float qw = (coreW - 0.08f) / 2f;
            core.Add(new Stack(true,
                new Button("0%", () => SetChance(e, 0), 1.3f) { Size = new Vector2(qw, 0.32f) },
                new Button("100%", () => SetChance(e, 100), 1.3f) { Size = new Vector2(qw, 0.32f) }) { Gap = 0.08f });
        }
        string detail = e.IsRole ? e.Chance.Detail() : null;
        if (!string.IsNullOrEmpty(detail))
        {
            rows.Add(new Spacer(0.1f, 0.06f));
            rows.Add(new Label(detail, 1.3f) { Color = SubText, Width = rowW, Align = Align.Start });
        }
        _editor.Refresh();

        const float barH = 0.38f;
        var bar = new Stack(true) { Gap = gap, Align = Align.Start };
        bool share = CanShare(e);
        float bw = share ? (SideW - gap * 2f) / 3f : (SideW - gap) / 2f;
        if (edit)
        {
            _resetBtn = new Button(new Label(Tr("SettingsUI.Reset"), 1.2f) { TextAlign = TextAlignmentOptions.Center, Width = bw - 0.2f, MinFontSize = 0.8f, NoWrap = true }, () => ResetEntry(e)) { Size = new Vector2(bw, barH), Color = ResetColor(e) };
            _undoBtn = new Button(Tr("SettingsUI.Undo"), Undo, 1.2f) { Size = new Vector2(bw, barH), Color = UndoColor };
            bar.Add(_resetBtn).Add(_undoBtn);
            if (share) bar.Add(ShareButton(e, bw, barH, 1.2f));
        }

        float used = RoleHero.H + 0.05f + (edit ? barH + 0.1f : 0f) + (blurb ? blurbH + 0.05f : 0f);
        _sideList = new ScrollView(new Vector2(SideW, Math.Max(_sideH - used, 1f)), rows) { Tag = _tag + ":side:" + (e.Root?.Name ?? e.Title) };
        col.Add(_sideList);
        if (edit) col.Add(bar);
        return col;
    }

    private static readonly Color ShareColor = new(0.25f, 0.5f, 0.85f, 1f);

    internal static bool CanReword(RoleEntry e) => e?.Role is CustomRoles role && !TownOfHostL.Modules.CraftRoles.Is(role) && GameSettingMenuPatch.Available(ModGameOptionsMenu.WordsTab);

    private static Button WordsButton(RoleEntry e, float w, float h, float size)
        => new(new Label(Tr("SettingsUI.Reword"), size) { TextAlign = TextAlignmentOptions.Center, Width = w - 0.12f, MinFontSize = 0.75f, NoWrap = true }, () => Reword(e))
        { Size = new Vector2(w, h), Padding = new Vector2(0.04f, 0.02f), Color = WordsPage.TabColor };

    internal static void Reword(RoleEntry e)
    {
        if (e?.Role is not CustomRoles role) return;
        WordsPage.OpenRole(role.Key());
        GameSettingMenuPatch.Open(ModGameOptionsMenu.WordsTab);
    }

    private static Widget MadeFields(RoleEntry e, float w)
    {
        if (e.Role is not CustomRoles role || TownOfHostL.Modules.CraftRoles.Of(role) is not { } slot) return null;
        TextField Field(string kind, int max, string hint, float h)
        {
            var key = kind + slot.N;
            return new TextField(new Vector2(w, h), TownOfHostL.Modules.Craft.TextOf(key), hint)
            {
                MaxLength = max, FontSize = 1.25f, Align = Align.Start,
                OnChange = s => TownOfHostL.Modules.CraftRoles.Rename(slot, kind, s),
                OnSubmit = TextField.Blur,
                OnCancel = TextField.Blur,
            };
        }
        return new Stack(false,
            Field("role", TownOfHostL.Modules.Craft.MaxName, Tr("CraftRole.NameHint"), 0.32f),
            Field("roleinfo", TownOfHostL.Modules.CraftRoles.MaxInfo, Tr("CraftRole.InfoHint"), 0.32f)) { Gap = 0.05f, Align = Align.Start };
    }

    private static bool CanShare(RoleEntry e) => e?.Role is CustomRoles role && TownOfHostL.Modules.RoleShare.Available(role);

    private static Button ShareButton(RoleEntry e, float w, float h, float size)
        => new(new Label(Tr("SettingsUI.ShareRole"), size) { TextAlign = TextAlignmentOptions.Center, Width = w - 0.2f, MinFontSize = 0.8f, NoWrap = true }, () => ShareRole(e))
        { Size = new Vector2(w, h), Color = ShareColor };

    private static void ShareRole(RoleEntry e)
    {
        if (e?.Role is CustomRoles role) TownOfHostL.Modules.RoleShare.Send(role);
    }

    private Widget DetailPage(RoleEntry e)
    {
        bool edit = Editable;
        var back = new Button("<<", () => { _open = null; Rebuild(); }, 1.9f) { Size = new Vector2(0.7f, 0.5f) };
        var title = new Label(e.Title + (e.Role is CustomRoles tagged && RoleSet.OriginTag(tagged) is { Length: > 0 } tag ? $" <size=60%>{tag}</size>" : ""), 2.6f) { Bold = true, Color = e.Color };
        var head = new Stack(true, back, title) { Gap = 0.2f, Align = Align.Start };

        var rows = new Stack(false) { Gap = 0.1f, Width = W - 0.3f };
        string detail = e.IsRole ? e.Chance.Detail() : null;
        if (edit && MadeFields(e, W - 0.4f) is { } fields) rows.Add(fields);
        if (!string.IsNullOrEmpty(detail)) rows.Add(new Label(detail, 1.3f) { Color = SubText, Width = W - 0.4f, Align = Align.Start });
        else if (e.Blurb.Length > 0) rows.Add(new Label(e.Blurb, 1.3f) { Color = SubText, Width = W - 0.4f, Align = Align.Start });
        if (edit)
        {
            _resetBtn = new Button(Tr("SettingsUI.Reset"), () => ResetEntry(e), 1.35f) { Size = new Vector2(0f, 0.4f), MinSize = new Vector2(1.2f, 0.4f), Color = ResetColor(e) };
            _undoBtn = new Button(Tr("SettingsUI.Undo"), Undo, 1.35f) { Size = new Vector2(0f, 0.4f), MinSize = new Vector2(1.2f, 0.4f), Color = UndoColor };
            var btns = new Stack(true, _resetBtn, _undoBtn) { Gap = 0.1f, Align = Align.Start };
            if (CanShare(e)) btns.Add(ShareButton(e, 1.7f, 0.4f, 1.35f));
            if (CanReword(e)) btns.Add(WordsButton(e, 1.2f, 0.4f, 1.35f));
            rows.Add(btns);
        }
        _editor.Watch(e.Opts);
        float rowW = W - 0.3f;
        int k = 0;
        foreach (var opt in e.Opts)
        {
            if (!opt.Shown) continue;
            int indent = Math.Max(0, opt.Depth - (e.IsRole ? 1 : 0));
            if (opt.IsText)
            {
                rows.Add(new Label(opt.Label, OptEditor.FontSize) { Bold = true, Width = W - 0.4f, Color = opt.NameColor == Color.white ? SubText : MenuOpt.Readable(opt.NameColor), Align = Align.Start });
                k = 0;
                continue;
            }
            var r = _editor.Row(opt, edit, indent * 0.3f, null, rowW - OptEditor.PlatePad * 2f);
            rows.Add(OptEditor.Plated(r, rowW, k++));
        }
        _editor.Refresh();

        _list = new ScrollView(new Vector2(W, H - 0.62f), rows) { Tag = _tag + ":detail:" + (e.Root?.Name ?? e.Title) };
        return new Stack(false, head, _list) { Gap = 0.1f, Width = W };
    }

    private static string Join(string a, string b) => $"{a} › {b}";

    private static IEnumerable<(string title, Color color, IEnumerable<MenuOpt> opts)> PlainGroups()
    {
        if (VanillaGame.All.Count == 0) VanillaGame.Rebuild();
        string game = Tr("MenuCat.Game");
        var gameColor = GameSettingMenuPatch.CatColor(null);
        foreach (var g in SettingsPages.GameGroups())
            yield return (Join(game, g.Title), g.Color == Color.white ? gameColor : g.Color, g.Opts);

        string mode = SettingsPages.ModeTitle();
        var modeColor = SettingsPages.ModeColor();
        foreach (var g in SettingsPages.ModeGroups())
            yield return (Join(mode, g.Title), g.Color == Color.white ? modeColor : g.Color, g.Opts);

        var moderators = SettingsPages.ModeratorGroup();
        yield return (Join(Tr("MenuCat.Presets"), moderators.Title), moderators.Color, moderators.Opts);

        string general = Tr("MenuCat.ModMainSettings");
        var generalColor = GameSettingMenuPatch.CatColor(TabGroup.ModMainSettings);
        foreach (var g in SettingsPages.GeneralGroups())
            yield return (Join(general, g.Title), g.Color == Color.white ? generalColor : g.Color, g.Opts);

        foreach (var tab in RoleCatalog.Tabs)
        {
            string cat = Tr("MenuCat." + tab);
            foreach (var e in RoleCatalog.Of(tab))
                if (!e.IsRole) yield return (Join(cat, e.Title), e.Color, e.Opts);
        }
    }

    private static readonly string HighlightHex = "#" + TownOfHostL.Platform.HtmlColor.ToRgb(Highlight);

    private string MarkedLabel(MenuOpt opt)
    {
        string marked = SettingsSearch.Mark(opt.PlainLabel, _tokens, HighlightHex);
        return marked == null ? null : Utils.ColorString(MenuOpt.Readable(opt.NameColor), marked);
    }

    private Widget SearchPage()
    {
        HitCount = 0;
        bool edit = Editable;
        float colW = W - 0.3f;
        var col = new Stack(false) { Gap = 0.08f, Width = colW };
        var watch = new List<MenuOpt>();
        var named = new List<(int rank, List<Widget> rows)>();
        var others = new List<Widget>();
        string asked = SettingsSearch.Normalize(_query);

        foreach (var (title, color, opts) in PlainGroups())
        {
            string context = SettingsSearch.Haystack(title);
            Stack rows = null;
            foreach (var opt in opts)
            {
                if (opt.IsText || !opt.Shown) continue;
                string hay = SettingsSearch.Haystack(opt);
                if (!SettingsSearch.AllIn(_tokens, hay + "\n" + context)) continue;
                if (rows == null)
                {
                    rows = new Stack(false) { Gap = 0.06f, Width = colW, Align = Align.Start };
                    rows.Add(new Label(title, 1.7f) { Color = MenuOpt.Readable(color), Bold = true, Width = colW - 0.1f, Align = Align.Start });
                }
                watch.Add(opt);
                var r = _editor.Row(opt, edit, 0.25f + opt.Depth * 0.2f, null, colW - OptEditor.PlatePad * 2f, MarkedLabel(opt));
                rows.Add(OptEditor.Plated(r, colW, rows.Children.Count - 1));
                HitCount++;
            }
            if (rows != null) col.Add(rows);
        }

        foreach (var tab in RoleCatalog.Tabs)
        {
            foreach (var e in RoleCatalog.Of(tab))
            {
                if (!e.IsRole || !e.Listed) continue;
                string nameHay = SettingsSearch.Haystack(e.Title) + "\n" + SettingsSearch.Haystack(e.Root.Name);
                var hay = new StringBuilder(nameHay).Append('\n').Append(SettingsSearch.Haystack(e.Blurb));
                foreach (var opt in e.Opts) hay.Append('\n').Append(SettingsSearch.Haystack(opt));
                if (!SettingsSearch.AllIn(_tokens, hay.ToString())) continue;
                HitCount++;
                bool nameHit = SettingsSearch.AnyIn(_tokens, nameHay);
                var to = others;
                if (nameHit)
                {
                    string title = SettingsSearch.Normalize(e.Title);
                    named.Add((title == asked ? 0 : title.StartsWith(asked, StringComparison.Ordinal) ? 1 : 2, to = new List<Widget>()));
                }
                var card = HitCard(e, colW);
                card.Align = Align.Start;
                to.Add(card);
                watch.AddRange(e.Opts);
                const float under = 0.2f;
                float subW = colW - under;
                int k = 0;
                foreach (var opt in e.Opts)
                {
                    if (opt.IsText || !opt.Shown) continue;
                    bool hit = SettingsSearch.AnyIn(_tokens, SettingsSearch.Haystack(opt));
                    if (!nameHit && !hit) continue;
                    var r = _editor.Row(opt, edit, 0.2f + Math.Max(0, opt.Depth - 1) * 0.2f, null, subW - OptEditor.PlatePad * 2f, hit ? MarkedLabel(opt) : null);
                    to.Add(new Stack(true, new Spacer(under, 0.1f), OptEditor.Plated(r, subW, k++)) { Gap = 0f, Align = Align.Start });
                }
            }
        }

        for (int rank = 2; rank >= 0; rank--)
            for (int i = named.Count - 1; i >= 0; i--)
                if (named[i].rank == rank) col.Children.InsertRange(0, named[i].rows);
        col.Children.AddRange(others);
        if (HitCount == 0)
            col.Add(new Label(string.Format(Tr("MenuSearch.NoHit"), _query), 1.6f) { Color = SubText, Width = W - 0.4f, TextAlign = TextAlignmentOptions.Center });
        else
            col.Children.Insert(0, new Label(string.Format(Tr("MenuSearch.Result"), _query, HitCount), 1.3f) { Color = SubText, Width = W - 0.4f, Align = Align.Start });
        _editor.Watch(watch);
        _editor.Refresh();
        _list = new ScrollView(new Vector2(W, H), col) { Tag = $"{_tag}:search:{_query}" };
        return _list;
    }

    private int _madeSeen = RoleCatalog.Version;

    public void Tick()
    {
        Pump();
        if (_madeSeen != RoleCatalog.Version && !TextField.Typing)
        {
            _madeSeen = RoleCatalog.Version;
            Rebuild();
        }
        if (_sideDirty)
        {
            _sideDirty = false;
            if (_hover == null || _hover != _sideShown) RefreshSide();
        }
        if (_pendingSide && !Input.GetMouseButton(0) && Input.touchCount == 0)
        {
            _pendingSide = false;
            RefreshSide();
        }
        if (!SideEdit || _hover?.Chance == null || !Input.GetMouseButtonDown(1) || !Editable || !_screen.Root.gameObject.activeInHierarchy) return;
        Toggle(_hover);
    }
}
