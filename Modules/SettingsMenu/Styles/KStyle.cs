// 見た目は https://github.com/KYMario/TownOfHost-K (GPL-3.0) の設定画面とシステムメッセージに合わせている。絵は L の物
using System;
using System.Collections.Generic;
using UnityEngine;
using TownOfHostL.Modules;
using TownOfHostL.Roles.Core;

namespace TownOfHostL.SettingsUI;

/// <summary>TOH-K の設定画面: 左は本編のままの 3 つのボタン・上に四角い絵の札で区分を選び、下に色の付いた行をそのまま並べる</summary>
internal sealed class KStyle : SharedStyle
{
    // 字下げの段ごとの札の色
    private static readonly Color[] Depth = { new Color32(40, 50, 80, 255), new Color32(20, 60, 40, 255), new Color32(60, 20, 40, 255), new Color32(60, 40, 10, 255) };

    public override string Pack => Packs.UIK;
    public override string Short => "K";
    public override Color CatPicked => new(1f, 0.63f, 1f);
    public override Color CatText => new(0.78f, 0.9f, 0.87f);
    public override Color CatFill(int tab) => Color.white;
    public override bool Folds => false;
    public override bool ShowsCrewHelp => true;
    public override bool OneMainPage => true;
    public override Rect SearchRect => new(418 * Px, 26 * Px, 188 * Px, 21 * Px);

    private static int General => TabNum(TabGroup.ModMainSettings);

    public override IEnumerable<int> CatTabs(bool general, IReadOnlyList<TabGroup> shown)
    {
        yield return StylePage.PresetTab;
        yield return 1;
        yield return General;
    }

    public override (Vector2 at, Vector2 scale)? PlaceOf(int tab) =>
        tab == StylePage.PresetTab ? (new Vector2(-46.5f * Px, 35.5f * Px), new Vector2(0.535f, 0.53f))
        : tab == 1 ? (Vector2.zero, Vector2.one)
        : (new Vector2(0f, -47.5f * Px), Vector2.one);

    public override string LabelOf(int tab) => tab == StylePage.PresetTab ? Tr("MenuStyle.Preset") : tab == 1 ? Tr("MenuStyle.Game") : "TownOfHost-L";

    // 役職の区分は上の札で選ぶので、左の列は「TownOfHost-L」を光らせる
    public override int CatOf(int tab) =>
        tab == ModGameOptionsMenu.ModeTab || tab == ModGameOptionsMenu.AssignTab || tab >= ModGameOptionsMenu.FirstModTab && tab < ModGameOptionsMenu.PresetTab ? General : tab;

    private const int Hints = 8;
    public override string HelpOf(int tab) => tab == StylePage.PresetTab || tab == 1 ? null : Tr($"MenuStyle.KHint{UnityEngine.Random.Range(0, Hints)}");

    private RowLook row;
    public override RowLook Row => row ??= new()
    {
        Plate = (depth, c, own) => own ? c.ShadeColor(-5f) : depth > 0 ? Depth[Math.Min(depth, Depth.Length) - 1] : c == Color.white ? new Color(0.86f, 0.87f, 0.89f) : c.ShadeColor(-6f),
        Name = (depth, c, own) => depth > 0 && !own ? Color.white : c == Color.white ? new Color(0.1f, 0.1f, 0.12f) : RowLook.Dark(c),
    };

    private static readonly (TabGroup tab, string art, string name)[] Tabs =
    {
        (TabGroup.ModMainSettings, "ModMainSettings", "TownOfHost-L Setting"),
        (TabGroup.ImpostorRoles, "ImpostorRoles", "Impostor Roles"),
        (TabGroup.MadmateRoles, "MadmateRoles", "Madmate Roles"),
        (TabGroup.CrewmateRoles, "CrewmateRoles", "Crewmate Roles"),
        (TabGroup.NeutralRoles, "NeutralRoles", "Neutral Roles"),
        (TabGroup.UnitRoles, "UnitRoles", "Combinations"),
        (TabGroup.Addons, "Addons", "Add-Ons"),
        (TabGroup.GhostRoles, null, "Ghost Roles"),
    };

    public override string TitleOf(TabGroup tab) => Array.Find(Tabs, t => t.tab == tab).name;

    public override Button SideButton(RoleEntry e, Action open) => new(VanillaArt.Icon(VanillaArt.Cog, 0.19f, Color.black), open)
    { Size = new Vector2(RowLook.Square, RowLook.Square), Padding = Vector2.zero, Color = Color.white, Fill = Color.white, Radius = 0.03f };

    protected override void BarParts(Layers all)
    {
        Put(all, ToolsButton(144, 19), 265, 22);
        Put(all, OnlyOnButton(144, 27), 265, 44);
        TextField name = null;
        name = new TextField(new Vector2(188 * Px, 21 * Px), "", Tr("MenuStyle.PresetName"))
        {
            MaxLength = 30, FontSize = 1.2f,
            OnSubmit = () => { MenuHints.Say(PresetStore.Save(name.Value.Trim())); TextField.Blur(); StylePage.Rebuild(); },
        };
        Put(all, name, 418, 52);
    }

    public override Widget TopRow()
    {
        var row = new Layers(StylePage.W, StylePage.TopH);
        for (int i = 0; i < Tabs.Length; i++)
        {
            var (tab, art, _) = Tabs[i];
            int num = TabNum(tab);
            bool on = CatOf(StylePage.Tab) == General && (StylePage.Tab == num || tab == TabGroup.ModMainSettings && !StylePage.RoleTab(out _));
            row.Add(Tile(art, VanillaArt.Ghost, Tr(tab == TabGroup.ModMainSettings ? "MenuStyle.Tile.General" : $"MenuStyle.{tab}"), GameSettingMenuPatch.CatColor(tab), num, on), 0.12f + TileStep * i, 0.04f);
        }
        return row;
    }
}

/// <summary>TOH-K のシステムメッセージ</summary>
internal sealed class KMessages : SharedMessages
{
    public override string Pack => Packs.UIK;
    public override string Short => "K";
    protected override string TitleColor => "#00c1ff";
    protected override int PerRow => 3;
}
