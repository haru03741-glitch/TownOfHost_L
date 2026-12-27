using System;
using System.Collections.Generic;
using TMPro;
using TownOfHostL.Roles.Core;
using UnityEngine;

namespace TownOfHostL.SettingsUI;

internal static class RolePickMenu
{
    private const int Cols = 6, Rows = 8, PerPage = Cols * Rows;
    private const float PanelW = 10.2f, ItemW = 1.6f, ItemH = 0.34f, Gap = 0.06f, Pad = 0.14f, Font = 1.1f;
    private static readonly Color Line = new(0.36f, 0.38f, 0.42f, 1f);
    private static readonly Color Fill = new(0.12f, 0.13f, 0.15f, 1f);
    private static readonly Color OnFill = new(0.12f, 0.36f, 0.18f, 1f);
    private static readonly Color TabFill = new(0.2f, 0.3f, 0.45f, 1f);
    private static readonly Color PanelFill = new(0.07f, 0.075f, 0.09f, 0.98f);
    private static readonly Color Ink = new(0.88f, 0.9f, 0.94f, 1f);
    private static readonly Color Sub = new(0.7f, 0.72f, 0.76f, 1f);

    private static UiScreen _shade, _panel;
    private static MenuOpt _from;
    private static Action<MenuOpt, int> _apply;
    private static int _team, _page;
    private static List<(CustomRoles role, OptionItem opt)> _toggles;
    private static bool ToggleMode => _toggles != null;

    private static readonly string[] TeamKeys = { "RolePick.Impostor", "RolePick.Madmate", "RolePick.Crewmate", "RolePick.Neutral", "RolePick.Addon" };

    public static bool IsOpen => _from != null;
    public static bool Usable => _panel != null && _panel.Alive;
    public static float Inner => PanelW - Pad * 2f;

    public static void Create(Transform parent, int layer, float z)
    {
        Forget();
        var s = Widget.Node("Tohl_RolePickShade", parent, layer);
        s.transform.localPosition = new Vector3(0f, 0f, z - 40f);
        s.AddComponent<UnityEngine.Rendering.SortingGroup>().sortingOrder = 34;
        _shade = new UiScreen(s.transform) { MaxWidth = 20f, BaseOrder = 1 };

        var p = Widget.Node("Tohl_RolePickPanel", parent, layer);
        p.transform.localPosition = new Vector3(0f, -0.15f, z - 41f);
        p.AddComponent<UnityEngine.Rendering.SortingGroup>().sortingOrder = 35;
        _panel = new UiScreen(p.transform) { MaxWidth = PanelW + 0.5f, BaseOrder = 1 };
    }

    public static void Forget()
    {
        _shade?.Clear();
        _panel?.Clear();
        if (_shade != null && _shade.Alive) UnityEngine.Object.Destroy(_shade.Root.gameObject);
        if (_panel != null && _panel.Alive) UnityEngine.Object.Destroy(_panel.Root.gameObject);
        _shade = _panel = null;
        _from = null;
        _apply = null;
        _toggles = null;
    }

    public static void Tick()
    {
        if (_from == null) return;
        if (_panel == null || !_panel.Alive || Input.GetKeyDown(KeyCode.Escape)) Close();
    }

    public static void Open(MenuOpt opt, Action<MenuOpt, int> apply)
    {
        if (opt?.Item is not FilterOptionItem || _panel == null || !_panel.Alive) return;
        _from = opt;
        _apply = apply;
        _toggles = null;
        Begin();
    }

    public static void OpenToggles(MenuOpt opt, Action<MenuOpt, int> apply)
    {
        var list = opt?.Item?.PickToggles?.Invoke();
        if (list == null || list.Count == 0 || _panel == null || !_panel.Alive) return;
        _from = opt;
        _apply = apply;
        _toggles = list;
        Begin();
    }

    public const int ManyChoices = 4;

    public static bool HasChoices(MenuOpt opt) => opt.Item is StringOptionItem and not FilterOptionItem && opt.Count > ManyChoices;

    public static void OpenChoices(MenuOpt opt, Action<MenuOpt, int> apply)
    {
        if (opt == null || !HasChoices(opt) || _panel == null || !_panel.Alive) return;
        _from = opt;
        _apply = apply;
        _toggles = null;
        BringToFront();
        Shade();
        _page = Math.Max(0, opt.Index) / ChoicesPerPage;
        BuildChoices();
    }

    private const int ChoiceCols = 4, ChoiceRows = 9, ChoicesPerPage = ChoiceCols * ChoiceRows;

    private static void BuildChoices()
    {
        float innerW = PanelW - Pad * 2f, w = (innerW - Gap * (ChoiceCols - 1)) / ChoiceCols;
        var opt = _from;
        var col = new Stack(false) { Gap = 0.09f, Width = innerW, Align = Align.Start };
        col.Add(new Label($"<b>{opt.PlainLabel}</b>", 1.5f) { Width = innerW, NoWrap = true, MinFontSize = 0.8f, Color = Ink });
        col.Add(new Label(Translator.GetString("RolePick.HintChoice"), 1.0f) { Width = innerW, Color = Sub });
        int pages = (opt.Count + ChoicesPerPage - 1) / ChoicesPerPage, first = _page * ChoicesPerPage;
        int count = Math.Min(opt.Count - first, ChoicesPerPage), rows = (count + ChoiceCols - 1) / ChoiceCols;
        for (int r = 0; r < rows; r++)
        {
            var line = new Stack(true) { Gap = Gap, Width = innerW, Align = Align.Start };
            for (int c = 0; c < ChoiceCols; c++)
            {
                int n = first + c * rows + r;
                if (n >= first + count) { line.Add(new Spacer(w, ItemH)); continue; }
                bool on = n == opt.Index;
                line.Add(Small((on ? "<color=#5f5>●</color> " : "") + opt.DisplayAt(n), () =>
                {
                    var (from, apply) = (_from, _apply);
                    Close();
                    if (from != null) apply?.Invoke(from, n);
                }, w, on ? OptEditor.OnColor : Line, on ? OnFill : Fill, 1.2f));
            }
            col.Add(line);
        }
        var foot = new Stack(true) { Gap = 0.1f, Width = innerW, Align = Align.Start };
        if (pages > 1)
        {
            foot.Add(Small("◀", () => { if (_page > 0) { _page--; BuildChoices(); } }, 0.6f, _page > 0 ? Line : Fill, Fill));
            foot.Add(new Label($"{_page + 1} / {pages}", 1.2f) { Width = 0.8f, TextAlign = TextAlignmentOptions.Center, Color = Ink });
            foot.Add(Small("▶", () => { if (_page < pages - 1) { _page++; BuildChoices(); } }, 0.6f, _page < pages - 1 ? Line : Fill, Fill));
        }
        foot.Add(new Spacer(innerW - 1.7f - 0.1f - (pages > 1 ? 0.6f * 2f + 0.8f + 0.3f : 0f), 0.1f));
        foot.Add(Small(Translator.GetString("RolePick.Close"), Close, 1.7f, Line, Fill));
        col.Add(foot);
        Show(col);
    }

    public static void Begin(MenuOpt opt, Action<MenuOpt, int> apply)
    {
        _from = opt;
        _apply = apply;
        _toggles = null;
        BringToFront();
        Shade();
    }

    public static void Show(Stack col) => _panel.Set(new Button(col, null) { Padding = new Vector2(Pad, Pad), Color = Line, Hover = Line, Fill = PanelFill });

    private static void Shade()
    {
        var shade = new Button(new Spacer(20f, 12f), Close) { Size = new Vector2(20f, 12f), Padding = Vector2.zero, Color = Color.clear, Hollow = true };
        shade.OnHover = () => { if (shade.BackRenderer) shade.BackRenderer.color = Color.clear; };
        _shade.Set(shade);
    }

    private static void Begin()
    {
        BringToFront();
        var groups = Groups();
        _team = -1;
        foreach (var r in Chosen()) { _team = TeamOf(r); break; }
        if (_team < 0 || groups[_team].Count == 0) _team = Math.Max(0, Array.FindIndex(groups, g => g.Count > 0));
        _page = 0;
        Build(true);
    }

    public static void Close()
    {
        _from = null;
        _apply = null;
        _toggles = null;
        _shade?.Clear();
        _panel?.Clear();
    }

    private static void BringToFront()
    {
        var root = _panel.Root.parent;
        if (!root) return;
        float minZ = float.MaxValue;
        foreach (var c in root.GetComponentsInChildren<Collider2D>(false))
        {
            if (!c || c.transform.IsChildOf(_panel.Root) || c.transform.IsChildOf(_shade.Root)) continue;
            minZ = Mathf.Min(minZ, c.transform.position.z);
        }
        if (minZ == float.MaxValue) return;
        var sp = _shade.Root.position;
        _shade.Root.position = new Vector3(sp.x, sp.y, Mathf.Min(sp.z, minZ - 2f));
        var pp = _panel.Root.position;
        _panel.Root.position = new Vector3(pp.x, pp.y, Mathf.Min(pp.z, minZ - 3f));
    }

    private static List<FilterOptionItem> Slots()
    {
        var self = (FilterOptionItem)_from.Item;
        if (self.Linked != null) return new List<FilterOptionItem>(self.Linked);
        return new List<FilterOptionItem> { self };
    }

    private static int TeamOf(CustomRoles role) => role > CustomRoles.StartAddon ? 4 : role.GetCustomRoleTypes() switch
    {
        CustomRoleTypes.Impostor => 0,
        CustomRoleTypes.Madmate => 1,
        CustomRoleTypes.Neutral => 3,
        _ => 2,
    };

    private static List<CustomRoles> Chosen()
    {
        var list = new List<CustomRoles>();
        if (ToggleMode)
        {
            foreach (var (role, opt) in _toggles) if (opt.CurrentValue != 0) list.Add(role);
            return list;
        }
        foreach (var s in Slots()) { var r = s.GetRole(); if (r != CustomRoles.NotAssigned && !list.Contains(r)) list.Add(r); }
        return list;
    }

    private static List<CustomRoles>[] Groups()
    {
        var groups = new List<CustomRoles>[TeamKeys.Length];
        for (int i = 0; i < groups.Length; i++) groups[i] = new();
        if (ToggleMode)
        {
            foreach (var (role, _) in _toggles) groups[TeamOf(role)].Add(role);
        }
        else
        {
            var self = (FilterOptionItem)_from.Item;
            foreach (var role in self.Sele)
            {
                if (role == CustomRoles.NotAssigned || !self.IsSelectable(role)) continue;
                groups[TeamOf(role)].Add(role);
            }
        }
        foreach (var g in groups)
            g.Sort((a, b) => string.Compare(Utils.GetRoleName(a), Utils.GetRoleName(b), StringComparison.CurrentCulture));
        return groups;
    }

    private static Button Small(string text, Action click, float w, Color line, Color fill, float font = 1.15f)
        => new(new Label(text, font) { Bold = true, Width = w - 0.14f, NoWrap = true, MinFontSize = 0.6f, TextAlign = TextAlignmentOptions.Center, Color = Ink }, click)
        {
            Size = new Vector2(w, ItemH),
            Padding = new Vector2(0.07f, 0.02f),
            Color = line,
            Fill = fill,
        };

    private static void Build(bool first)
    {
        var slots = ToggleMode ? null : Slots();
        var self = _from.Item as FilterOptionItem;
        var chosen = new HashSet<CustomRoles>(Chosen());
        int total = ToggleMode ? _toggles.Count : slots.Count;
        var groups = Groups();

        if (first) Shade();

        float innerW = PanelW - Pad * 2f;
        var col = new Stack(false) { Gap = 0.09f, Width = innerW, Align = Align.Start };
        col.Add(new Label($"<b>{_from.PlainLabel}</b>   <size=80%>{string.Format(Translator.GetString("RolePick.Count"), chosen.Count, total)}</size>", 1.5f)
        { Width = innerW, NoWrap = true, MinFontSize = 0.8f, Color = Ink });
        if (!ToggleMode && slots.Count > 1)
            col.Add(new Label(self.LinkedDisplay(), 1.2f) { Width = innerW, NoWrap = true, MinFontSize = 0.7f, Color = Ink });
        string hint = ToggleMode ? "RolePick.HintToggle" : self.PickHintKey ?? (slots.Count > 1 ? "RolePick.HintMulti" : "RolePick.Hint");
        col.Add(new Label(Translator.GetString(hint), 1.0f) { Width = innerW, Color = Sub });

        var shown = new List<int>();
        for (int i = 0; i < TeamKeys.Length; i++) if (groups[i].Count > 0) shown.Add(i);
        if (shown.Count == 0) shown.Add(_team);
        var tabs = new Stack(true) { Gap = Gap, Width = innerW, Align = Align.Start };
        float tabW = Math.Min(innerW / 4f, (innerW - Gap * (shown.Count - 1)) / shown.Count);
        foreach (int i in shown)
        {
            int t = i;
            int on = groups[i].FindAll(chosen.Contains).Count;
            string text = $"{Translator.GetString(TeamKeys[i])} <size=75%>({groups[i].Count}){(on > 0 ? $" <color=#5f5>●{on}</color>" : "")}</size>";
            if (groups[i].Count == 0) text = $"<color=#777>{Translator.GetString(TeamKeys[i])}</color>";
            tabs.Add(Small(text, () => { if (groups[t].Count == 0) return; _team = t; _page = 0; Build(false); }, tabW,
                i == _team ? OptEditor.OnColor : Line, i == _team ? TabFill : Fill, 1.15f));
        }
        col.Add(tabs);

        var roles = groups[_team];
        int pages = Math.Max(1, (roles.Count + PerPage - 1) / PerPage);
        _page = Math.Clamp(_page, 0, pages - 1);
        var grid = new Stack(false) { Gap = Gap, Width = innerW, Align = Align.Start };
        Stack line = null;
        int start = _page * PerPage;
        for (int i = 0; i < PerPage; i++)
        {
            if (i % Cols == 0)
            {
                line = new Stack(true) { Gap = Gap, Width = innerW, Align = Align.Start };
                grid.Add(line);
            }
            int n = start + i;
            if (n >= roles.Count) { line.Add(new Spacer(ItemW, ItemH)); continue; }
            var role = roles[n];
            bool on = chosen.Contains(role);
            string text = (on ? "<color=#5f5>●</color> " : "") + Utils.GetRoleColorAndName(role);
            line.Add(Small(text, () => Toggle(role), ItemW, on ? OptEditor.OnColor : Line, on ? OnFill : Fill, Font));
        }
        col.Add(grid);

        var foot = new Stack(true) { Gap = 0.1f, Width = innerW, Align = Align.Start };
        foot.Add(Small("◀", () => { if (_page > 0) { _page--; Build(false); } }, 0.6f, _page > 0 ? Line : Fill, Fill));
        foot.Add(new Label($"{_page + 1} / {pages}", 1.2f) { Width = 0.8f, TextAlign = TextAlignmentOptions.Center, Color = Ink });
        foot.Add(Small("▶", () => { if (_page < pages - 1) { _page++; Build(false); } }, 0.6f, _page < pages - 1 ? Line : Fill, Fill));
        foot.Add(new Spacer(innerW - 0.6f * 2f - 0.8f - 1.7f * 2f - 0.1f * 5f, 0.1f));
        if (chosen.Count > 0) foot.Add(Small(Translator.GetString("RolePick.Clear"), ClearAll, 1.7f, OptEditor.OffColor, Fill));
        else foot.Add(Small(Translator.GetString("RolePick.All"), FillAll, 1.7f, OptEditor.OnColor, Fill));
        foot.Add(Small(Translator.GetString("RolePick.Close"), Close, 1.7f, Line, Fill));
        col.Add(foot);

        Show(col);
    }

    private static void Toggle(CustomRoles role)
    {
        if (_from == null || _apply == null) return;
        if (ToggleMode)
        {
            var t = _toggles.Find(x => x.role == role);
            if (t.opt != null) _apply(MenuOpt.Of(t.opt), t.opt.CurrentValue == 0 ? 1 : 0);
            if (_from != null) Build(false);
            return;
        }
        var slots = Slots();
        var holder = slots.Find(s => s.GetRole() == role);
        if (holder != null) Write(holder, CustomRoles.NotAssigned);
        else Write(slots.Find(s => s.GetRole() == CustomRoles.NotAssigned) ?? (FilterOptionItem)_from.Item, role);
        if (_from != null) Build(false);
    }

    private static void ClearAll()
    {
        if (_from == null || _apply == null) return;
        if (ToggleMode)
        {
            foreach (var (_, opt) in _toggles.ToArray()) if (opt.CurrentValue != 0 && _from != null) _apply(MenuOpt.Of(opt), 0);
            if (_from != null) Build(false);
            return;
        }
        foreach (var s in Slots()) if (s.GetRole() != CustomRoles.NotAssigned) Write(s, CustomRoles.NotAssigned);
        if (_from != null) Build(false);
    }

    private static void FillAll()
    {
        if (_from == null || _apply == null) return;
        var roles = Groups()[_team];
        if (ToggleMode)
        {
            foreach (var (role, opt) in _toggles.ToArray())
                if (roles.Contains(role) && opt.CurrentValue == 0 && _from != null) _apply(MenuOpt.Of(opt), 1);
            if (_from != null) Build(false);
            return;
        }
        int n = _page * PerPage;
        foreach (var s in Slots())
        {
            if (n >= roles.Count) break;
            if (s.GetRole() != CustomRoles.NotAssigned) continue;
            Write(s, roles[n++]);
            if (_from == null) return;
        }
        if (_from != null) Build(false);
    }

    private static void Write(FilterOptionItem item, CustomRoles role)
    {
        int index = item.Sele.IndexOf(role);
        if (index < 0) return;
        var opt = item == _from.Item ? _from : MenuOpt.Of(item);
        _apply(opt, index);
    }
}
