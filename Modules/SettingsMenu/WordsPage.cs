using System;
using System.Collections.Generic;
using System.Linq;
using TMPro;
using UnityEngine;
using TownOfHostL.Modules;
using Object = UnityEngine.Object;

namespace TownOfHostL.SettingsUI;

internal static class WordsPage
{
    public static readonly Color TabColor = new(1f, 0.72f, 0.42f);

    private static float H => PageLook.H;
    private const float W = 6.3f, Inner = W - 0.2f, ListW = Inner - 0.1f;
    private const float TabH = 0.4f, BarH = 0.4f, Pad = 0.1f, StatusH = 0.28f, RowH = 0.5f;
    private const int MaxRows = 40;
    private static readonly Color SubText = new(0.78f, 0.8f, 0.86f, 1f), Gold = new(1f, 0.82f, 0.2f, 1f), Dim = new(0.42f, 0.42f, 0.45f, 1f);
    private static readonly Color Green = new(0.45f, 0.9f, 0.55f), Blue = new(0.4f, 0.75f, 1f), Red = new(1f, 0.45f, 0.45f);

    private enum Kind { Roles, Intro, Others, Changed }

    private static readonly string[] IntroTexts = { "Intro.CrewTitle", "Intro.ImpostorTitle", "Neutral", "NeutralInfo", "Madmate", "Impostor", "IntroTeamLabel.Not", "Intro.SuddenTitle", "SuddenDeathIntro" };
    private const string ShortEnd = "Info", LongEnd = "InfoLong";

    private static GameObject _root;
    private static UiScreen _screen;
    private static IntPtr _menu;
    private static Kind _kind;
    private static string _query = "", _status = "", _editing, _text = "";
    private static string _role;
    private static readonly Dictionary<string, string> _parts = new();
    private static bool _bad;

    public static bool Built => _root && _screen != null && _screen.Alive;

    public static void Forget()
    {
        _screen?.Clear();
        _screen = null;
        if (_root) Object.Destroy(_root);
        _root = null;
        _menu = IntPtr.Zero;
        _query = _status = _text = "";
        _editing = _role = null;
        _parts.Clear();
    }

    public static void Build(GameOptionsMenu m)
    {
        if (Built && m && _menu == m.Pointer) { Refresh(); return; }
        var opened = _role;
        Forget();
        if (opened != null) OpenRole(opened);
        if (!m || !UiAssets.Box) return;
        for (int i = 0; i < m.transform.childCount; i++)
        {
            var c = m.transform.GetChild(i);
            if (c.name != "CloseButton") c.gameObject.SetActive(false);
        }
        _root = Widget.Node("Tohl_wordspage", m.transform, m.gameObject.layer);
        PageLook.Place(_root);
        _root.AddComponent<UnityEngine.Rendering.SortingGroup>().sortingOrder = 5;
        SettingsCover.Add(_root);
        _menu = m.Pointer;
        _screen = new UiScreen(_root.transform) { MaxWidth = W, BaseOrder = 1 };
        Refresh();
    }

    public static void Show() { if (Built) Refresh(); }

    private static void Refresh()
    {
        if (Built) _screen.Set(new Layers(W, H).Add(_role != null ? RoleView() : _editing != null ? EditView() : ListView(), 0f, 0f));
    }

    private static SupportedLangs LangOf(string key) => RoleOf(key) == key ? Translator.RoleNameLang : Translator.EditLang;

    private static Widget ListView()
    {
        float tw = (Inner - 0.3f) / 4f, h = H - TabH - BarH - Pad * 2;
        var tabs = new Stack(true) { Gap = 0.1f };
        foreach (var k in new[] { Kind.Roles, Kind.Intro, Kind.Others, Kind.Changed })
        {
            var v = k;
            bool on = v == _kind;
            tabs.Add(Btn(Tr("WordsPage." + v), tw, TabH, on ? TabColor : Dim, () => { _kind = v; _status = ""; }, on ? Color.Lerp(Color.black, TabColor, 0.25f) : null));
        }
        const float findW = 1f, folderW = 1.35f;
        var search = new TextField(new Vector2(Inner - findW - folderW - 0.2f, BarH), _query, Tr("WordsPage.Hint")) { MaxLength = 40, OnChange = s => _query = s ?? "", OnSubmit = () => Act(TextField.Blur), OnCancel = TextField.Blur };
        var bar = new Stack(true, search,
            Btn(Tr("WordsPage.Find"), findW, BarH, Green, TextField.Blur),
            Btn(Tr("PresetPage.OpenFolder"), folderW, BarH, Dim, OpenFolder)) { Gap = 0.1f };
        var page = new Stack(false, tabs, bar) { Gap = Pad, Width = W, Align = Align.Start };

        var found = Find(out int total);
        string status = _status.Length > 0 ? _status
            : Translator.Refused.Count > 0 && _kind == Kind.Changed ? string.Format(Tr("WordsPage.Refused"), Translator.Refused.Count)
            : total > found.Count ? string.Format(Tr("WordsPage.More"), total - found.Count)
            : total == 0 ? Tr(_kind == Kind.Others && _query.Trim().Length == 0 ? "WordsPage.TypeFirst" : _kind == Kind.Changed ? "WordsPage.NoChange" : "WordsPage.NotFound") : "";
        if (status.Length > 0)
        {
            page.Add(new Label(status, 1.35f) { Color = Gold, Width = Inner, MaxLines = 2, MinFontSize = 0.9f });
            h -= StatusH + Pad;
        }
        var list = new Stack(false) { Gap = 0.06f, Width = ListW, Align = Align.Start };
        if (_kind == Kind.Changed)
        {
            var tokens = SettingsSearch.Tokens(_query);
            if (Translator.Refused.Count > 1)
                list.Add(Btn(Tr("WordsPage.BackAll"), ListW, 0.36f, Blue, () => { var why = Translator.DropRefused(); _status = why ?? Tr("WordsPage.BackAllDone"); }));
            foreach (var (key, why, _) in Translator.Refused.Where(r => tokens.Length == 0 || SettingsSearch.AllIn(tokens, SettingsSearch.Haystack(Title(r.Key) + "\n" + r.Key))).Take(MaxRows)) list.Add(Row(key, why.ToString()));
        }
        foreach (var key in found) list.Add(Row(key, null));
        page.Add(new ScrollView(new Vector2(W, h), new Stack(true, new Spacer(0.1f, 0.01f), list) { Gap = 0f, Align = Align.Start }) { Tag = "words" + _kind });
        return page;
    }

    private static List<string> Find(out int total)
    {
        IEnumerable<string> keys = _kind == Kind.Changed ? Translator.ChangedKeys(Translator.EditLang).Union(Translator.ChangedKeys(Translator.RoleNameLang)).Where(k => Translator.IsChanged(k, LangOf(k))) : Translator.AllKeys.Where(k => KindOf(k) == _kind);
        var tokens = SettingsSearch.Tokens(_query);
        if (tokens.Length > 0) keys = keys.Where(k => SettingsSearch.AllIn(tokens, SettingsSearch.Haystack(Title(k) + "\n" + string.Join("\n", (_kind == Kind.Roles ? PartsOf(k) : new[] { k }).Select(TextsOf)) + "\n" + k)));
        else if (_kind == Kind.Others) keys = Enumerable.Empty<string>();
        var all = (_kind == Kind.Intro ? keys.OrderBy(k => Array.IndexOf(IntroTexts, k) is var i && i < 0 ? IntroTexts.Length : i) : keys).ToList();
        total = all.Count;
        return all.Count > MaxRows ? all.GetRange(0, MaxRows) : all;
    }

    private static string TextsOf(string k) => Translator.GetString(k, LangOf(k)).RemoveHtmlTags() + (Translator.IsChanged(k, LangOf(k)) ? "\n" + Translator.Original(k, LangOf(k)).RemoveHtmlTags() : "");

    private static Kind KindOf(string key)
    {
        if (IsIntro(key)) return Kind.Intro;
        if (RoleOf(key) is not { } role) return Kind.Others;
        return role == key ? Kind.Roles : Kind.Changed;
    }

    private static bool IsIntro(string key) => Array.IndexOf(IntroTexts, key) >= 0
        || key.StartsWith("Team", StringComparison.Ordinal) && LangGuard.IsRoleName(key[4..]);

    private static IEnumerable<string> PartsOf(string role) => new[] { role, role + ShortEnd, role + LongEnd }.Where(Translator.HasString);

    private static string RoleOf(string key)
    {
        var role = key.EndsWith("InfoLong", StringComparison.Ordinal) ? key[..^8] : key.EndsWith("Info", StringComparison.Ordinal) ? key[..^4] : key;
        return LangGuard.IsRoleName(role) && Translator.HasString(role + "Info") ? role : null;
    }

    private static string Title(string key)
    {
        if (IsIntro(key) && Translator.HasString("WordsPage.At." + key)) return Tr("WordsPage.At." + key);
        if (IsIntro(key)) return string.Format(Tr("WordsPage.At.Team"), Translator.GetString(key[4..], Translator.RoleNameLang).RemoveHtmlTags());
        if (RoleOf(key) is not { } role) return Translator.GetString(key, LangOf(key)).RemoveHtmlTags();
        var name = Translator.GetString(role, Translator.RoleNameLang).RemoveHtmlTags();
        return role == key ? name : name + " - " + Tr(key.EndsWith("Long", StringComparison.Ordinal) ? "WordsPage.Long" : "WordsPage.Short");
    }

    private static string OneLine(string s, int max)
    {
        s = s.RemoveHtmlTags().Replace("\n", " ").Trim();
        return s.Length > max ? s[..max] + "…" : s;
    }

    private static Widget Row(string key, string refused)
    {
        const float editW = 0.85f, backW = 0.95f;
        bool role = RoleOf(key) == key, whole = role && _kind == Kind.Roles, intro = !role && IsIntro(key);
        bool changed = refused != null || (whole ? PartsOf(key).Any(k => Translator.IsChanged(k, LangOf(k))) : Translator.IsChanged(key, LangOf(key)));
        var row = new Layers(ListW, RowH);
        row.Add(new Box(null) { Size = new Vector2(ListW, RowH), Color = refused != null ? Red : changed ? Gold : Dim, Fill = PageLook.Row(changed ? new Color(0.16f, 0.13f, 0.04f) : Color.black, refused != null ? Red : changed ? Gold : default) }, 0f, 0f);
        float textW = ListW - editW - (changed ? backW + 0.08f : 0f) - 0.35f;
        string sub = refused ?? (role ? (Translator.IsChanged(key, LangOf(key)) ? string.Format(Tr("WordsPage.Was"), OneLine(Translator.Original(key, LangOf(key)), 30)) : OneLine(Translator.GetString(key + "Info", Translator.EditLang), 40)) : RoleOf(key) == null && !intro ? key : OneLine(Translator.GetString(key, LangOf(key)), 60));
        var parts = new Stack(true, new Stack(false,
            new Label(OneLine(Title(key), 40), 1.45f) { Color = PageLook.Ink(Color.white), Plain = PageLook.On, Bold = true, NoWrap = true, Width = textW, MinFontSize = 0.85f },
            new Label(sub, 1.1f) { Color = refused != null && !PageLook.On ? Red : PageLook.SubInk(SubText), Plain = PageLook.On, NoWrap = true, Width = textW, MinFontSize = 0.7f }) { Gap = 0f, Width = textW, Align = Align.Start }) { Gap = 0.08f };
        if (changed) parts.Add(Btn(Tr("WordsPage.Back"), backW, 0.36f, Blue, () => { if (whole) SaveRole(key, null); else Save(key, null); }));
        parts.Add(Btn(Tr("WordsPage.Edit"), editW, 0.36f, Green, () => { if (whole) { OpenRole(key); return; } _editing = key; _text = refused != null ? Translator.Original(key, LangOf(key)) : Translator.GetString(key, LangOf(key)); _status = ""; }));
        row.Add(parts, 0.12f, 0.06f);
        return row;
    }

    private static Widget EditView()
    {
        string key = _editing, original = Translator.Original(key, LangOf(key)), slots = LangGuard.SlotsOf(original);
        bool longText = !IsIntro(key) && !key.EndsWith(ShortEnd, StringComparison.Ordinal) && original.Length > 40 || original.Contains('\n');
        var page = new Stack(false, new Label(OneLine(Title(key), 40), 1.9f) { Bold = true, NoWrap = true, Color = TabColor, Width = Inner, MinFontSize = 1f }) { Gap = Pad, Width = W, Align = Align.Start };
        page.Add(new Label(Tr("WordsPage.OriginalText"), 1.15f) { Color = SubText, Width = Inner });
        float oldH = longText ? PageLook.On ? 0.7f : 0.95f : 0.32f;
        page.Add(new ScrollView(new Vector2(Inner, oldH), new Label(original.Replace("<", "<\u200b"), 1.25f) { Width = Inner - 0.25f, MaxLines = 60 }) { Tag = "wordsold" });
        page.Add(new Label(Tr("WordsPage.NewText"), 1.15f) { Color = SubText, Width = Inner });
        page.Add(new TextField(new Vector2(Inner, longText ? PageLook.On ? 0.85f : 1.1f : BarH), _text, "") { MaxLength = 1500, Multiline = longText, FontSize = 1.3f, OnChange = s => _text = s ?? "", OnSubmit = () => Act(() => Save(key, _text)), OnCancel = TextField.Blur });
        string note = _status.Length > 0 ? _status : slots.Length > 0 ? string.Format(Tr("WordsPage.KeepSlots"), slots) : Tr("WordsPage.Tip");
        page.Add(new Label(note, 1.25f) { Color = _status.Length > 0 && _bad ? Red : Gold, Width = Inner, MaxLines = 2, MinFontSize = 0.85f });
        float bw = (Inner - 0.2f) / 3f;
        page.Add(new Stack(true,
            Btn(Tr("WordsPage.Save"), bw, BarH, Green, () => Save(key, _text)),
            Btn(Tr("WordsPage.BackLong"), bw, BarH, Blue, () => Save(key, null)),
            Btn(Tr("WordsPage.Cancel"), bw, BarH, Dim, () => { _editing = null; _status = ""; })) { Gap = 0.1f });
        return page;
    }

    public static void OpenRole(string role)
    {
        _role = role;
        _editing = null;
        _status = "";
        _bad = false;
        _parts.Clear();
        foreach (var k in PartsOf(role)) _parts[k] = Translator.GetString(k, LangOf(k));
    }

    private static Widget RoleView()
    {
        const float labelW = 1.15f, backW = 0.95f, noteH = 0.34f, titleH = 0.4f;
        string role = _role;
        var page = new Stack(false, new Label(OneLine(Title(role), 40), 1.9f) { Bold = true, NoWrap = true, Color = TabColor, Width = Inner, MinFontSize = 1f }) { Gap = Pad, Width = W, Align = Align.Start };
        float left = H - titleH - noteH - BarH - Pad * 3f;
        bool hasLong = _parts.ContainsKey(role + LongEnd);
        left -= _parts.Keys.Count(k => k != role + LongEnd) * (BarH + Pad);
        foreach (var key in PartsOf(role))
        {
            if (!_parts.ContainsKey(key)) continue;
            string k = key;
            bool big = k == role + LongEnd, changed = Translator.IsChanged(k, LangOf(k));
            float h = big ? Math.Clamp(left - Pad, 0.7f, 2.2f) : BarH, w = Inner - labelW - 0.1f - (changed ? backW + 0.1f : 0f);
            var row = new Stack(true, new Label(Tr(k == role ? "WordsPage.Name" : big ? "WordsPage.Long" : "WordsPage.Short"), 1.3f) { Color = changed ? Gold : SubText, Width = labelW, MaxLines = 2, MinFontSize = 0.8f },
                new TextField(new Vector2(w, h), _parts[k], "") { MaxLength = 1500, Multiline = big, FontSize = 1.3f, OnChange = s => _parts[k] = s ?? "", OnSubmit = () => Act(() => SaveRole(role, _parts)), OnCancel = TextField.Blur }) { Gap = 0.1f };
            if (changed) row.Add(Btn(Tr("WordsPage.Back"), backW, 0.36f, Blue, () => { if (Put(k, null)) { _parts[k] = Translator.GetString(k, LangOf(k)); Done(role, "WordsPage.Restored"); } }));
            page.Add(row);
        }
        string slots = string.Join(" ", _parts.Keys.Select(k => LangGuard.SlotsOf(Translator.Original(k, LangOf(k)))).Where(s => s.Length > 0));
        string note = _status.Length > 0 ? _status : slots.Length > 0 ? string.Format(Tr("WordsPage.KeepSlots"), slots) : Tr("WordsPage.RoleTip");
        page.Add(new Label(note, 1.2f) { Color = _status.Length > 0 && _bad ? Red : Gold, Width = Inner, MaxLines = 2, MinFontSize = 0.8f });
        float bw = (Inner - 0.2f) / 3f;
        page.Add(new Stack(true,
            Btn(Tr("WordsPage.Save"), bw, BarH, Green, () => SaveRole(role, _parts)),
            Btn(Tr("WordsPage.BackLong"), bw, BarH, Blue, () => SaveRole(role, null)),
            Btn(Tr("WordsPage.Cancel"), bw, BarH, Dim, () => { _role = null; _status = ""; })) { Gap = 0.1f });
        return page;
    }

    private static bool Put(string key, string text)
    {
        var why = Translator.SetCustom(key, text, LangOf(key));
        _bad = why != null;
        if (why == null) return true;
        _status = Title(key) + ": " + why;
        return false;
    }

    private static void SaveRole(string role, Dictionary<string, string> texts)
    {
        TextField.Blur();
        var changes = PartsOf(role).ToList();
        foreach (var k in changes)
        {
            string text = null;
            if (texts != null && texts.TryGetValue(k, out text) && text == Translator.GetString(k, LangOf(k))) continue;
            if (!Put(k, string.IsNullOrWhiteSpace(text) ? null : text)) return;
        }
        _role = null;
        Done(role, texts == null ? "WordsPage.Restored" : "WordsPage.Saved");
    }

    private static void Done(string key, string message)
    {
        _status = string.Format(Tr(message), OneLine(Title(key), 20));
        Logger.Info($"文を書き換えました: {key} ({message})", "WordsPage");
        SettingsSearch.ClearCache();
        GameSettingMenuPatch.RefreshCategoryLabels();
        if (GameStates.IsInGame || GameStates.IsLobby) Utils.NotifyRoles();
    }

    private static void Save(string key, string text)
    {
        TextField.Blur();
        var why = Translator.SetCustom(key, text, LangOf(key));
        _bad = why != null;
        if (why != null) { _status = why; return; }
        _editing = null;
        Done(key, text == null ? "WordsPage.Restored" : "WordsPage.Saved");
    }

    private static void OpenFolder()
    {
        try
        {
            var dir = System.IO.Path.GetFullPath(Translator.LANGUAGE_FOLDER_NAME);
            System.IO.Directory.CreateDirectory(dir);
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(dir) { UseShellExecute = true });
        }
        catch (Exception e) { _status = e.Message; }
    }

    private static Button Btn(string text, float w, float h, Color c, Action act, Color? fill = null) =>
        new(new Label(text, 1.3f) { Width = w - 0.12f, MinFontSize = 0.8f, NoWrap = true, TextAlign = TextAlignmentOptions.Center }, () => Act(act))
        {
            Size = new Vector2(w, h),
            Padding = new Vector2(0.05f, 0.02f),
            Color = c,
            Fill = fill ?? PageLook.Fill(c),
        };

    private static void Act(Action act)
    {
        try { act(); }
        catch (Exception e) { Logger.Exception(e, "WordsPage"); }
        Refresh();
    }

    private static string Tr(string key) => Translator.GetString(key);
}
