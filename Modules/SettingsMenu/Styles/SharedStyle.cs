// 並べ方は https://github.com/hamodayo/TownOfHost-hamo と https://github.com/KYMario/TownOfHost-K の Patches/GameOptions/MenuPatch.cs (どちらも GPL-3.0) の設定画面に合わせている
using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using TownOfHostL.Modules;
using TownOfHostL.Roles.Core;
using Object = UnityEngine.Object;

[assembly: System.Runtime.CompilerServices.InternalsVisibleTo("TOHLPack.UIHM")]
[assembly: System.Runtime.CompilerServices.InternalsVisibleTo("TOHLPack.UIK")]

namespace TownOfHostL.SettingsUI;

/// <summary>hamo と TOH-K の設定画面で同じ所 (板の上のボタンの列・頁の出し入れ)。違う所 (色・上の札) は継いだ方が決める</summary>
internal abstract class SharedStyle : MenuStyle
{
    protected const float ArmSeconds = 3f;
    // 画面の縦 450 を本編の座標の 6 と見て、元の MOD の画面から測った所をそのまま書く
    protected const float Px = 1f / 75f;

    public abstract RowLook Row { get; }
    /// <summary>役職の頁の設定の行: 役職の色を暗くした札に白い字</summary>
    public RowLook RoleRow(Color role)
    {
        var plate = Color.Lerp(new Color(0.12f, 0.12f, 0.14f), role, 0.45f);
        // 白い字が読める暗さまで落とす
        float lum = plate.r * 0.3f + plate.g * 0.59f + plate.b * 0.11f;
        if (lum > 0.3f) plate = new Color(plate.r * 0.3f / lum, plate.g * 0.3f / lum, plate.b * 0.3f / lum);
        return new() { Plate = (_, _, _) => plate, Name = (_, _, _) => Color.white };
    }
    /// <summary>役職を五十音の行ごとに畳むか</summary>
    public abstract bool Folds { get; }
    public abstract string TitleOf(TabGroup tab);
    /// <summary>役職の行の「?」の左に置くボタン</summary>
    public abstract Button SideButton(RoleEntry entry, Action open);
    /// <summary>役職の行の右端に置く、L の役職のアイコン</summary>
    public static Picture MarkOf(RoleEntry e) => e.Role is CustomRoles role ? VanillaArt.Icon(RoleStyles.Icon(role), 0.32f, RowLook.Dark(e.Color)) : null;
    /// <summary>全般の頁に、モードと配役の設定もまとめて並べるか</summary>
    public virtual bool OneMainPage => false;

    public override bool Built => StylePage.Built;
    public override bool Handles(int tab) => StylePage.Handles(tab);
    public override void Build(GameOptionsMenu menu) => StylePage.Build(menu);
    public override void Show(int tab, string query) => StylePage.Show(tab, query);
    public override void RefreshFromOutside() => StylePage.RefreshFromOutside();
    public override void Tick()
    {
        StylePage.Tick();
        TickRoom();
    }

    // ---- 板の上のボタンの列 ----

    private static UiScreen bar;
    private static float resetAt = -100f, nextRoom;
    private static Label people, clock;

    public override void CreateBar(Transform parent, Vector3 topLeft, int layer)
    {
        DropBar();
        if (!UiAssets.Box) return;
        bar = Screen("Tohl_StyleBar", parent, topLeft, layer);
        DrawBar();
    }

    public override void Forget()
    {
        StylePage.Reset();
        DropBar();
    }

    private static void DropBar()
    {
        people = clock = null;
        if (bar == null) return;
        bar.Clear();
        if (bar.Alive) Object.Destroy(bar.Root.gameObject);
        bar = null;
    }

    // 画面の左上から測った所に置く
    protected static void Put(Layers all, Widget w, float x, float y) => all.Add(w, x * Px, y * Px);

    protected void DrawBar()
    {
        if (bar == null || !bar.Alive) return;
        var all = new Layers(8f, 1f);
        Put(all, Tool(VanillaArt.Turn, "MenuStyle.Reset", "MenuStyle.ResetInfo", new Color(0.5f, 0.14f, 0.14f), ResetAll), 36, 30);
        Put(all, Tool(VanillaArt.Copy, "MenuStyle.Copy", "MenuStyle.CopyInfo", new Color(0.14f, 0.33f, 0.52f), () => MenuHints.Say(PresetStore.CopyCode(MenuHints.Say))), 85.5f, 30);
        Put(all, Tool(VanillaArt.Copy, "MenuStyle.Load", "MenuStyle.LoadInfo", new Color(0.14f, 0.42f, 0.24f), () => { MenuHints.Say(PresetStore.PasteCode(s => { MenuHints.Say(s); StylePage.Rebuild(); })); StylePage.Rebuild(); }), 135, 30);
        people = RoomLabel();
        clock = RoomLabel();
        Put(all, RoomBox(people), 187, 30);
        Put(all, RoomBox(clock), 187, 52.5f);
        BarParts(all);
        bar.Set(all);
        nextRoom = 0f;
    }

    /// <summary>戻す・写す・貼ると人数の右に置く物</summary>
    protected abstract void BarParts(Layers all);

    protected Button OnlyOnButton(float w, float h) => Text(Tr(StylePage.OnlyOn ? "MenuStyle.OnlyOn" : "MenuStyle.OnlyOff"), w * Px,
        StylePage.OnlyOn ? new Color(0.45f, 0.45f, 0.72f) : new Color(0.02f, 0.32f, 0.17f), () => { StylePage.ToggleOnlyOn(); DrawBar(); }, h * Px);

    protected static Button ToolsButton(float w, float h) => Text(Tr("MenuStyle.Tools"), w * Px, new Color(0.16f, 0.36f, 0.6f), StylePage.OpenTools, h * Px);

    private static Label RoomLabel() => new("", 1.35f) { Bold = true, NoWrap = true, Width = 62 * Px, MinFontSize = 0.8f, TextAlign = TextAlignmentOptions.Center };
    private static Widget RoomBox(Label text) => new Box(text) { Size = new Vector2(74 * Px, 20 * Px), Padding = Vector2.zero, Color = new Color(0.3f, 0.32f, 0.34f), Fill = new Color(0.03f, 0.03f, 0.04f), Radius = 0.03f };

    // 部屋の人数と、部屋が閉じるまでの時間 (ローカルの部屋には無い)
    private static void TickRoom()
    {
        if (people == null || Time.unscaledTime < nextRoom) return;
        nextRoom = Time.unscaledTime + 0.5f;
        var gdm = GameData.Instance;
        int max = Main.NormalOptions != null ? Main.NormalOptions.MaxPlayers : 15;
        Write(people, $"<color=#ffe34d>{(gdm ? gdm.PlayerCount : 0)}/{max}</color>");
        float left = GameStartManagerPatch.LobbyTimer;
        bool online = AmongUsClient.Instance && AmongUsClient.Instance.NetworkMode == NetworkModes.OnlineGame;
        Write(clock, online ? $"{Mathf.Max(0, (int)left) / 60}:{Mathf.Max(0, (int)left) % 60:00}" : Tr("MenuStyle.Local"));
    }

    private static void Write(Label label, string text)
    {
        if (label.Content != text) label.SetText(text);
    }

    // 灰色の枠に、絵と短い字を入れた四角いボタン
    private static Button Tool(string icon, string name, string info, Color fill, Action act)
    {
        Button b = null;
        var face = new Stack(false, VanillaArt.Icon(icon, 0.27f, Color.white), new Label(Tr(name), 1.2f) { Bold = true, NoWrap = true, Width = 40 * Px, MinFontSize = 0.7f, TextAlign = TextAlignmentOptions.Center }) { Gap = 0.01f };
        b = new Button(face, act)
        {
            Size = new Vector2(45 * Px, 45 * Px), Padding = Vector2.zero, Color = new Color(0.5f, 0.52f, 0.55f), Fill = fill, Radius = 0.08f,
            OnHover = () => { if (b.BackRenderer) Tooltip.Show(b.BackRenderer.transform, Tr(info)); },
            OnUnhover = Tooltip.Hide,
        };
        return b;
    }

    private static void ResetAll()
    {
        if (!SettingsPages.CanEdit()) { MenuHints.Say(Tr("PresetPage.OnlyHost")); return; }
        if (Time.unscaledTime - resetAt > ArmSeconds)
        {
            resetAt = Time.unscaledTime;
            MenuHints.Say(Tr("MenuStyle.ResetAgain"));
            return;
        }
        resetAt = -100f;
        int n = SettingsPages.ResetAll();
        StylePage.Rebuild();
        MenuHints.Say(string.Format(Tr("MenuStyle.ResetDone"), n));
    }

    // ---- 部品 ----

    protected static string Tr(string key) => Translator.GetString(key);
    protected static int TabNum(TabGroup tab) => ModGameOptionsMenu.FirstModTab + (int)tab;

    /// <summary>上に並べる四角い絵の札 (L のクルーの絵か本編のアイコン・名前付き)。押すとその頁を開く</summary>
    protected static Button Tile(string crew, string icon, string name, Color color, int tab, bool on)
    {
        const float inner = TileSize - 0.03f;
        var art = crew != null ? new Picture(GameSettingMenuPatch.CrewArt(crew), inner, 0.46f) { Fit = true } : VanillaArt.Icon(icon, 0.36f, Color.white);
        var face = new Layers(inner, inner);
        if (art != null) face.Add(art, (inner - art.Size.x) / 2f, crew != null ? 0.02f : 0.07f);
        face.Add(new Box(new Label(name, 1.05f) { Bold = true, NoWrap = true, Width = inner - 0.06f, MinFontSize = 0.55f, TextAlign = TextAlignmentOptions.Center })
        { Size = new Vector2(inner, 0.17f), Padding = Vector2.zero, Color = new Color(0f, 0f, 0f, 0.75f), Fill = new Color(0f, 0f, 0f, 0f), Radius = 0.02f }, 0f, 0f, bottom: true);
        Button b = null;
        b = new Button(face, () => GameSettingMenuPatch.Open(tab))
        {
            Size = new Vector2(TileSize, TileSize), Padding = Vector2.zero, Radius = 0.02f,
            Color = on ? new Color(0.45f, 1f, 0.75f) : Color.Lerp(color, Color.black, 0.35f), Fill = Color.Lerp(color, new Color(0.08f, 0.09f, 0.11f), 0.62f), Hover = new Color(0.45f, 1f, 0.75f),
        };
        return b;
    }

    protected const float TileSize = 50 * Px, TileStep = 57.2f * Px;
}
