// Based on https://github.com/haru03741-glitch/More-Roles-Plus src/Options/SettingsMenu.cs (GPL-3.0),
// which is based on https://github.com/waffle-ful/Aeterna-End-K-not Patches/GameOptionsMenuPatch.cs (GPL-3.0)
// 画面の枠は本編の大きさのまま。左の列の上の 4 つの札 (あそび方 / 役職 / ルール / プリセット) で大きく分け、
// その下の列に、選んだ札の中の頁だけを並べる。板の上の検索欄はどの頁からでも全部の設定を探す
using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using TMPro;
using UnityEngine;
using TownOfHostL.Core.Modes;
using Object = UnityEngine.Object;

namespace TownOfHostL;

[HarmonyPatch(typeof(GameSettingMenu))]
[TownOfHostL.Core.Modes.PatchBundle(TownOfHostL.Core.Modes.PatchBundles.Settings)]
public class GameSettingMenuPatch
{
    public enum GameSettingMenuTab
    {
        GamePresets = 0,
        GameSettings,
        RoleSettings,
        Mod_MainSettings,
        Mod_ImpostorRoles,
        Mod_MadmateRoles,
        Mod_CrewmateRoles,
        Mod_NeutralRoles,
        Mod_UnitRoles,
        Mod_AddOns,

        MaxCount,
    }

    private static GameOptionsMenu templateGameOptionsMenu;
    private static PassiveButton templateGameSettingsButton;

    public static bool PresetChanged = false;

    private static string PresetChangedWarning
        => $"\n\n<color=#ffff00><b>{Translator.GetString("PresetChangedWarning")}</b></color>";

    public static void NotifyPresetChanged()
    {
        PresetChanged = true;

        var menu = Object.FindObjectOfType<GameSettingMenu>();
        if (menu == null || menu.MenuDescriptionText == null) return;

        menu.MenuDescriptionText.DestroyTranslator();
        if (!menu.MenuDescriptionText.text.Contains(PresetChangedWarning))
            menu.MenuDescriptionText.text += PresetChangedWarning;
    }

    // 頁の置き場にする画面 (本編のゲーム設定の画面の複製)。全般の頁と、役職の区分・検索の結果の頁 (RoleBrowser 1 つ) で 1 枚ずつ
    static GameOptionsMenu ModTab;
    static GameOptionsMenu RoleHost;
    static GameOptionsMenu PresetHost;
    static GameOptionsMenu ModeHost;
    static GameOptionsMenu AssignHost;
    static GameOptionsMenu PlayHost;
    static GameOptionsMenu EasyHost;
    static GameOptionsMenu WordsHost;
    static GameOptionsMenu StyleHost;
    static GameOptionsMenu AddonHost;
    static SettingsSearchBox SearchBox;
    // 検索欄の今の語 (検索の結果の頁を出している間だけ頁に渡す)
    static string searchQuery = "";
    static GameSettingMenu OpenMenu;
    static int ReturnTab = 1;

    // 左の列 (設定画面の座標・More Roles Plus と同じ寸法)。X は本編のタブのボタンと同じ所。
    // ボタンが CatFitCount 個を超えたら、同じ高さに収まるよう間隔とボタンの高さを詰める
    const float CatX = -2.96f, CatTopY = 0.93f, CatStepY = 0.42f;
    const float CatScaleX = 1f, CatScaleY = 0.74f;
    const int CatFitCount = 7;
    // 大きな分かれ道の札 (MenuRail) の中心の高さと幅
    const float RailY = 1.62f, RailW = 2.62f;
    // 区分の絵: ボタンの高さに対する絵の高さ (クルーの絵・アイコン)・選んだ時の大きさ
    const float CatArtHeight = 1.05f, CatIconHeight = 0.8f, CatArtPicked = 1.15f;
    static readonly Vector2 SearchBoxPosition = new(-2.3f, 2.6f);
    const float SearchBoxWidth = 2.1f;
    static readonly Vector2 JumpButtonPosition = new(-0.47f, 2.6f);
    const float SearchBoxHeight = 0.42f;
    // チュートリアルの「使い方」ボタン (項目へ移動のボタンの右)
    const float TourButtonX = 0.82f;

    // 今のモードで開ける頁か (ほかの札の中の頁も含む)。チュートリアルが使う
    internal static bool HasTab(int tabNum) => Available(tabNum);

    // 左の列のボタンを押した時と同じように頁を替える
    internal static void OpenTab(int tabNum)
    {
        if (OpenMenu && HasTab(tabNum)) OpenMenu.ChangeTab(tabNum, false);
    }

    // 左の列のボタン (押すと出すタブの番号)
    sealed class Cat
    {
        public PassiveButton Button;
        public int TabNum;
        public TabGroup? Tab; // null = 本編のゲーム設定 (Presets の時はプリセット)
        public bool Presets;
        public bool Mode; // 今のモードだけの設定の頁
        public bool Assign; // 配役設定の頁
        public bool Play; // あそび方の頁
        public bool Easy; // かんたん設定の頁
        public bool Words; // 文の書き換え
        public bool Active; // 出る役職の一覧
        public bool Addon; // アドオン
        public TextMeshPro Label;
        public string Shown; // 字に書いた今の文
        public Transform Art;
        public Vector3 ArtPos, ArtScale;
        public int ArtOrder;
        public float ArtLift; // 選んだ時に持ち上げる高さ (クルーの絵だけ)
    }
    static readonly List<Cat> Cats = new();

    static readonly Dictionary<TabGroup, string> CategoryColors = new()
    {
        [TabGroup.ModMainSettings] = "#ffef3a",
        [TabGroup.ImpostorRoles] = "#ff3b3b",
        [TabGroup.MadmateRoles] = "#ff6a3d",
        [TabGroup.CrewmateRoles] = "#8cffff",
        [TabGroup.NeutralRoles] = "#ffab1b",
        [TabGroup.UnitRoles] = "#c6f26e",
        [TabGroup.Addons] = "#ff9ae8",
        [TabGroup.GhostRoles] = "#b3d9ff",
    };
    const string GameCategoryColor = "#8aa2ff";

    // モードの頁のボタンの字 (今のモードで替わる)
    static string ModeLabel() => string.Format(Translator.GetString("MenuCat.ModeOf"), SettingsUI.SettingsPages.ModeTitle());

    static string LabelOf(Cat cat) =>
        SettingsUI.MenuStyle.Now?.LabelOf(cat.TabNum) is { } styled ? styled
        : cat.Presets ? Translator.GetString("MenuCat.Presets")
        : cat.Mode ? ModeLabel()
        : cat.Assign ? Translator.GetString("MenuCat.Assign")
        : cat.Play ? Translator.GetString("MenuCat.Play")
        : cat.Easy ? Translator.GetString("MenuCat.Easy")
        : cat.Words ? Translator.GetString("MenuCat.Words")
        : cat.Addon ? Translator.GetString("MenuCat.Addon")
        : cat.Active ? ActiveLabel()
        : CategoryLabel(cat.Tab);

    static readonly Color ActiveColor = new(0.55f, 0.9f, 0.6f, 1f);

    static string ActiveLabel()
    {
        int lit = 0;
        foreach (var option in Options.CustomRoleSpawnChances.Values)
            if (option.IsShown() && option.GetInt() > 0) lit++;
        return $"{Translator.GetString("MenuCat.Active")}<size=80%>  {lit}</size>";
    }

    // ---- 大きな分かれ道 (左の列の上の札) ----

    static SettingsUI.MenuSection SectionOf(int tab)
    {
        if (tab == ModGameOptionsMenu.PresetTab || tab == ModGameOptionsMenu.AddonTab) return SettingsUI.MenuSection.Presets;
        if (tab == ModGameOptionsMenu.PlayTab || tab == ModGameOptionsMenu.ModeTab || tab == ModGameOptionsMenu.EasyTab) return SettingsUI.MenuSection.Mode;
        if (tab < ModGameOptionsMenu.FirstModTab || tab == ModGameOptionsMenu.WordsTab || tab == ModGameOptionsMenu.FirstModTab + (int)TabGroup.ModMainSettings) return SettingsUI.MenuSection.Rules;
        return SettingsUI.MenuSection.Roles;
    }

    // 今の左の列の中身・札ごとに最後に開いていた頁・画面を閉じる前に開いていた頁 (次に開いた時もそこから)
    static SettingsUI.MenuSection section = SettingsUI.MenuSection.Mode;
    static readonly Dictionary<SettingsUI.MenuSection, int> lastTabOf = new();
    static int lastTab = -1;

    static void PickSection(SettingsUI.MenuSection to)
    {
        if (!OpenMenu) return;
        if (Remote && to == SettingsUI.MenuSection.Presets) { SettingsUI.MenuHints.Say(Translator.GetString("RemoteSettings.HostPage")); return; }
        if (to == SettingsUI.MenuSection.Roles && !RolesUsable()) { SettingsUI.MenuHints.Show("MenuHint.NoRoles"); return; }
        int tab = lastTabOf.TryGetValue(to, out int t) && Available(t) ? t : to switch
        {
            SettingsUI.MenuSection.Mode => ModGameOptionsMenu.PlayTab,
            SettingsUI.MenuSection.Rules => 1,
            SettingsUI.MenuSection.Presets => ModGameOptionsMenu.PresetTab,
            _ => FirstRoleTab(),
        };
        OpenMenu.ChangeTab(tab, false);
    }

    internal static void Open(int tab)
    {
        if (OpenMenu && Available(tab)) OpenMenu.ChangeTab(tab, false);
    }

    // 今のモードに、役職の札の中で開ける頁があるか (タスクバトルなどには無い)
    static bool RolesUsable()
    {
        var (_, _, assign, tabs) = ShownCats();
        return assign || RoleTabsOf(tabs);
    }

    static bool RoleTabsOf(HashSet<TabGroup> tabs)
    {
        foreach (var t in tabs) if (t != TabGroup.ModMainSettings) return true;
        return false;
    }

    internal static int FirstRoleTab()
    {
        var (_, _, _, tabs) = ShownCats();
        if (!RoleTabsOf(tabs)) return ModGameOptionsMenu.AssignTab;
        return tabs.Contains(TabGroup.ImpostorRoles) ? ModGameOptionsMenu.FirstModTab + (int)TabGroup.ImpostorRoles : ModGameOptionsMenu.FirstModTab + (int)tabs.Min();
    }

    /// <summary>画面パックの見た目で設定画面を開いているか</summary>
    internal static bool StyledOpen => OpenMenu && SettingsUI.MenuStyle.On;

    // ホストの PC にある物 (プリセット・アドオン・文・役職の組をまとめて作る「かんたん設定」) の頁は、モデレーターの画面には出さない
    static bool HostTab(int tab) => tab == ModGameOptionsMenu.EasyTab || tab == ModGameOptionsMenu.PresetTab || tab == ModGameOptionsMenu.AddonTab || tab == ModGameOptionsMenu.WordsTab;
    static bool Remote => Modules.Net.RemoteSettings.Allowed;

    internal static bool Available(int tab)
    {
        if (Remote && HostTab(tab)) return false;
        if (tab == 0) return SettingsUI.MenuStyle.On;
        if (tab == 1 || tab == ModGameOptionsMenu.PlayTab || tab == ModGameOptionsMenu.PresetTab || tab == ModGameOptionsMenu.WordsTab || tab == ModGameOptionsMenu.AddonTab) return true;
        if (tab < ModGameOptionsMenu.FirstModTab || tab == ModGameOptionsMenu.SearchTab) return false;
        if (tab == ModGameOptionsMenu.EasyTab) return SettingsUI.EasyPage.Usable;
        var (mode, general, assign, tabs) = ShownCats();
        if (tab == ModGameOptionsMenu.ModeTab) return mode;
        if (tab == ModGameOptionsMenu.AssignTab) return assign;
        if (tab == ModGameOptionsMenu.ActiveTab) return RoleTabsOf(tabs);
        var group = (TabGroup)(tab - ModGameOptionsMenu.FirstModTab);
        return group == TabGroup.ModMainSettings ? general : tabs.Contains(group);
    }

    static void EnsureSection(int tab)
    {
        if (tab == ModGameOptionsMenu.SearchTab) { SettingsUI.MenuRail.Select(null); return; }
        lastTab = tab;
        if (SettingsUI.MenuStyle.On)
        {
            if (Cats.Count == 0) BuildCats(OpenMenu);
            return;
        }
        var to = SectionOf(tab);
        lastTabOf[to] = tab;
        if (to != section || Cats.Count == 0)
        {
            section = to;
            BuildCats(OpenMenu);
        }
        SettingsUI.MenuRail.Select(to);
    }

    static string HintOf(int tab)
    {
        if (SettingsUI.MenuStyle.On) return null;
        if (tab == ModGameOptionsMenu.PresetTab || tab == ModGameOptionsMenu.WordsTab || tab == ModGameOptionsMenu.AddonTab) return null;
        if (tab == ModGameOptionsMenu.PlayTab) return "MenuHint.Play";
        if (tab == ModGameOptionsMenu.EasyTab) return "MenuHint.Easy";
        if (tab == ModGameOptionsMenu.SearchTab || tab == 1 || tab == ModGameOptionsMenu.ModeTab || tab == ModGameOptionsMenu.AssignTab
            || tab == ModGameOptionsMenu.FirstModTab + (int)TabGroup.ModMainSettings)
            // 行の案内はダブルクリック・Shift・マウスを重ねる、の PC の操作だけなので、スマホでは出さない
            return TownOfHostL.Platform.PlatformInfo.Touch ? null : "MenuHint.Rows";
        return "MenuHint.Roles";
    }

    internal static Color CatColor(TabGroup? tab)
    {
        var hex = tab is TabGroup t && CategoryColors.TryGetValue(t, out var c) ? c : GameCategoryColor;
        return TownOfHostL.Platform.HtmlColor.TryParse(hex, out var col) ? col : Color.white;
    }

    static string CategoryLabel(TabGroup? tab)
    {
        if (tab is not TabGroup group) return Translator.GetString("MenuCat.Game");
        var name = Translator.GetString($"MenuCat.{group}");
        if (group == TabGroup.ModMainSettings) return name;

        int total = 0, lit = 0;
        foreach (var option in Options.CustomRoleSpawnChances.Values)
        {
            if (option.Tab != group || !option.IsShown()) continue;
            total++;
            if (option.GetInt() > 0) lit++;
        }
        return total == 0 ? name : $"{name}<size=80%>  {lit}/{total}</size>";
    }

    // 出る役職の数が変わった時 (出現率の項目は子を持つので RefreshChildSettings から呼ばれる)
    public static void RefreshCategoryLabels()
    {
        if (OpenMenu == null) return;
        // モードを変えると出す頁が変わる (左の列を組み直す)
        if (ShownCatsKey() != builtCatsKey)
        {
            BuildCats(OpenMenu);
            return;
        }
        foreach (var cat in Cats)
        {
            if (cat.Label == null) continue;
            // 書き込みは字の組み直しを伴うので、変わった時だけ
            var text = LabelOf(cat);
            if (text == cat.Shown) continue;
            cat.Shown = text;
            cat.Label.text = text;
        }
    }

    // 頁の置き場の画面か (CreateSettings がどの頁を作るかを決める)
    internal static bool IsRoleHost(GameOptionsMenu menu) => menu && RoleHost && menu.Pointer == RoleHost.Pointer;
    internal static bool IsModTabMenu(GameOptionsMenu menu) => menu && ModTab && menu.Pointer == ModTab.Pointer;
    internal static bool IsPresetHost(GameOptionsMenu menu) => menu && PresetHost && menu.Pointer == PresetHost.Pointer;
    internal static bool IsModeHost(GameOptionsMenu menu) => menu && ModeHost && menu.Pointer == ModeHost.Pointer;
    internal static bool IsAssignHost(GameOptionsMenu menu) => menu && AssignHost && menu.Pointer == AssignHost.Pointer;
    internal static bool IsPlayHost(GameOptionsMenu menu) => menu && PlayHost && menu.Pointer == PlayHost.Pointer;
    internal static bool IsEasyHost(GameOptionsMenu menu) => menu && EasyHost && menu.Pointer == EasyHost.Pointer;
    internal static bool IsWordsHost(GameOptionsMenu menu) => menu && WordsHost && menu.Pointer == WordsHost.Pointer;
    internal static bool IsAddonHost(GameOptionsMenu menu) => menu && AddonHost && menu.Pointer == AddonHost.Pointer;
    internal static bool IsStyleHost(GameOptionsMenu menu) => menu && StyleHost && menu.Pointer == StyleHost.Pointer;
    internal static bool IsPageHost(GameOptionsMenu menu) => IsStyleHost(menu) || IsAddonHost(menu) || IsWordsHost(menu) || IsRoleHost(menu) || IsModTabMenu(menu) || IsPresetHost(menu) || IsModeHost(menu) || IsAssignHost(menu) || IsPlayHost(menu) || IsEasyHost(menu);

    // 左の列の一番下のボタンのすぐ下 (世界座標の左上と幅)。役職の区分ではここに絞り込みの札を置く
    internal static bool CatFoot(out Vector3 topLeft, out float width)
    {
        topLeft = default;
        width = 0f;
        if (Cats.Count == 0) return false;
        var btn = Cats[Cats.Count - 1].Button;
        var col = btn ? btn.GetComponent<Collider2D>() : null;
        if (!col) return false;
        var b = col.bounds;
        topLeft = new Vector3(b.min.x, b.min.y - b.size.y * 0.25f, b.center.z);
        width = b.size.x;
        return true;
    }

    // 左の列のボタン 1 つ (本編のゲーム設定のボタンの複製・押す音と当てた時の見た目は本編のまま)
    static void AddCat(GameSettingMenu menu, Cat cat, float step, float scaleY)
    {
        var proto = templateGameSettingsButton;
        var btn = Object.Instantiate(proto, menu.GameSettingsButton.transform.parent);
        string key = cat.Presets ? "Presets" : cat.Mode ? "Mode" : cat.Assign ? "Assign" : cat.Play ? "Play" : cat.Easy ? "Easy" : cat.Active ? "Active" : cat.Words ? "Words" : cat.Addon ? "Addon" : cat.Tab?.ToString() ?? "Game";
        btn.name = "Cat_" + key;
        btn.gameObject.SetActive(true);
        var z = proto.transform.localPosition.z;
        btn.transform.localPosition = new Vector3(CatX, CatTopY - Cats.Count * step, z);
        var ps = proto.transform.localScale;
        // 本編のボタンの形のまま置く見た目 (TOH-K)
        var place = SettingsUI.MenuStyle.Now?.PlaceOf(cat.TabNum);
        if (place is { } at)
        {
            btn.transform.localPosition = proto.transform.localPosition + (Vector3)at.at;
            btn.transform.localScale = new Vector3(ps.x * at.scale.x, ps.y * at.scale.y, ps.z);
            var text = btn.GetComponentInChildren<TextMeshPro>();
            text.DestroyTranslator();
            text.enableWordWrapping = false;
            text.enableAutoSizing = true;
            text.fontSizeMin = 1f;
            text.fontSizeMax = text.fontSize;
            text.text = LabelOf(cat);
            if (cat.TabNum >= ModGameOptionsMenu.FirstModTab) btn.selectedSprites.GetComponent<SpriteRenderer>().color = SettingsUI.MenuStyle.Now.CatPicked;
            cat.Button = btn;
            cat.Label = text;
            cat.Shown = text.text;
            Ready(menu, cat);
            return;
        }
        btn.transform.localScale = new Vector3(ps.x * CatScaleX, ps.y * scaleY, ps.z);

        // 字: 縦横の縮みを揃え (横だけ潰れないよう)、はみ出す分は自動で小さくする
        var label = btn.GetComponentInChildren<TextMeshPro>();
        label.DestroyTranslator();
        float fix = scaleY / CatScaleX;
        var ls = label.transform.localScale;
        label.transform.localScale = new Vector3(ls.x * fix, ls.y, ls.z);
        var rt = label.rectTransform;
        rt.sizeDelta = new Vector2(rt.sizeDelta.x / fix, rt.sizeDelta.y);
        label.enableWordWrapping = false;
        label.enableAutoSizing = true;
        label.fontSizeMin = 1f;
        label.fontSizeMax = label.fontSize;
        label.alignment = TextAlignmentOptions.Center;
        label.text = LabelOf(cat);

        var c = cat.Presets ? SettingsUI.PresetPage.TabColor : cat.Mode ? SettingsUI.SettingsPages.ModeColor() : cat.Assign ? SettingsUI.SettingsPages.AssignColor
            : cat.Play ? SettingsUI.ModePage.TabColor : cat.Easy ? SettingsUI.EasyPage.TabColor : cat.Active ? ActiveColor : cat.Words ? SettingsUI.WordsPage.TabColor : cat.Addon ? SettingsUI.AddonsPage.TabColor : CatColor(cat.Tab);
        btn.inactiveSprites.GetComponent<SpriteRenderer>().color = new Color(c.r * 0.55f, c.g * 0.55f, c.b * 0.55f, 1f);
        btn.activeSprites.GetComponent<SpriteRenderer>().color = c;
        btn.selectedSprites.GetComponent<SpriteRenderer>().color = c;

        cat.Button = btn;
        cat.Label = label;
        cat.Shown = label.text;
        if (SettingsUI.MenuStyle.On)
        {
            StyleCat(cat);
            btn.transform.localPosition = new Vector3(CatX + 0.1f, Cats.Count == 0 ? StyleTopY : StyleTopY - 0.1f - Cats.Count * StyleStepY, z);
        }
        else AddCatArt(cat, c);
        Ready(menu, cat);
    }

    static void Ready(GameSettingMenu menu, Cat cat)
    {
        var btn = cat.Button;
        btn.OnMouseOver = new UnityEngine.Events.UnityEvent();
        btn.OnMouseOut = new UnityEngine.Events.UnityEvent();
        btn.OnClick = new();
        btn.OnClick.AddListener(TabAction(cat.TabNum));
        menu.ControllerSelectable.Add(btn);
        Cats.Add(cat);
    }

    // 画面パックの左の列: 札の左に四角い絵・字は右寄せ・色は見た目が決める
    const float StyleTopY = 0.95f, StyleStepY = 0.345f, StyleScaleY = 0.6f;

    static void StyleCat(Cat cat)
    {
        var style = SettingsUI.MenuStyle.Now;
        var btn = cat.Button;
        var bg = btn.inactiveSprites.GetComponent<SpriteRenderer>();
        bg.color = style.CatFill(cat.TabNum);
        btn.activeSprites.GetComponent<SpriteRenderer>().color = style.CatFill(cat.TabNum);
        btn.selectedSprites.GetComponent<SpriteRenderer>().color = style.CatPicked;
        var label = cat.Label;
        label.alignment = TextAlignmentOptions.Right;
        label.color = style.CatText;
        var sprite = CrewArtOf(cat) is { } crew ? CrewArt(crew) : SettingsUI.VanillaArt.Get(IconOf(cat));
        if (!sprite) return;
        var b = bg.bounds;
        var go = new GameObject("CatArt") { layer = btn.gameObject.layer };
        go.transform.SetParent(btn.transform, false);
        var sr = go.AddComponent<SpriteRenderer>();
        sr.sprite = sprite;
        sr.sortingOrder = bg.sortingOrder + 1;
        var ls = btn.transform.lossyScale;
        float size = b.size.y * 0.78f / sprite.bounds.size.y;
        go.transform.localScale = new Vector3(size / ls.x, size / ls.y, 1f);
        go.transform.position = new Vector3(b.min.x + b.size.y * 0.95f, b.center.y, bg.transform.position.z - 0.01f);
        if (label.sortingOrder <= sr.sortingOrder + 1) label.sortingOrder = sr.sortingOrder + 2;
        float edge = label.transform.InverseTransformPoint(new Vector3(b.min.x + b.size.y * 1.6f, b.center.y, b.center.z)).x;
        label.margin = new Vector4(Mathf.Max(edge - label.rectTransform.rect.xMin, 0f), 0f, 0.05f, 0f);
    }

    // 区分のボタンへ渡す処理は頁の番号ごとに 1 回だけ il2cpp の形へ変え、押された時に今開いている画面を引く
    // (画面を開くたびに変えると、変えた分が解放されずに残る。画面を捕まえると閉じた画面も残る)
    static readonly Dictionary<int, UnityEngine.Events.UnityAction> tabActions = new();
    static UnityEngine.Events.UnityAction TabAction(int tabNum)
    {
        if (!tabActions.TryGetValue(tabNum, out var a))
        {
            a = (Action)(() => { if (OpenMenu) OpenMenu.ChangeTab(tabNum, false); });
            tabActions[tabNum] = a;
        }
        return a;
    }

    // クルーの絵のある頁 (Resources/MenuCat_<名前>.png)。無い頁 (あそび方・今のモード・出る役職) は null
    static string CrewArtOf(Cat cat) =>
        cat.Play || cat.Easy || cat.Mode || cat.Active || cat.Words || cat.Addon || cat.Tab == TabGroup.GhostRoles ? null
        : cat.Presets || cat.Assign ? "Presets"
        : cat.Tab?.ToString() ?? "Game";

    // クルーの絵の無い頁に置く、本編のアイコン
    static string IconOf(Cat cat) =>
        cat.Play || cat.Easy ? SettingsUI.VanillaArt.Runner
        : cat.Words ? SettingsUI.VanillaArt.Copy
        : cat.Active ? SettingsUI.VanillaArt.Crowd
        : cat.Tab == TabGroup.GhostRoles ? SettingsUI.VanillaArt.Ghost
        : SettingsUI.VanillaArt.Cog;

    internal static Sprite CrewArt(string name) => Utils.LoadSprite($"TownOfHost_L.Resources.MenuCat_{name}.png", 100f, mipmaps: true);

    // ボタンの左端に頁の絵 (クルーの絵か、本編のアイコン)。字は絵の右の残りの幅へ寄せる
    static void AddCatArt(Cat cat, Color tint)
    {
        var btn = cat.Button;
        var bg = btn.inactiveSprites.GetComponent<SpriteRenderer>();
        string crew = CrewArtOf(cat), icon = crew == null ? IconOf(cat) : null;
        var sprite = crew != null ? CrewArt(crew) : SettingsUI.VanillaArt.Get(icon);
        if (bg == null || sprite == null) return;
        var t = btn.transform;
        var b = bg.bounds;
        Vector3 min = t.InverseTransformPoint(b.min), max = t.InverseTransformPoint(b.max);
        float h = max.y - min.y;
        var ls = t.lossyScale;
        float aspect = ls.y / ls.x; // ボタンは縦横で縮みが違うので、絵の横を戻す
        float artH = h * (crew != null ? CatArtHeight : CatIconHeight);

        var go = new GameObject("CatArt");
        go.layer = btn.gameObject.layer;
        go.transform.SetParent(t, false);
        var sr = go.AddComponent<SpriteRenderer>();
        sr.sprite = sprite;
        sr.color = crew != null || SettingsUI.VanillaArt.IsPainted(icon) ? Color.white : Color.Lerp(tint, Color.white, 0.55f);
        sr.sortingOrder = bg.sortingOrder + 1;
        float s = artH / sprite.bounds.size.y;
        go.transform.localScale = new Vector3(s * aspect, s, 1f);
        // 絵の中心をボタンの左の縁から同じ幅の所へ (絵ごとに横幅が違っても縦に揃う)。クルーは足をボタンの下の縁に乗せ、頭を少し上へ出す
        float y = crew != null ? min.y + h * 0.04f + artH / 2f : (min.y + max.y) / 2f;
        go.transform.localPosition = new Vector3(min.x, y, -0.01f);
        go.transform.position += new Vector3(b.min.x + b.size.y * 0.75f - sr.bounds.center.x, 0f, 0f);
        cat.Art = go.transform;
        cat.ArtPos = go.transform.localPosition;
        cat.ArtScale = go.transform.localScale;
        cat.ArtOrder = sr.sortingOrder;
        cat.ArtLift = crew != null ? h * 0.07f : 0f;

        var label = cat.Label;
        if (label.sortingOrder <= sr.sortingOrder + 1) label.sortingOrder = sr.sortingOrder + 2;
        // 字の左の余白 = 絵の右端まで
        float edge = label.transform.InverseTransformPoint(new Vector3(b.min.x + b.size.y * 1.3f, b.center.y, b.center.z)).x;
        float m = edge - label.rectTransform.rect.xMin;
        if (m > 0f) label.margin = new Vector4(m, 0f, 0f, 0f);
    }

    static void PlaceDescription(GameSettingMenu menu)
    {
        var desc = menu.MenuDescriptionText;
        var last = Cats.Count > 0 ? Cats[^1].Button : null;
        var col = last != null ? last.GetComponent<Collider2D>() : null;
        var panel = menu.transform.FindChild("PanelSprite");
        var panelSr = panel != null ? panel.GetComponent<SpriteRenderer>() : null;
        if (desc != null && SettingsUI.MenuStyle.Now is { } style)
        {
            RestoreDesc(desc);
            desc.gameObject.SetActive(style.ShowsCrewHelp);
            return;
        }
        if (desc == null || col == null || panelSr == null) return;
        var parent = last.transform.parent;
        descParent = parent;
        var cMin = parent.InverseTransformPoint(col.bounds.min);
        var cMax = parent.InverseTransformPoint(col.bounds.max);
        float lowest = cMin.y;
        foreach (var r in last.GetComponentsInChildren<Renderer>(true))
        {
            if (!r || !r.enabled || !r.gameObject.activeInHierarchy) continue;
            lowest = Mathf.Min(lowest, parent.InverseTransformPoint(r.bounds.min).y);
        }
        float h = cMax.y - cMin.y;
        float top = lowest - h * 0.35f;
        float bottom = parent.InverseTransformPoint(panelSr.bounds.min).y + h * 0.5f;
        if (top <= bottom) return;
        descTop = top;
        descBottom = bottom;
        descLeft = cMin.x;
        descWidth = cMax.x - cMin.x;

        desc.DestroyTranslator();
        var t = desc.transform;
        t.SetParent(parent, false);
        var rt = desc.rectTransform;
        rt.pivot = new Vector2(0f, 1f);
        desc.alignment = TextAlignmentOptions.TopLeft;
        desc.enableWordWrapping = true;
        desc.enableAutoSizing = false;
        if (DescBaseSize <= 0f) DescBaseSize = desc.fontSize;
        LayoutDescription(desc, 0f);
        desc.gameObject.SetActive(true);
        FitDescription(desc);
    }

    // 説明の字の、本編での置き場と形 (L の画面では左の列の下へ移すので、画面パックの見た目へ替えた時に戻す)
    static (IntPtr menu, Transform parent, Vector3 pos, Vector3 scale, Vector2 size, Vector2 pivot, TextAlignmentOptions align, bool wrap, bool auto, float font, float min, float max, TextOverflowModes over) descHome;

    static void RememberDesc(GameSettingMenu menu)
    {
        var d = menu.MenuDescriptionText;
        if (!d || descHome.menu == menu.Pointer) return;
        var t = d.rectTransform;
        descHome = (menu.Pointer, t.parent, t.localPosition, t.localScale, t.sizeDelta, t.pivot, d.alignment, d.enableWordWrapping, d.enableAutoSizing, d.fontSize, d.fontSizeMin, d.fontSizeMax, d.overflowMode);
    }

    static void RestoreDesc(TextMeshPro d)
    {
        if (!descHome.parent) return;
        var t = d.rectTransform;
        t.SetParent(descHome.parent, false);
        t.pivot = descHome.pivot;
        t.sizeDelta = descHome.size;
        t.localScale = descHome.scale;
        t.localPosition = descHome.pos;
        d.alignment = descHome.align;
        d.enableWordWrapping = descHome.wrap;
        d.enableAutoSizing = descHome.auto;
        d.fontSize = descHome.font;
        d.fontSizeMin = descHome.min;
        d.fontSizeMax = descHome.max;
        d.overflowMode = descHome.over;
    }

    // 画面パックの見た目の説明の箱 (本編の「?」のクルー) の文
    static void StyleHelp(GameSettingMenu menu, int tab)
    {
        if (SettingsUI.MenuStyle.Now is not { ShowsCrewHelp: true } style || !menu.MenuDescriptionText || !TranslationController.Instance) return;
        var d = menu.MenuDescriptionText;
        d.DestroyTranslator();
        d.gameObject.SetActive(true);
        d.text = style.HelpOf(tab) ?? TranslationController.Instance.GetString(tab == 0 ? StringNames.GamePresetsDescription : StringNames.GameSettingsDescription);
    }

    static void ShowCrewHelp(GameSettingMenu menu) =>
        menu.transform.FindChild("What Is This?").gameObject.SetActive(SettingsUI.MenuStyle.Now?.ShowsCrewHelp == true);

    static Transform descParent;
    static float descTop, descBottom, descLeft, descWidth;

    static void LayoutDescription(TextMeshPro desc, float below)
    {
        if (descTop <= descBottom || !descParent || desc.transform.parent != descParent) return;
        var t = desc.transform;
        float top = descTop - below;
        desc.gameObject.SetActive(top - descBottom >= 0.35f);
        t.localPosition = new Vector3(descLeft, top, t.localPosition.z);
        var ls = t.localScale;
        if (ls.x > 0f && ls.y > 0f) desc.rectTransform.sizeDelta = new Vector2(descWidth / ls.x, (top - descBottom) / ls.y);
    }

    static void SetDescription(GameSettingMenu menu, string text, float below = 0f)
    {
        var desc = menu.MenuDescriptionText;
        if (desc == null || SettingsUI.MenuStyle.On) return;
        desc.DestroyTranslator();
        LayoutDescription(desc, below);
        desc.text = text + (PresetChanged ? PresetChangedWarning : "");
        FitDescription(desc);
    }

    static float DescBaseSize;

    // 説明が置き場の高さに入るまで字を小さくする
    static void FitDescription(TextMeshPro desc)
    {
        if (DescBaseSize <= 0f) return;
        desc.enableAutoSizing = true;
        desc.fontSizeMax = DescBaseSize;
        desc.fontSizeMin = DescBaseSize * 0.3f;
        desc.overflowMode = TextOverflowModes.Truncate;
        desc.ForceMeshUpdate();
    }

    // 今のタブに当たるボタンだけを選んだ見た目に (検索の間はどれも選ばない)。選んだ区分のクルーは少し大きく持ち上げる
    static void HighlightCat(int tabNum)
    {
        if (SettingsUI.MenuStyle.Now is { } style) tabNum = style.CatOf(tabNum);
        foreach (var cat in Cats)
        {
            if (cat.Button == null) continue;
            bool on = cat.TabNum == tabNum;
            cat.Button.SelectButton(on);
            if (cat.Art == null) continue;
            // 選んだ頁の絵はふくらんで、少し大きいまま止まる
            var art = cat.Art;
            // 選んだ絵は上の隣のボタンへ少しはみ出すので、隣の絵より手前に描く
            var artSr = art.GetComponent<SpriteRenderer>();
            if (artSr) artSr.sortingOrder = cat.ArtOrder + (on ? 1 : 0);
            Vector3 from = art.localScale, to = on ? cat.ArtScale * CatArtPicked : cat.ArtScale;
            if (from == to) continue;
            Vector3 pos0 = art.localPosition, pos1 = cat.ArtPos + (on ? new Vector3(0f, cat.ArtLift, 0f) : Vector3.zero);
            SettingsUI.UiFx.Play(art, SettingsUI.UiFx.ChannelScale, 0.16f, p =>
            {
                float q = SettingsUI.UiFx.EaseOut(p);
                art.localScale = Vector3.Lerp(from, to, q);
                art.localPosition = Vector3.Lerp(pos0, pos1, q);
            });
        }
    }

    // 打つたびに全部の項目を照らして行を作り直すと重いので、打つ手が止まってから探す
    const float SearchDelay = 0.25f;
    static int searchSeq;

    static void OnSearchChanged(string query)
    {
        int seq = ++searchSeq;
        _ = new LateTask(() =>
        {
            if (seq == searchSeq) ApplySearch(query);
        }, SearchDelay, "", outlivesSession: true);
    }

    static void ApplySearch(string query)
    {
        if (OpenMenu == null) return;
        var q = query?.Trim() ?? "";
        // 英数字 1 文字ではほぼ全部の項目に当たるので探さない (日本語などは 1 文字でも役職の名前になる)
        if (q.Length == 1 && q[0] < 0x80) q = "";
        bool onSearch = ModGameOptionsMenu.TabIndex == ModGameOptionsMenu.SearchTab;
        if (SettingsSearch.Tokens(q).Length == 0)
        {
            searchQuery = "";
            if (onSearch) OpenMenu.ChangeTab(ReturnTab, false);
            return;
        }
        searchQuery = q;
        // 検索の結果を出している間は、頁の中身を替えて説明を書き替えるだけ (タブの出し直しはしない)
        if (onSearch && SettingsUI.MenuStyle.On)
        {
            SettingsUI.MenuStyle.Now.Show(ModGameOptionsMenu.SearchTab, q);
            return;
        }
        if (onSearch && SettingsUI.RolePage.Built)
        {
            SettingsUI.RolePage.SetQuery(q);
            SetDescription(OpenMenu, SearchDescription());
            return;
        }
        if (!onSearch) ReturnTab = ModGameOptionsMenu.TabIndex;
        OpenMenu.ChangeTab(ModGameOptionsMenu.SearchTab, false);
    }

    static string SearchDescription()
    {
        int count = SettingsUI.RolePage.HitCount;
        return count == 0
            ? string.Format(Translator.GetString("MenuSearch.NoHit"), searchQuery)
            : string.Format(Translator.GetString("MenuSearch.Result"), searchQuery, count);
    }

    [HarmonyPatch(nameof(GameSettingMenu.Start)), HarmonyPrefix]
    [HarmonyPriority(Priority.First)]
    public static void StartPostfix(GameSettingMenu __instance)
    {
        // 前の画面が Close を通らずに消えていたら (退出・試合の開始など)、閉じた時と同じ後始末をここで済ませる
        if ((object)OpenMenu != null) CloseMenu();
        ModGameOptionsMenu.TabIndex = 1;
        PresetChanged = false;
        OpenMenu = __instance;
        openVanillaMode = GameOptionsManager.Instance != null ? GameOptionsManager.Instance.currentGameMode : default;
        ReturnTab = 1;
        searchQuery = "";

        bool styled = SettingsUI.MenuStyle.On;
        RememberKids(__instance);
        RememberDesc(__instance);

        // 本編のタブのボタン 3 つと左上の題は出さない (左の列が同じ役目)
        foreach (var vanillaButton in new[] { __instance.GameSettingsButton, __instance.RoleSettingsButton, __instance.GamePresetsButton })
        {
            vanillaButton.gameObject.SetActive(false);
            __instance.ControllerSelectable.Remove(vanillaButton);
        }
        var gameSettingsLabel = __instance.transform.FindChild("GameSettingsLabel");
        if (gameSettingsLabel != null) gameSettingsLabel.gameObject.SetActive(styled);

        // 本編の説明の箱は出さない。説明の字だけを左の列の下へ移す (列を作った後)
        ShowCrewHelp(__instance);
        // 後ろの星空の幕: L の画面では消してロビーを見せる。画面パックの見た目では元の MOD と同じに出す
        __instance.transform.Find("Background")?.gameObject.SetActive(styled);

        // 検索欄: 板の上 (どの区分からでも全部を探す)
        var buttonParent = __instance.GameSettingsButton.transform.parent;
        var searchPos = new Vector3(SearchBoxPosition.x, SearchBoxPosition.y, __instance.GameSettingsButton.transform.localPosition.z);
        // 画面パックの見た目は、画面の左上から測った所に置く
        var corner = buttonParent.InverseTransformPoint(HudManager.Instance.transform.position + new Vector3(-16f / 3f, 3f, 0f));
        corner.z = searchPos.z;
        var searchSize = new Vector2(SearchBoxWidth, SearchBoxHeight);
        if (SettingsUI.MenuStyle.Now is { } look)
        {
            var sr = look.SearchRect;
            searchPos = corner + new Vector3(sr.center.x, -sr.center.y, 0f);
            searchSize = sr.size;
        }
        SearchBox = SettingsSearchBox.Create(buttonParent, searchPos, searchSize.x, searchSize.y,
            Translator.GetString("MenuSearch.Hint"), OnSearchChanged, styled ? 1.35f : 1f);
        if (!styled) SettingsUI.JumpMenu.Create(buttonParent, new Vector3(JumpButtonPosition.x, JumpButtonPosition.y, searchPos.z), __instance.gameObject.layer);
        SettingsUI.RolePickMenu.Create(__instance.transform, __instance.gameObject.layer, 0f);
        // 「使い方」ボタン (項目へ移動の右) とチュートリアルの窓。初めて開いた時は窓を自動で出す
        if (!styled && !Remote) SettingsUI.SettingsTour.Create(buttonParent, new Vector3(TourButtonX, SearchBoxPosition.y, searchPos.z), __instance.transform, __instance.gameObject.layer);

        // 大きな分かれ道の札と、板の下の操作の案内
        SettingsUI.VanillaArt.Prepare();
        SettingsUI.SettingsPages.GameTab = __instance.GameSettingsTab;
        SettingsUI.MenuStyle.Now?.CreateBar(buttonParent, corner, __instance.gameObject.layer);
        if (!styled) SettingsUI.MenuRail.Create(buttonParent, new Vector3(CatX, RailY, searchPos.z - 0.5f), RailW, __instance.gameObject.layer, PickSection);
        SettingsUI.MenuRail.AddSelectable(__instance.ControllerSelectable);
        var board = __instance.transform.FindChild("PanelSprite")?.GetComponent<SpriteRenderer>();
        if (board)
        {
            var foot = __instance.transform.InverseTransformPoint(new Vector3(board.bounds.center.x, board.bounds.min.y, board.transform.position.z));
            SettingsUI.MenuHints.Create(__instance.transform, new Vector3(foot.x - 0.65f, foot.y - 0.17f, searchPos.z - 0.5f), __instance.gameObject.layer);
            SettingsUI.MenuStyle.CreateSwitch(__instance.transform, new Vector3(SwitchX, foot.y - 0.01f, searchPos.z - 0.5f), __instance.gameObject.layer);
        }

        // 左の列: プリセット・ゲーム・モードの頁と、全般・役職の区分 (出す設定のある物だけ)
        Cats.Clear();
        generalSet = SettingsUI.SettingsPages.GeneralGroups().SelectMany(g => g.Opts).Select(o => o.Item).ToHashSet();
        modeSet = SettingsUI.SettingsPages.ModeGroups().SelectMany(g => g.Opts).Select(o => o.Item).ToHashSet();
        assignSet = SettingsUI.SettingsPages.AssignGroups().SelectMany(g => g.Opts).Select(o => o.Item).ToHashSet();
        // はじめての人 (使い方をまだ見ていない) は、かんたん設定から始める
        int start = SettingsUI.SettingsTour.FirstTime && Available(ModGameOptionsMenu.EasyTab) ? ModGameOptionsMenu.EasyTab : ModGameOptionsMenu.PlayTab;
        int first = lastTab >= 0 && Available(lastTab) ? lastTab : styled || Remote ? 1 : start;
        section = SectionOf(first);
        BuildCats(__instance);

        // 頁の置き場にする画面を作る (ゲーム設定の画面の複製)。全般の頁用と、役職の区分・検索の結果用
        ModTab = Object.Instantiate(templateGameOptionsMenu, __instance.GameSettingsTab.transform.parent);
        ModTab.name = GameSettingMenuTab.Mod_MainSettings.ToString();
        ModTab.gameObject.SetActive(false);
        RoleHost = Object.Instantiate(templateGameOptionsMenu, __instance.GameSettingsTab.transform.parent);
        RoleHost.name = "RoleBrowser";
        RoleHost.gameObject.SetActive(false);
        PresetHost = Object.Instantiate(templateGameOptionsMenu, __instance.GameSettingsTab.transform.parent);
        PresetHost.name = "PresetPage";
        PresetHost.gameObject.SetActive(false);
        ModeHost = Object.Instantiate(templateGameOptionsMenu, __instance.GameSettingsTab.transform.parent);
        ModeHost.name = "ModePage";
        ModeHost.gameObject.SetActive(false);
        AssignHost = Object.Instantiate(templateGameOptionsMenu, __instance.GameSettingsTab.transform.parent);
        AssignHost.name = "AssignPage";
        AssignHost.gameObject.SetActive(false);
        PlayHost = Object.Instantiate(templateGameOptionsMenu, __instance.GameSettingsTab.transform.parent);
        PlayHost.name = "PlayPage";
        PlayHost.gameObject.SetActive(false);
        EasyHost = Object.Instantiate(templateGameOptionsMenu, __instance.GameSettingsTab.transform.parent);
        EasyHost.name = "EasyPage";
        EasyHost.gameObject.SetActive(false);
        WordsHost = Object.Instantiate(templateGameOptionsMenu, __instance.GameSettingsTab.transform.parent);
        WordsHost.name = "WordsPage";
        WordsHost.gameObject.SetActive(false);

        AddonHost = Object.Instantiate(templateGameOptionsMenu, __instance.GameSettingsTab.transform.parent);
        AddonHost.name = "AddonsPage";
        AddonHost.gameObject.SetActive(false);
        StyleHost = Object.Instantiate(templateGameOptionsMenu, __instance.GameSettingsTab.transform.parent);
        StyleHost.name = "StylePage";
        StyleHost.gameObject.SetActive(false);

        // 前に開いていた頁から始める (初めて開いた時はあそび方)
        __instance.ChangeTab(first, false);
    }

    // 全般の頁・モードの頁に置く TOHL の設定 (TabGroup.ModMainSettings の残りはゲームの頁)。並びは起動後に変わらないので画面を開く時に 1 回求める
    static HashSet<OptionItem> generalSet = new(), modeSet = new(), assignSet = new();
    static string builtCatsKey;

    // 出す区分 (出す設定が 1 つでもある区分)。全部の設定を 1 回なめ、区分ごとに 1 つ見つかったら後はその区分を見ない
    static (bool mode, bool general, bool assign, HashSet<TabGroup> tabs) ShownCats()
    {
        bool mode = false, general = false, assign = false;
        var tabs = new HashSet<TabGroup>();
        foreach (var o in OptionItem.AllOptions)
        {
            if (o.Tab == TabGroup.ModMainSettings)
            {
                bool g = !general && generalSet.Contains(o), m = !mode && modeSet.Contains(o), a = !assign && assignSet.Contains(o);
                if ((!g && !m && !a) || !o.IsShown()) continue;
                general |= g;
                mode |= m;
                assign |= a;
            }
            else if (!tabs.Contains(o.Tab) && o.IsShown()) tabs.Add(o.Tab);
        }
        return (mode, general, assign, tabs);
    }

    static string KeyOf(bool mode, bool general, bool assign, HashSet<TabGroup> tabs)
    {
        var sb = new System.Text.StringBuilder().Append(SettingsUI.MenuStyle.Now?.Pack ?? "L").Append(':').Append((int)section).Append(SettingsUI.EasyPage.Usable ? 'E' : '-').Append(mode ? 'M' : '-').Append(general ? 'G' : '-').Append(assign ? 'A' : '-');
        foreach (var tab in tabs.OrderBy(t => t)) sb.Append((int)tab).Append(',');
        return sb.ToString();
    }

    static string ShownCatsKey()
    {
        var (mode, general, assign, tabs) = ShownCats();
        return KeyOf(mode, general, assign, tabs);
    }

    // 頁の番号から、左の列のボタンを作る
    static Cat CatFor(int tab) => tab switch
    {
        _ when tab == ModGameOptionsMenu.PresetTab => new Cat { TabNum = tab, Presets = true },
        _ when tab == ModGameOptionsMenu.PlayTab => new Cat { TabNum = tab, Play = true },
        _ when tab == ModGameOptionsMenu.EasyTab => new Cat { TabNum = tab, Easy = true },
        _ when tab == ModGameOptionsMenu.ModeTab => new Cat { TabNum = tab, Mode = true },
        _ when tab == ModGameOptionsMenu.AssignTab => new Cat { TabNum = tab, Assign = true },
        _ when tab == ModGameOptionsMenu.WordsTab => new Cat { TabNum = tab, Words = true },
        _ when tab == ModGameOptionsMenu.AddonTab => new Cat { TabNum = tab, Addon = true },
        _ when tab == ModGameOptionsMenu.ActiveTab => new Cat { TabNum = tab, Active = true },
        _ when tab < ModGameOptionsMenu.FirstModTab => new Cat { TabNum = tab },
        _ => new Cat { TabNum = tab, Tab = (TabGroup)(tab - ModGameOptionsMenu.FirstModTab) },
    };

    // 左の列を (組み直して) 並べる。ボタンの数で間隔と高さが変わるので、出す区分が変わったら全部作り直す
    static void BuildCats(GameSettingMenu menu)
    {
        if (menu == null) return;
        bool rebuilt = Cats.Count > 0;
        foreach (var old in Cats)
        {
            if (old.Button == null) continue;
            try { old.Button.OnClick?.RemoveAllListeners(); } catch { }
            menu.ControllerSelectable.Remove(old.Button);
            Object.Destroy(old.Button.gameObject);
        }
        Cats.Clear();

        var (mode, general, assign, tabs) = ShownCats();
        builtCatsKey = KeyOf(mode, general, assign, tabs);
        SettingsUI.MenuRail.SetUsable(SettingsUI.MenuSection.Roles, assign || RoleTabsOf(tabs));
        SettingsUI.MenuRail.SetUsable(SettingsUI.MenuSection.Presets, !Remote);
        shownMode = ModeCatalog.Current;
        var groups = EnumHelper.GetAllValues<TabGroup>()
            .Where(tab => tab != TabGroup.ModMainSettings && tabs.Contains(tab))
            .ToList();
        var list = new List<Cat>();
        if (SettingsUI.MenuStyle.Now is { } style)
        {
            foreach (int tab in style.CatTabs(general, groups)) list.Add(CatFor(tab));
        }
        else switch (section)
        {
            case SettingsUI.MenuSection.Mode:
                list.Add(new Cat { TabNum = ModGameOptionsMenu.PlayTab, Play = true });
                if (SettingsUI.EasyPage.Usable) list.Add(new Cat { TabNum = ModGameOptionsMenu.EasyTab, Easy = true });
                if (mode) list.Add(new Cat { TabNum = ModGameOptionsMenu.ModeTab, Mode = true });
                break;
            case SettingsUI.MenuSection.Presets:
                list.Add(new Cat { TabNum = ModGameOptionsMenu.PresetTab, Presets = true });
                list.Add(new Cat { TabNum = ModGameOptionsMenu.AddonTab, Addon = true });
                break;
            case SettingsUI.MenuSection.Rules:
                list.Add(new Cat { TabNum = 1 });
                if (general) list.Add(new Cat { TabNum = ModGameOptionsMenu.FirstModTab + (int)TabGroup.ModMainSettings, Tab = TabGroup.ModMainSettings });
                list.Add(new Cat { TabNum = ModGameOptionsMenu.WordsTab, Words = true });
                break;
            default:
                if (RoleTabsOf(tabs)) list.Add(new Cat { TabNum = ModGameOptionsMenu.ActiveTab, Active = true });
                foreach (var tab in groups) list.Add(new Cat { TabNum = (int)tab + ModGameOptionsMenu.FirstModTab, Tab = tab });
                if (assign) list.Add(new Cat { TabNum = ModGameOptionsMenu.AssignTab, Assign = true });
                break;
        }
        if (Remote) list.RemoveAll(c => HostTab(c.TabNum));
        float fit = list.Count > CatFitCount ? (CatFitCount - 1f) / (list.Count - 1f) : 1f;
        float step = CatStepY * fit, scaleY = SettingsUI.MenuStyle.On ? StyleScaleY : CatScaleY * fit;
        foreach (var cat in list) AddCat(menu, cat, step, scaleY);
        if (Cats.Count > 0)
        {
            menu.DefaultButtonSelected = Cats[0].Button;
            var col = Cats[0].Button.GetComponent<Collider2D>();
            if (col) SettingsUI.MenuRail.AlignTo(Cats[0].Button.transform.parent.InverseTransformPoint(col.bounds.center).x);
        }
        PlaceDescription(menu);
        int cur = ModGameOptionsMenu.TabIndex;
        HighlightCat(cur == ModGameOptionsMenu.SearchTab ? -1 : cur);
        if (!rebuilt) return;

        // 役職の頁の絞り込みの札は左の列の一番下に合わせて置くので、役職の頁が隠れている間なら次に出す時に作り直させる
        bool onRolePage = cur == ModGameOptionsMenu.SearchTab || cur == ModGameOptionsMenu.ActiveTab
            || (cur >= ModGameOptionsMenu.FirstModTab && cur < ModGameOptionsMenu.SearchTab && cur != ModGameOptionsMenu.FirstModTab + (int)TabGroup.ModMainSettings);
        if (!onRolePage) SettingsUI.RolePage.Unbuild();
        // 開いている頁が今のモードに無くなったら、あそび方の頁へ。値を書き換えている最中に頁を替えないよう、次のフレームで
        // (LateTask は本編のモードの切り替えでまとめて捨てられることがあるので使わない)
        if (cur != ModGameOptionsMenu.SearchTab && !Available(cur)) backToGame = true;
    }

    // 画面に元からある物 (見た目を替える時に、足した物だけを消すため)
    static readonly HashSet<IntPtr> firstKids = new();
    static bool restyle;
    const float SwitchX = 3.07f;

    static IEnumerable<Transform> KidParents(GameSettingMenu menu) =>
        new[] { menu.transform, menu.GameSettingsButton.transform.parent, menu.GameSettingsTab.transform.parent };

    static void RememberKids(GameSettingMenu menu)
    {
        firstKids.Clear();
        foreach (var p in KidParents(menu))
            for (int i = 0; i < p.childCount; i++) firstKids.Add(p.GetChild(i).Pointer);
        if (menu.MenuDescriptionText) firstKids.Add(menu.MenuDescriptionText.transform.Pointer);
    }

    /// <summary>L の画面と hamo風の画面を替えた時: 開いている設定画面を次のフレームで作り直す</summary>
    internal static void Restyle() => restyle = OpenMenu;
    /// <summary>作り直しを待っているか (見た目を替えた直後は、出ている頁が前の見た目の物なので「頁がある」とは数えられない)</summary>
    internal static bool RestylePending => restyle;

    static void RebuildStyle()
    {
        restyle = false;
        var menu = OpenMenu;
        if (!menu) return;
        CloseMenu();
        foreach (var p in KidParents(menu))
            for (int i = p.childCount - 1; i >= 0; i--)
            {
                var c = p.GetChild(i);
                if (firstKids.Contains(c.Pointer)) continue;
                c.gameObject.SetActive(false);
                Object.Destroy(c.gameObject);
            }
        menu.ControllerSelectable = new();
        StartPostfix(menu);
    }

    static bool backToGame;
    // 本編のモードが変わった後、開いている設定画面を今のモードで組み直す
    static void RebuildForMode()
    {
        try
        {
            if (SettingsUI.SettingsPages.Game.Built) SettingsUI.SettingsPages.Game.Rebuild();
            RefreshCategoryLabels();
            shownMode = ModeCatalog.Current;
            SettingsUI.SettingsPages.RefreshAllSafe();
            int cur = ModGameOptionsMenu.TabIndex;
            if (OpenMenu && cur != ModGameOptionsMenu.SearchTab && !Available(cur)) OpenMenu.ChangeTab(ModGameOptionsMenu.PlayTab, false);
            else HighlightCat(cur == ModGameOptionsMenu.SearchTab ? -1 : cur);
            Logger.Info($"本編のモードが {openVanillaMode} に変わったので、設定画面を組み直しました", "GameSettingMenu");
        }
        catch (System.Exception e) { Logger.Exception(e, "GameSettingMenuPatch.RebuildForMode"); }
    }

    static GameMode shownMode;
    static AmongUs.GameOptions.GameModes openVanillaMode;

    // 毎フレーム (設定画面の頁がある間)
    internal static void Tick()
    {
        if (!OpenMenu) return;
        if (restyle) { RebuildStyle(); return; }
        // 本編の設定の行は、開いた時の本編のモード (通常 / かくれんぼ) の GameManager から組んでいる。
        // 開いたまま本編のモードが変わったら、閉じずに、切り替え (GameManager の出し直し) が済んでから頁を今のモードで組み直す
        var vanillaMode = GameOptionsManager.Instance != null ? GameOptionsManager.Instance.currentGameMode : openVanillaMode;
        if (vanillaMode != openVanillaMode)
        {
            if (TownOfHostL.Core.VanillaHideAndSeek.IsSwitching || !GameManager.Instance) return;
            openVanillaMode = vanillaMode;
            RebuildForMode();
            return;
        }
        // 設定の値を通らないモードの切り替えでも、出す区分と頁を今のモードに合わせる
        var mode = ModeCatalog.Current;
        if (mode != shownMode)
        {
            shownMode = mode;
            SettingsUI.SettingsPages.RefreshAllSafe();
        }
        if (!backToGame) return;
        backToGame = false;
        int cur = ModGameOptionsMenu.TabIndex;
        if (OpenMenu && cur != ModGameOptionsMenu.SearchTab && !Available(cur)) OpenMenu.ChangeTab(ModGameOptionsMenu.PlayTab, false);
    }
    private static void SetDefaultButton(GameSettingMenu __instance)
    {
        // 左の列は Start で作る。コントローラーで選べるのはその列だけにする
        __instance.ControllerSelectable = new();
    }

    // ゲームの頁: 本編の ChangeTab が説明の字を本編の文に書き戻すので、その後に頁の操作の案内を付けて書き直す
    [HarmonyPatch(nameof(GameSettingMenu.ChangeTab)), HarmonyPostfix]
    public static void ChangeTabPostfix(GameSettingMenu __instance, int tabNum, [HarmonyArgument(1)] bool previewOnly)
    {
        if (previewOnly || ModGameOptionsMenu.IsModTab(tabNum) || (SettingsUI.MenuStyle.On && StyleHost != null)) return;
        // 本編のタブの組み立て (CreateSettings) の後に頁を作る形だけだと、組み立てが途中で止まった時や
        // 後から本編の行が出し直された時に本編の行が残る。タブを出すたびに頁があることを確かめる
        var tab = __instance.GameSettingsTab;
        if (tabNum == 1 && tab && tab.gameObject.activeInHierarchy)
        {
            SettingsUI.SettingsPages.GameTab = tab;
            try { SettingsUI.SettingsPages.Game.Build(tab); }
            catch (System.Exception e) { Logger.Exception(e, "GameSettingMenuPatch.GamePage"); }
        }
        if (!TranslationController.Instance) return;
        SetDescription(__instance, TranslationController.Instance.GetString(StringNames.GameSettingsDescription)
           );
    }

    [HarmonyPatch(nameof(GameSettingMenu.ChangeTab)), HarmonyPrefix]
    public static bool ChangeTabPrefix(GameSettingMenu __instance, ref int tabNum, [HarmonyArgument(1)] bool previewOnly)
    {
        ModGameOptionsMenu.TabIndex = tabNum;
        bool isSearch = tabNum == ModGameOptionsMenu.SearchTab;

        // 検索の途中で区分を選んだら、検索の語を消してその区分を出す
        // (TabIndex を先に替えてあるので、語を消した時の「元のタブへ戻る」は走らない)
        if (!previewOnly && !isSearch && SearchBox != null && SearchBox.Query.Length > 0)
        {
            ReturnTab = tabNum;
            SearchBox.Clear();
            searchSeq++;
            searchQuery = "";
        }

        if ((previewOnly && Controller.currentTouchType == Controller.TouchType.Joystick) || !previewOnly)
        {
            if (ModTab != null) ModTab.gameObject.SetActive(false);
            if (RoleHost != null) RoleHost.gameObject.SetActive(false);
            if (PresetHost != null) PresetHost.gameObject.SetActive(false);
            if (ModeHost != null) ModeHost.gameObject.SetActive(false);
            if (AssignHost != null) AssignHost.gameObject.SetActive(false);
            if (PlayHost != null) PlayHost.gameObject.SetActive(false);
            if (EasyHost != null) EasyHost.gameObject.SetActive(false);
            if (WordsHost != null) WordsHost.gameObject.SetActive(false);
            if (StyleHost != null) StyleHost.gameObject.SetActive(false);
            if (AddonHost != null) AddonHost.gameObject.SetActive(false);
            // 本編が開いた直後に出すゲームの頁 (左の列をまだ作っていない) は、最後に開いた頁として覚えない
            if (PlayHost != null && !previewOnly) EnsureSection(tabNum);
            HighlightCat(isSearch ? -1 : tabNum);
            SettingsUI.MenuHints.Show(HintOf(tabNum));
        }

        if (!previewOnly)
        {
            ShowCrewHelp(__instance);
            SettingsUI.SettingsPages.RefreshFromOutside();
        }
        bool stylePage = StyleHost != null && SettingsUI.MenuStyle.Now?.Handles(tabNum) == true;
        if (!ModGameOptionsMenu.IsModTab(tabNum) && !stylePage)
        {
            return true;
        }

        if ((previewOnly && Controller.currentTouchType == Controller.TouchType.Joystick) || !previewOnly)
        {
            __instance.PresetsTab.gameObject.SetActive(false);
            __instance.GameSettingsTab.gameObject.SetActive(false);
            __instance.RoleSettingsTab.gameObject.SetActive(false);
            __instance.GamePresetsButton.SelectButton(false);
            __instance.GameSettingsButton.SelectButton(false);
            __instance.RoleSettingsButton.SelectButton(false);

            var group = isSearch ? (TabGroup?)null : (TabGroup)(tabNum - ModGameOptionsMenu.FirstModTab);
            bool modPage = group == TabGroup.ModMainSettings;
            var shown = modPage ? ModTab : RoleHost;
            if (!stylePage) SettingsUI.PageLook.RedrawTop();
            if (stylePage)
            {
                StyleHelp(__instance, tabNum);
                SettingsUI.MenuStyle.Now.Show(tabNum, isSearch ? searchQuery : "");
                StyleHost.gameObject.SetActive(true);
            }
            else if (tabNum == ModGameOptionsMenu.AddonTab)
            {
                if (AddonHost != null)
                {
                    AddonHost.gameObject.SetActive(true);
                    SettingsUI.AddonsPage.Show();
                    SetDescription(__instance, Translator.GetString("MenuDescriptionText.Addon"));
                }
            }
            else if (tabNum == ModGameOptionsMenu.PresetTab)
            {
                if (PresetHost != null)
                {
                    PresetHost.gameObject.SetActive(true);
                    SettingsUI.PresetPage.Show();
                    SetDescription(__instance, Translator.GetString("MenuDescriptionText.Presets"));
                }
            }
            else if (tabNum == ModGameOptionsMenu.AssignTab)
            {
                if (AssignHost != null)
                {
                    AssignHost.gameObject.SetActive(true);
                    SettingsUI.SettingsPages.RefreshFromOutside();
                    SetDescription(__instance, Translator.GetString("MenuDescriptionText.Assign"));
                }
            }
            else if (tabNum == ModGameOptionsMenu.PlayTab)
            {
                if (PlayHost != null)
                {
                    PlayHost.gameObject.SetActive(true);
                    SettingsUI.ModePage.RefreshFromOutside();
                    SetDescription(__instance, Translator.GetString("MenuDescriptionText.Play"));
                }
            }
            else if (tabNum == ModGameOptionsMenu.EasyTab)
            {
                if (EasyHost != null)
                {
                    EasyHost.gameObject.SetActive(true);
                    SettingsUI.EasyPage.RefreshFromOutside();
                    SetDescription(__instance, Translator.GetString("MenuDescriptionText.Easy"));
                }
            }
            else if (tabNum == ModGameOptionsMenu.WordsTab)
            {
                if (WordsHost != null)
                {
                    WordsHost.gameObject.SetActive(true);
                    SettingsUI.WordsPage.Show();
                    SetDescription(__instance, Translator.GetString("MenuDescriptionText.Words"));
                }
            }
            else if (tabNum == ModGameOptionsMenu.ModeTab)
            {
                if (ModeHost != null)
                {
                    ModeHost.gameObject.SetActive(true);
                    SettingsUI.SettingsPages.RefreshFromOutside();
                    SetDescription(__instance, Translator.GetString("MenuDescriptionText.Mode"));
                }
            }
            else if (shown != null)
            {
                // 役職の頁は区分と検索の語を先に渡す (初めて出す時は、出す時に頁が作られる)
                bool active = tabNum == ModGameOptionsMenu.ActiveTab;
                if (!modPage) SettingsUI.RolePage.Prepare(active ? null : group, isSearch ? searchQuery : "", active);
                shown.gameObject.SetActive(true);
                if (!modPage) SettingsUI.RolePage.Apply();
                SettingsUI.SettingsPages.RefreshFromOutside();
                // 名前の「?」と打ち込みで操作するので、説明の操作の案内も頁用
                if (isSearch) SetDescription(__instance, SearchDescription());
                else
                    SetDescription(__instance,
                        Translator.GetString(active ? "MenuDescriptionText.Active" : $"MenuDescriptionText.{group}"),
                        modPage ? 0f : SettingsUI.RolePage.ChipsWorldHeight);
            }
        }
        if (previewOnly)
        {
            __instance.ToggleLeftSideDarkener(false);
            __instance.ToggleRightSideDarkener(true);
            return false;
        }
        __instance.ToggleLeftSideDarkener(true);
        __instance.ToggleRightSideDarkener(false);
        return false;
    }

    [HarmonyPatch(nameof(GameSettingMenu.OnEnable)), HarmonyPrefix]
    private static bool OnEnablePrefix(GameSettingMenu __instance)
    {
        // 本編の画面の後ろの星空の幕 (Background) は消し、板の周りからロビーが見えるようにする (画面パックの見た目では出す)
        __instance.transform.Find("Background")?.gameObject.SetActive(SettingsUI.MenuStyle.On);
        if (templateGameOptionsMenu == null)
        {
            templateGameOptionsMenu = Object.Instantiate(__instance.GameSettingsTab, __instance.GameSettingsTab.transform.parent);
            templateGameOptionsMenu.gameObject.SetActive(false);
        }
        if (templateGameSettingsButton == null)
        {
            templateGameSettingsButton = Object.Instantiate(__instance.GameSettingsButton, __instance.GameSettingsButton.transform.parent);
            templateGameSettingsButton.gameObject.SetActive(false);
        }

        SetDefaultButton(__instance);

        ControllerManager.Instance.OpenOverlayMenu(__instance.name, __instance.BackButton, __instance.DefaultButtonSelected, __instance.ControllerSelectable, false);
        DestroyableSingleton<HudManager>.Instance.menuNavigationPrompts.SetActive(false);
        if (Controller.currentTouchType != Controller.TouchType.Joystick)
        {
            __instance.ChangeTab(1, Controller.currentTouchType == Controller.TouchType.Joystick);
        }
        __instance.StartCoroutine(__instance.CoSelectDefault());

        return false;
    }
    // 数を打ち込んでいる間の Esc は、打ち込みをやめるだけ (設定画面は閉じない)
    [HarmonyPatch(nameof(GameSettingMenu.Close)), HarmonyPrefix]
    private static bool ClosePrefix()
    {
        if (SettingsUI.OptEditor.IsTyping)
        {
            SettingsUI.OptEditor.EndInput(false);
            return false;
        }
        // 名前の欄などに字を打っている間の Esc は、欄を抜けるだけ
        if (SettingsUI.TextField.Typing || SettingsUI.TextField.CancelledFrame == Time.frameCount)
        {
            SettingsUI.TextField.Blur();
            return false;
        }
        return true;
    }

    private static readonly HashSet<IntPtr> purged = new();

    private static void PurgeInstancedMaterials(Component c)
    {
        if (c) PurgeInstancedMaterials(c.gameObject);
    }

    private static void PurgeInstancedMaterials(GameObject root)
    {
        if (!root) return;
        purged.Clear();
        foreach (var r in root.GetComponentsInChildren<Renderer>(true))
        {
            if (!r) continue;
            if (r.GetComponent<TMPro.TMP_Text>() || r.GetComponent<TMPro.TMP_SubMesh>()) continue;
            var mats = r.sharedMaterials;
            for (int i = 0; i < mats.Length; i++)
            {
                var m = mats[i];
                // 実行中に作った複製 (instance ID が負・名前が "(Instance)" で終わる) だけ
                if (!m || m.GetInstanceID() >= 0 || !purged.Add(m.Pointer)) continue;
                if (!m.name.EndsWith("(Instance)", StringComparison.Ordinal)) continue;
                UnityEngine.Object.Destroy(m);
            }
        }
        purged.Clear();
    }

    // 後置は、前置きが本編の Close を止めた時 (字や数を打っている間の Esc) にも呼ばれる。
    // その時に片付けると、開いたままの画面から頁と札だけが消えて空になる
    [HarmonyPatch(nameof(GameSettingMenu.Close)), HarmonyPostfix]
    private static void ClosePostfix(bool __runOriginal)
    {
        if (__runOriginal) CloseMenu();
    }

    private static void CloseMenu()
    {
        // 画面の絵が .material で作った複製は、GameObject を消しても未使用の素材の解放 (シーンの切り替え) まで残り、
        // ロビーで画面を開け閉めするたびに 1 回あたり百数十個ずつ積み上がる。消える前に捨てる。
        // TMP の字の材質は TMP が自分で持つので触らない (先に壊すと作り直されて逆に増える)
        PurgeInstancedMaterials(OpenMenu);
        PurgeInstancedMaterials(ModTab);
        PurgeInstancedMaterials(RoleHost);
        PurgeInstancedMaterials(PresetHost);
        PurgeInstancedMaterials(ModeHost);
        PurgeInstancedMaterials(AssignHost);
        PurgeInstancedMaterials(PlayHost);
        PurgeInstancedMaterials(EasyHost);
        PurgeInstancedMaterials(WordsHost);
        PurgeInstancedMaterials(StyleHost);
        PurgeInstancedMaterials(AddonHost);
        // 頁 (自前の部品) を全部捨てる。ホストは本編のゲーム設定を変えていれば保存して全員へ送る
        SettingsUI.SettingsPages.Forget();
        if (AmongUsClient.Instance && AmongUsClient.Instance.AmHost) SettingsUI.VanillaGame.OnMenuClosed();
        else
        {
            if (SettingsUI.VanillaGame.Dirty) Modules.Net.RemoteSettings.SendVanilla();
            SettingsUI.VanillaGame.Dirty = false;
        }
        // 左の列のボタンに入れたデリゲートは画面を握り、GameObject を消しても画面全体が回収されなくなる。消す前に外す
        foreach (var cat in Cats)
        {
            try { cat.Button?.OnClick?.RemoveAllListeners(); } catch { }
        }
        Cats.Clear();
        if (ModTab != null) UnityEngine.Object.Destroy(ModTab);
        if (RoleHost != null) UnityEngine.Object.Destroy(RoleHost);
        if (PresetHost != null) UnityEngine.Object.Destroy(PresetHost);
        if (ModeHost != null) UnityEngine.Object.Destroy(ModeHost);
        if (AssignHost != null) UnityEngine.Object.Destroy(AssignHost);
        if (PlayHost != null) UnityEngine.Object.Destroy(PlayHost);
        if (EasyHost != null) UnityEngine.Object.Destroy(EasyHost);
        if (WordsHost != null) UnityEngine.Object.Destroy(WordsHost);
        if (StyleHost != null) UnityEngine.Object.Destroy(StyleHost);
        if (AddonHost != null) UnityEngine.Object.Destroy(AddonHost);
        ModTab = null;
        RoleHost = null;
        PresetHost = null;
        ModeHost = null;
        AssignHost = null;
        PlayHost = null;
        EasyHost = null;
        WordsHost = null;
        StyleHost = null;
        AddonHost = null;
        restyle = false;
        SettingsUI.MenuRail.Forget();
        SettingsUI.MenuHints.Forget();
        builtCatsKey = null;
        backToGame = false;
        SearchBox = null;
        searchSeq++;
        SettingsSearchBox.Forget();
        searchQuery = "";
        OpenMenu = null;
    }
}
