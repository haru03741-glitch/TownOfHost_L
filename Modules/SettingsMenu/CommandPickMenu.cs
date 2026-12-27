using System;
using System.Text.RegularExpressions;
using TMPro;
using UnityEngine;

namespace TownOfHostL.SettingsUI;

internal static class CommandPickMenu
{
    private const int Cols = 3, Rows = 8, PerPage = Cols * Rows;
    private const float Gap = 0.07f, ItemH = 0.36f;
    private static readonly Color CanLine = new(0.25f, 0.62f, 0.36f, 1f), CanFill = new(0.09f, 0.24f, 0.14f, 1f);
    private static readonly Color CannotLine = new(0.5f, 0.28f, 0.3f, 1f), CannotFill = new(0.19f, 0.1f, 0.11f, 1f);
    private static readonly Color Line = new(0.36f, 0.38f, 0.42f, 1f), Fill = new(0.12f, 0.13f, 0.15f, 1f);
    private static readonly Color Ink = new(0.88f, 0.9f, 0.94f, 1f), Sub = new(0.7f, 0.72f, 0.76f, 1f), Warn = new(1f, 0.82f, 0.4f, 1f);
    private static readonly Regex Notes = new(@"\s*[(（][^)）]*[)）]\s*$");

    private static MenuOpt _opt;
    private static Action<MenuOpt, int> _apply;
    private static int _page;

    public static void Open(MenuOpt opt, Action<MenuOpt, int> apply)
    {
        if (opt?.Commands == null || !RolePickMenu.Usable) return;
        _opt = opt;
        _apply = apply;
        _page = 0;
        RolePickMenu.Begin(opt, apply);
        Build();
    }

    private static string NameOf(ChatCommand cmd)
    {
        var key = "CommandPick.Name." + cmd.Names[0].TrimStart('/');
        var help = Translator.HasString(key) ? Translator.GetString(key) : Notes.Replace(cmd.HelpText ?? "", "");
        return help.Length > 0 ? $"{help} <size=78%><color=#9aa3b0>{cmd.Names[0]}</color></size>" : cmd.Names[0];
    }

    private static Button Item(string text, Action click, float w, Color line, Color fill, TextAlignmentOptions align = TextAlignmentOptions.Center)
        => new(new Label(text, 1.15f) { Bold = true, Width = w - 0.16f, NoWrap = true, MinFontSize = 0.6f, TextAlign = align, Color = Ink }, click)
        {
            Size = new Vector2(w, ItemH),
            Padding = new Vector2(0.08f, 0.02f),
            Color = line,
            Fill = fill,
        };

    private static void Build()
    {
        var commands = _opt.Commands;
        var items = commands.Items;
        float inner = RolePickMenu.Inner, w = (inner - Gap * (Cols - 1)) / Cols;
        var col = new Stack(false) { Gap = 0.09f, Width = inner, Align = Align.Start };
        col.Add(new Label($"<b>{_opt.PlainLabel}</b>   <size=80%>{commands.Summary}</size>", 1.5f) { Width = inner, NoWrap = true, MinFontSize = 0.8f, Color = Ink });
        var note = commands.Note?.Invoke();
        col.Add(new Label(note ?? Translator.GetString("CommandPick.Hint"), 1.0f) { Width = inner, Color = note != null ? Warn : Sub });

        int pages = Math.Max(1, (items.Count + PerPage - 1) / PerPage);
        _page = Math.Clamp(_page, 0, pages - 1);
        int first = _page * PerPage, count = Math.Min(items.Count - first, PerPage);
        int rows = pages > 1 ? Rows : (count + Cols - 1) / Cols;
        var grid = new Stack(false) { Gap = Gap, Width = inner, Align = Align.Start };
        for (int r = 0; r < rows; r++)
        {
            var line = new Stack(true) { Gap = Gap, Width = inner, Align = Align.Start };
            for (int c = 0; c < Cols; c++)
            {
                int n = c * rows + r;
                if (n >= count) { line.Add(new Spacer(w, ItemH)); continue; }
                var (cmd, opt) = items[first + n];
                bool can = !opt.IsOn;
                line.Add(Item((can ? "<color=#5f5>○</color> " : "<color=#ff8d8d>×</color> ") + NameOf(cmd), () => Toggle(opt), w,
                    can ? CanLine : CannotLine, can ? CanFill : CannotFill, TextAlignmentOptions.Left));
            }
            grid.Add(line);
        }
        col.Add(grid);

        const float buttonW = 1.6f, arrowW = 0.6f, pageW = 0.8f, footGap = 0.1f;
        var foot = new Stack(true) { Gap = footGap, Width = inner, Align = Align.Start };
        float used = buttonW * 4f + footGap * 4f;
        if (pages > 1)
        {
            foot.Add(Item("◀", () => { if (_page > 0) { _page--; Build(); } }, arrowW, _page > 0 ? Line : Fill, Fill));
            foot.Add(new Label($"{_page + 1} / {pages}", 1.2f) { Width = pageW, TextAlign = TextAlignmentOptions.Center, Color = Ink });
            foot.Add(Item("▶", () => { if (_page < pages - 1) { _page++; Build(); } }, arrowW, _page < pages - 1 ? Line : Fill, Fill));
            used += arrowW * 2f + pageW + footGap * 3f;
        }
        foot.Add(new Spacer(inner - used, 0.1f));
        foot.Add(Item(Translator.GetString("CommandPick.All"), () => SetAll(_ => 0), buttonW, CanLine, Fill));
        foot.Add(Item(Translator.GetString("CommandPick.None"), () => SetAll(_ => 1), buttonW, CannotLine, Fill));
        foot.Add(Item(Translator.GetString("CommandPick.Reset"), () => SetAll(o => o.DefaultValue), buttonW, commands.Changed ? OptEditor.ChangedColor : Line, Fill));
        foot.Add(Item(Translator.GetString("RolePick.Close"), RolePickMenu.Close, buttonW, Line, Fill));
        col.Add(foot);
        RolePickMenu.Show(col);
    }

    private static void Toggle(OptionItem opt)
    {
        if (!RolePickMenu.IsOpen) return;
        _apply(MenuOpt.Of(opt), opt.IsOn ? 0 : 1);
        if (RolePickMenu.IsOpen) Build();
    }

    private static void SetAll(Func<OptionItem, int> value)
    {
        if (!RolePickMenu.IsOpen) return;
        OptHistory.BeginGroup();
        try
        {
            SettingsPages.Batch(() =>
            {
                foreach (var (_, opt) in _opt.Commands.Items)
                {
                    int want = value(opt);
                    if (opt.CurrentValue != want) _apply(MenuOpt.Of(opt), want);
                }
            });
        }
        finally { OptHistory.EndGroup(); }
        if (RolePickMenu.IsOpen) Build();
    }
}
