// Based on https://github.com/haru03741-glitch/More-Roles-Plus src/Options/RoleBrowser.cs (GPL-3.0),
// which is based on https://github.com/Dolly1016/Nebula-Public NebulaPluginNova/Configuration/NebulaSettingMenu.cs (GPL-3.0)
using System;
using System.Collections.Generic;
using System.Text;
using TMPro;
using TownOfHostL.Roles.Core;
using UnityEngine;

namespace TownOfHostL.SettingsUI;

// 役職の欄 1 つ分。役職 (出現率の項目と、その下に連なる項目) か、役職でない設定のまとまり (見出しから次の見出しまで)。
internal sealed class RoleEntry
{
    public TabGroup Tab;
    public CustomRoles? Role;
    public OptionItem Root;          // 役職の出現率の項目 (役職でなければ null)
    public string Title = "";
    public string Blurb = "";        // 1 行の説明
    public Color Color = Color.white;
    public readonly List<MenuOpt> Opts = new();   // 先頭から順に行になる項目 (役職の欄では先頭が出現率)
    public MenuOpt Chance, Count;

    public bool IsRole => Chance != null;

    // 一覧に出すか。役職は今のモードで出す物、まとまりは出る行が 1 つでもある物
    public bool Listed => IsRole ? MenuOpt.IsEnabled(Root) : Opts.Exists(o => !o.IsText && o.Shown);

    // 出る役職か (出現率が 0 でなく、人数も 0 でない)
    public bool On => Chance != null && Chance.Item.GetInt() > 0 && (Count == null || Count.Item.GetInt() > 0);

    // 出ない役職は OFF だけ。出る役職は出現率と人数 (人数は項目の書式のまま「1人」など)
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

// 役職の出現率の行。名前は役職名ではなく「出現率」にする
internal sealed class ChanceOpt : MenuOpt
{
    public ChanceOpt(OptionItem item) : base(item) { }
    public override string Label => Translator.GetString("RoleBrowser.Chance");
    public override string PlainLabel => Label;
}

// 区分 (TabGroup) ごとの役職の欄の一覧。構造は変わらないので 1 度だけ組む (画面を閉じる時に捨てる)
internal static class RoleCatalog
{
    public static readonly TabGroup[] Tabs =
    {
        TabGroup.ImpostorRoles, TabGroup.MadmateRoles, TabGroup.CrewmateRoles,
        TabGroup.NeutralRoles, TabGroup.UnitRoles, TabGroup.Addons,
    };

    private static readonly Dictionary<TabGroup, List<RoleEntry>> Cache = new();

    public static void Clear() => Cache.Clear();

    public static bool IsRoleTab(TabGroup tab) => Array.IndexOf(Tabs, tab) >= 0;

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
            // 役職のすぐ後ろの、親の付いていない設定 (ライトの視界・サングラスの視界など) は、その役職のカードに入れる。
            // 見出しの無い「属性 N 件」のカードを、役職の間にばらばらに作らない
            if (group == null && lastRole != null && o is not TextOptionItem && !o.IsHeader)
            {
                AddTree(lastRole, o);
                continue;
            }
            lastRole = null;
            // 役職でない親の無い項目: 見出し (文字の項目・IsHeader の項目) で新しいまとまりを始める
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

// 役職の一覧と細かい欄。設定画面の役職の区分 (インポスター・マッドメイト・クルー・第三陣営・ユニット・属性) と検索の結果が 1 つずつ持つ。
// 一覧 = 左に役職のカード (持ち味ごとの見出しで分けて 2 列)・右にカードの要約か編集の欄。カードを押すと右の欄で編集し、カードの左の帯を押すと出す/止める。
// 上の絵の札で持ち味を 1 つに絞れる。「出る役職」の一覧では、陣営ごとの見出しで今出る役職だけを並べる。
// 検索の間 = 語に当たる設定を、まとまりごとの行と役職のカードで並べる (カードを押すと細かい頁)。
// 値を変えられるのは CanEdit が真の間だけ (それ以外は値の文だけ出す)。
internal sealed class RoleBrowser
{
    private static readonly Color Gray = new(0.42f, 0.42f, 0.45f, 1f);
    private static readonly Color SubText = new(0.78f, 0.8f, 0.86f, 1f);
    private static readonly Color Highlight = new(1f, 0.88f, 0.4f, 1f);
    private const float ChipH = 0.36f;
    private const float CardGap = 0.07f, HeadH = 0.27f, StyleH = 0.34f;
    private const int SortCount = 3;   // 0 = 持ち味ごと・1 = 出現率の高い順・2 = 名前
    private const int SummaryLines = 10;

    private readonly float W, H, ListW, SideW, CardW;
    private readonly string _tag;
    private readonly OptEditor _editor;

    // 絞り込みと並べ替えの札を一覧の外 (設定画面の左の列の下) に出す置き場 (null = 一覧の上)
    public UiScreen ChipScreen;

    // 開き直しても残す
    private TabGroup _team = TabGroup.ImpostorRoles;
    private bool _active;        // 「出る役職」の一覧 (全部の陣営から、今出る役職だけ)
    private readonly HashSet<RoleEntry> _kept = new();   // 「出る役職」を開いた後に止めた物 (押し間違えを戻せるよう、開き直すまで並べておく)
    private RoleStyle? _style;   // 絞り込んでいる持ち味 (null = 全部)
    private static readonly Dictionary<CustomRoles, int> LastChance = new();   // 止める前の出現率 (もう一度出す時に戻す)
    private int _sort;
    private int _bulkChance = 50, _bulkCount = 1;

    private UiScreen _screen;
    // 開いている物 (null = 無し)。一覧では右の欄で編集している物 (一覧はそのまま)、検索の結果から開いた時は細かい頁
    private RoleEntry _open;
    private RoleEntry _hover;  // 右に要約を出している物
    private Holder _side;
    private float _sideH;
    private ScrollView _list, _sideList;
    private readonly List<RoleCard> _cards = new();
    private readonly List<(Label label, Func<string> text)> _heads = new();   // 見出しの字 (出す役職の数が入る)
    private readonly List<(RoleEntry e, Button card, Label values, Label name)> _hits = new();   // 検索の結果のカード
    private bool _growIn;   // 次に組んだ一覧のカードを下から上げ、出現率の棒を 0 から伸ばす (区分を開いた時)
    private readonly List<RoleEntry> _listed = new();   // 一覧に並べている役職の欄 (外で値が変わった時に並びが変わったかを比べる)
    private Button _resetBtn, _undoBtn;
    private Slider _slider;
    private MenuOpt _slideOpt;
    private float _slideAt;
    private bool _pendingSide;   // つまみを引いている間に出る行が変わった (離したら右の欄を作り直す)
    private bool _sideDirty;     // 当てた物が変わった (次の Tick で右の欄を書き直す)
    private RoleEntry _sideShown;   // 右の欄に今出している要約の役職 (同じ物なら書き直さない)
    private string _query = "";
    private string[] _tokens = Array.Empty<string>();

    // 検索の結果の件数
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

    // 画面に付ける (前の画面の物は捨てる)。新しく開いた時は 1 枚目から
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

    // 区分と検索の語を決めて組み直す (検索の語を打ち進めた時は開いている細かい頁を閉じない)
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

    // ---- 組み立て ----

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
        // カードを作り直すと「外れた」が届かないので、当てている物は忘れる (カーソルが乗っていれば、新しいカードに当て直しが来る)
        _hover = null;
        ChipScreen?.Clear();
        _parts.Clear();
        _nextPart = 0;
        _screen.Set(_open != null && !SideEdit ? DetailPage(_open) : Searching ? SearchPage() : ListPage());
        if (_growIn)
        {
            _growIn = false;
            // 上から順に少しずつ遅らせる (見えている所だけ・全部で 0.3 秒ほど・操作は待たせない)
            for (int i = 0; i < _cards.Count && i < 16; i++)
            {
                float delay = i / 2 * 0.025f;
                _cards[i].RiseIn(delay);
                _cards[i].GrowIn(delay);
            }
        }
    }

    // 一覧 = 役職を押すと右の欄で編集する (頁を切り替えない)。検索の結果から開いた時は細かい頁
    private bool SideEdit => !Searching;

    // 項目の出入り (ほかの項目の値で出る行) が変わった: 右の欄で編集中なら右の欄だけ作り直す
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
        // 見出しごとのまとまり (持ち味か陣営)。並べ替えている時・1 つに絞っている時は見出しを置かない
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
        // 見える所だけ先に作り、残りは次のフレームから少しずつ足す (役職の多い陣営でも、押した時に引っ掛からない)。
        // 前に下の方までスクロールしていた時は、その位置を出せるよう全部作る
        _listTag = $"{_tag}:{(_active ? "active" : _team)}:{_sort}:{_style}:{Compact}";
        int firstParts = ScrollView.RememberedY(_listTag) > 0.01f ? int.MaxValue : Compact ? 13 : 8;
        while (_nextPart < _parts.Count && _nextPart < firstParts) cards.Add(_parts[_nextPart++]());
        if (visible.Count == 0)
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

    // 一覧の行 (見出しか、横に並ぶ 2 枚のカード) の作り方。_nextPart から先はまだ作っていない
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
        // 足す時も左に揃うよう、幅の決まった箱に入れる
        return new Stack(false, line) { Width = CardW };
    }

    // まだ作っていない行を足す。1 フレームに 1 回だけ、前の回に掛かった時間から行の数を決める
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

    // ---- 見出し (持ち味・陣営) ----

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
        _ => VanillaArt.Cog,
    };

    // 持ち味の絵の札 (1 列)。押すとその持ち味だけを並べ、もう一度押すと全部へ戻る。種類が少ない陣営では出さない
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

    // 並べ替えと、カードの詳しさの札 (幅いっぱいの札を縦に並べる)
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
            // 持ち味ごと: 役職でない共通の設定は最後へ。同じ持ち味の中は登録の順
            if (_sort == 0) c = (x.IsRole ? (int)StyleOf(x) : int.MaxValue).CompareTo(y.IsRole ? (int)StyleOf(y) : int.MaxValue);
            else if (_sort == 1) c = (y.IsRole ? y.Chance.Item.GetInt() : -1).CompareTo(x.IsRole ? x.Chance.Item.GetInt() : -1);
            else if (_sort == 2) c = string.CompareOrdinal(SettingsSearch.Normalize(x.Title), SettingsSearch.Normalize(y.Title));
            return c != 0 ? c : order[x].CompareTo(order[y]);
        });
        return list;
    }

    // 出ない役職は縁も名前もほぼ灰色にする (陣営の色が残ると、出る役職と見分けにくい)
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

    // カードの右上の点: 初期値から変えた項目があるか (出現率は初期値が 0 = 出ないので縁の色で分かる → 数えない)
    private static bool DetailChanged(RoleEntry e)
    {
        foreach (var o in e.Opts)
            if (o != e.Chance && o.Changed) return true;
        return false;
    }

    // 人数の人形を小さく 15 人まで並べるか、大きく 3 人まで並べて残りは数字にするか (手元の設定)
    private static bool CompactMeter => Main.CompactCrewMeter.Value;

    // 検索の結果のカード (幅いっぱい・説明つき)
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

    // 出す/止めるを切り替える。止める前の出現率を覚えておき、もう一度出す時はそこへ戻す (覚えが無ければ最大)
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
            // 出現率があっても人数が 0 なら出ない → 1 人にする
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
            // もう一度押すと閉じる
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

    // ---- 右の欄 ----

    // 当てた物の要約を右に出す (右の欄で編集している間は編集のまま)
    // 当てた/外れた時の本編の通知の中で画面を作り直さない: 右の欄は次の Tick で書き直す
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

    // 右の欄で編集する物を選ぶ (null = 選びを外して、まとめて変える札へ)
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
        // 何をする役職かを先に、今の設定を後に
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

    // ---- 今の配役の内訳 (「出る役職」で何も選んでいない時の右の欄) ----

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

    // ---- 区分ぜんぶを一度に変える (何も選んでいない時の右の欄) ----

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

    // まとめて変える: 今の区分の札で見えている役職を全部 (変える前を 1 回分覚える)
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

    // 最後の 1 回の操作を戻す (行の 1 押し・まとめて変える・既定に戻す。ほかの頁と共通)
    private void Undo()
    {
        if (!OptHistory.Any || !Editable) return;
        OptEditor.Busy++;
        try { OptHistory.Undo(); }
        finally { OptEditor.Busy--; }
        AfterEdit(null);
        RefreshView();
    }

    // 開いている欄の項目を全部既定へ (1 回の取り消しで戻る)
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

    // 右の欄の 0% / 100% (1 回の取り消しで戻る)
    private void SetChance(RoleEntry e, int value)
    {
        var opt = e.Chance;
        if (opt == null || !Editable) return;
        int index = opt.IndexForInput(value.ToString());
        if (index < 0 || !SetIndex(opt, index)) return;
        AfterEdit(opt);
        RefreshView();
    }

    // 番号を書いて取り消しの履歴に積む。変わったら true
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

    // 出現率のつまみ (右の欄で役職を編集している間だけ)。引いて変えた値は ± と同じ道で後始末する
    private float SlideChance(RoleEntry e, float v)
    {
        var opt = e.Chance;
        if (opt == null) return v;
        if (!Editable) return Frac(opt);
        // 引いている間は毎フレーム来る。1 回引く間の変更は取り消し 1 段にまとめる (離して間が空いたら次の段)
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
        // 出る行が変わった (出現率が 0 をまたいだ): つまみを引いている間は作り直さず、離してから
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
        // プリセットとゲームモードは出る設定がまるごと変わる
        if (opt?.Item is PresetOptionItem || opt?.Item == Options.GameMode) Rebuild();
    }

    // 編集の欄の「初期値」「元に戻す」の色と、出現率のつまみを今の値に
    private void RefreshSideControls()
    {
        if (_open == null) return;
        _resetBtn?.SetColor(ResetColor(_open));
        _undoBtn?.SetColor(UndoColor);
        if (_slider != null && _open.Chance != null) _slider.Show(Frac(_open.Chance));
    }

    // カードの値と縁の色だけを今の値に (作り直さない)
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
            // 字はゲーム側へ写すたびに費用が掛かるので、変わったカードだけ書く
            if (values.Built)
            {
                string v = CardValues(e);
                if (v != values.Content) values.SetText(v);
                values.Built.color = on ? Color.white : Gray;
            }
            if (name.Built) name.Built.color = NameColor(e);
        }
    }

    // 外 (ほかの頁・プリセット・コマンド・取り消し) で値を変えた後。並びが変わっていれば組み直し、そうでなければ値だけ書き直す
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
            // 右の欄は出る行が変わっていれば作り直し、そうでなければ行の字とボタンとつまみだけ
            if (_open != null && _side != null && !_editor.ShownChanged())
            {
                _editor.Refresh();
                RefreshSideControls();
            }
            else RefreshSide();
        }
    }

    // ---- 右の欄で編集 ----

    private Widget SideEditor(RoleEntry e)
    {
        _slider = null;
        bool edit = Editable;
        const float btn = 0.36f, gap = 0.05f;
        // 見出しの左上: 前後の欄・閉じる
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
        // 何をする役職かの 1 行を見出しのすぐ下に (長い説明は設定の行の後ろ)。1 行に収まるよう縮める
        const float blurbH = 0.3f;
        string about = e.Role is CustomRoles cr ? RoleStyles.Short(cr) : e.Blurb;
        bool blurb = about.Length > 0;
        if (blurb) col.Add(new Label(about, 1.2f) { Color = SubText, Width = SideW, MaxLines = 2, MinFontSize = 0.8f, Align = Align.Start });

        // 項目の行 (多い時はこの中だけスクロール)。出現率と人数は役職の色の枠にまとめ、0% / 100% のボタンを添える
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
        // 役職の説明は設定の行の後 (先に置くと、出現率と設定がスクロールの下へ押し出される)
        string detail = e.IsRole ? e.Chance.Detail() : null;
        if (!string.IsNullOrEmpty(detail))
        {
            rows.Add(new Spacer(0.1f, 0.06f));
            rows.Add(new Label(detail, 1.3f) { Color = SubText, Width = rowW, Align = Align.Start });
        }
        _editor.Refresh();

        // 下の段: 初期値に戻す・元に戻す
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
        // 値を変えて作り直しても同じ所を見せる (欄ごとの位置)
        _sideList = new ScrollView(new Vector2(SideW, Math.Max(_sideH - used, 1f)), rows) { Tag = _tag + ":side:" + (e.Root?.Name ?? e.Title) };
        col.Add(_sideList);
        if (edit) col.Add(bar);
        return col;
    }

    // ---- 役職の説明をロビーに送る (ホストだけ・/r 役職名 と同じ物を全員へ) ----

    private static readonly Color ShareColor = new(0.25f, 0.5f, 0.85f, 1f);

    private static bool CanShare(RoleEntry e) => e?.Role is CustomRoles role && TownOfHostL.Modules.RoleShare.Available(role);

    private static Button ShareButton(RoleEntry e, float w, float h, float size)
        => new(new Label(Tr("SettingsUI.ShareRole"), size) { TextAlign = TextAlignmentOptions.Center, Width = w - 0.2f, MinFontSize = 0.8f, NoWrap = true }, () => ShareRole(e))
        { Size = new Vector2(w, h), Color = ShareColor };

    private static void ShareRole(RoleEntry e)
    {
        if (e?.Role is CustomRoles role) TownOfHostL.Modules.RoleShare.Send(role);
    }

    // ---- 細かい頁 (検索の結果から開く) ----

    private Widget DetailPage(RoleEntry e)
    {
        bool edit = Editable;
        var back = new Button("<<", () => { _open = null; Rebuild(); }, 1.9f) { Size = new Vector2(0.7f, 0.5f) };
        var title = new Label(e.Title, 2.6f) { Bold = true, Color = e.Color };
        var head = new Stack(true, back, title) { Gap = 0.2f, Align = Align.Start };

        var rows = new Stack(false) { Gap = 0.1f, Width = W - 0.3f };
        string detail = e.IsRole ? e.Chance.Detail() : null;
        if (!string.IsNullOrEmpty(detail)) rows.Add(new Label(detail, 1.3f) { Color = SubText, Width = W - 0.4f, Align = Align.Start });
        else if (e.Blurb.Length > 0) rows.Add(new Label(e.Blurb, 1.3f) { Color = SubText, Width = W - 0.4f, Align = Align.Start });
        if (edit)
        {
            _resetBtn = new Button(Tr("SettingsUI.Reset"), () => ResetEntry(e), 1.35f) { Size = new Vector2(0f, 0.4f), MinSize = new Vector2(1.5f, 0.4f), Color = ResetColor(e) };
            _undoBtn = new Button(Tr("SettingsUI.Undo"), Undo, 1.35f) { Size = new Vector2(0f, 0.4f), MinSize = new Vector2(1.2f, 0.4f), Color = UndoColor };
            var btns = new Stack(true, _resetBtn, _undoBtn) { Gap = 0.1f, Align = Align.Start };
            if (CanShare(e)) btns.Add(ShareButton(e, 2.2f, 0.4f, 1.35f));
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

    // ---- 検索 ----

    private static string Join(string a, string b) => $"{a} › {b}";

    // 役職でない設定のまとまり (見出し・色・項目): ゲームの頁・全般の頁・役職の区分の共通の設定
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

    // 検索の結果の行の名前: 語に当たった所だけ色を付ける (名前全体を塗ると、どの行も同じ色になって目印にならない)。
    // 名前に当たらず、見出しや内部の名前で当たった行は、ふだんの名前のまま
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
        // 名前に当たった役職をいちばん上に、次に役職でない設定、最後に説明や設定の名前で当たった役職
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
                // 名前・説明・設定の名前のどれかに当たれば出す
                string nameHay = SettingsSearch.Haystack(e.Title) + "\n" + SettingsSearch.Haystack(e.Root.Name);
                var hay = new StringBuilder(nameHay).Append('\n').Append(SettingsSearch.Haystack(e.Blurb));
                foreach (var opt in e.Opts) hay.Append('\n').Append(SettingsSearch.Haystack(opt));
                if (!SettingsSearch.AllIn(_tokens, hay.ToString())) continue;
                HitCount++;
                // 役職の名前に当たった時はその設定を全部、そうでなければ当たった設定だけ
                bool nameHit = SettingsSearch.AnyIn(_tokens, nameHay);
                var to = others;
                if (nameHit)
                {
                    // 名前がぴったり → 頭から合う → 途中で合う、の順
                    string title = SettingsSearch.Normalize(e.Title);
                    named.Add((title == asked ? 0 : title.StartsWith(asked, StringComparison.Ordinal) ? 1 : 2, to = new List<Widget>()));
                }
                var card = HitCard(e, colW);
                card.Align = Align.Start;
                to.Add(card);
                watch.AddRange(e.Opts);
                // 役職の設定の行は、カードの下に一段下げた地で並べる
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
        _list = new ScrollView(new Vector2(W, H), col);
        return _list;
    }

    // ---- 毎フレーム (開いている間だけ) ----

    public void Tick()
    {
        Pump();
        // 1 枚のカードの中で左の帯と右側をまたぐと「外れた → 当たった」が続けて来る。当てている役職が同じなら書き直さない
        if (_sideDirty)
        {
            _sideDirty = false;
            if (_hover == null || _hover != _sideShown) RefreshSide();
        }
        // つまみを離したら、出る行が変わっていた右の欄を作り直す
        if (_pendingSide && !Input.GetMouseButton(0) && Input.touchCount == 0)
        {
            _pendingSide = false;
            RefreshSide();
        }
        // カードに当てている間の右クリック = 左の帯を押すのと同じ (出す/止める) (値を変えられる時だけ)
        if (!SideEdit || _hover?.Chance == null || !Input.GetMouseButtonDown(1) || !Editable || !_screen.Root.gameObject.activeInHierarchy) return;
        Toggle(_hover);
    }
}
