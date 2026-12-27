// 見た目は https://github.com/hamodayo/TownOfHost-hamo (GPL-3.0) の設定画面とシステムメッセージに合わせている。絵は L の物
using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using TownOfHostL.Modules;
using TownOfHostL.Roles.Core;

namespace TownOfHostL.SettingsUI;

/// <summary>hamo の設定画面: 左に区分の縦の列・上に絵の札と色の札・役職は五十音の行ごとに畳む</summary>
internal sealed class HamoStyle : SharedStyle
{
    private static readonly Color Teal = new(0.29f, 0.49f, 0.46f);
    private static readonly Color[] Depth = { new Color32(40, 50, 80, 255), new Color32(20, 60, 40, 255), new Color32(60, 20, 40, 255), new Color32(60, 40, 10, 255) };

    public override string Pack => Packs.UIHM;
    public override string Short => "hamo";
    public override Color CatPicked => new(1f, 0.63f, 1f);
    public override Color CatText => new(0.78f, 0.9f, 0.87f);
    public override Color CatFill(int tab) => Color.white;
    public override bool Folds => true;
    public override Rect SearchRect => new(342 * Px, 51 * Px, 216 * Px, 22 * Px);

    public override IEnumerable<int> CatTabs(bool general, IReadOnlyList<TabGroup> shown)
    {
        yield return 1;
        if (general) yield return TabNum(TabGroup.ModMainSettings);
        foreach (var tab in shown) yield return TabNum(tab);
    }

    public override string LabelOf(int tab) =>
        tab == 1 ? Tr("MenuStyle.Game")
        : (TabGroup)(tab - ModGameOptionsMenu.FirstModTab) is var g && g == TabGroup.ModMainSettings ? null
        : Tr($"MenuStyle.{g}");

    private RowLook row;
    public override RowLook Row => row ??= new()
    {
        Plate = (depth, c, own) => own ? c.ShadeColor(-5f) : depth > 0 ? Depth[Math.Min(depth, Depth.Length) - 1] : c == Color.white ? new Color(0.86f, 0.87f, 0.89f) : c.ShadeColor(-6f),
        Name = (depth, c, own) => depth > 0 && !own ? Color.white : c == Color.white ? new Color(0.1f, 0.1f, 0.12f) : RowLook.Dark(c),
    };

    public override string TitleOf(TabGroup tab) => tab switch
    {
        TabGroup.ImpostorRoles => "IMPOSTOR ROLES",
        TabGroup.MadmateRoles => "MADMATE ROLES",
        TabGroup.CrewmateRoles => "CREWMATE ROLES",
        TabGroup.NeutralRoles => "NEUTRAL ROLES",
        TabGroup.UnitRoles => "COMBINATIONS",
        TabGroup.GhostRoles => "GHOST ROLES",
        TabGroup.Addons => "ADD-ONS",
        _ => "TOWNOFHOST-L SETTING",
    };

    // 役職の説明をチャットへ出す
    public override Button SideButton(RoleEntry e, Action open) => OptEditor.StyleSquare("H", () => RoleShare.Post(e.Role.Value));

    protected override void BarParts(Layers all)
    {
        Put(all, Text(Tr("MenuStyle.Preset"), 108 * Px, Teal, () => GameSettingMenuPatch.Open(StylePage.PresetTab), 21 * Px), 299, 23);
        Put(all, OnlyOnButton(144, 23), 413, 22);
        Put(all, ToolsButton(70, 22), 267, 51);
    }

    private static int percent;

    public override Widget TopRow()
    {
        var row = new Layers(StylePage.W, StylePage.TopH);
        int n = 0;
        void Icon(string crew, string icon, string key, Color c, int tab) => row.Add(Tile(crew, icon, Tr(key), c, tab, StylePage.Tab == tab), 0.12f + TileStep * n++, 0.04f);
        Icon("ModMainSettings", null, "MenuStyle.Tile.General", GameSettingMenuPatch.CatColor(TabGroup.ModMainSettings), TabNum(TabGroup.ModMainSettings));
        Icon(null, VanillaArt.Runner, "MenuStyle.Tile.Mode", ModePage.TabColor, GameSettingMenuPatch.Available(ModGameOptionsMenu.ModeTab) ? ModGameOptionsMenu.ModeTab : ModGameOptionsMenu.PlayTab);
        Icon("Presets", null, "MenuStyle.Tile.Assign", SettingsPages.AssignColor, ModGameOptionsMenu.AssignTab);
        Icon(null, VanillaArt.Copy, "MenuStyle.Tile.Words", WordsPage.TabColor, ModGameOptionsMenu.WordsTab);
        int k = 0;
        void Button(string text, Color c, Action act) => row.Add(
            new Button(new Label(text, 1.25f) { Bold = true, Width = 40.5f * Px, NoWrap = true, MinFontSize = 0.6f, TextAlign = TextAlignmentOptions.Center }, act)
            { Size = new Vector2(42.5f * Px, 42 * Px), Padding = new Vector2(0.01f, 0.02f), Color = c, Fill = c, Radius = 0.02f }, (238 + 45 * k++) * Px, 0.1f);
        Button(Tr("MenuStyle.Recommend"), new Color(0.15f, 0.45f, 0.25f), () => StylePage.Bulk(() => AutoPreset.Generate()));
        Button(Tr("MenuStyle.Random"), new Color(0.30f, 0.20f, 0.50f), () => StylePage.Bulk(() => SettingsPages.SetChances(null)));
        Button(string.Format(Tr("MenuStyle.AllPercent"), percent), new Color(0.45f, 0.30f, 0.10f), () => { percent = (percent + 10) % 110; StylePage.RedrawTop(); });
        Button(Tr("MenuStyle.Apply"), new Color(0.55f, 0.15f, 0.15f), () => StylePage.Bulk(() => SettingsPages.SetChances(percent)));
        bool open = StylePage.AllOpen();
        Button(Tr(open ? "MenuStyle.CloseAll" : "MenuStyle.OpenAll"), new Color(0.10f, 0.42f, 0.48f), () => StylePage.OpenAll(!open));
        return row;
    }
}

/// <summary>hamo のシステムメッセージ</summary>
internal sealed class HamoMessages : SharedMessages
{
    public override string Pack => Packs.UIHM;
    public override string Short => "hamo";
    protected override string TitleColor => "#fb85ff";
    protected override int PerRow => 2;
}
