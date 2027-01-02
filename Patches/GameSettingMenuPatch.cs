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

    static GameOptionsMenu ModTab;
    static GameOptionsMenu RoleHost;
    static GameOptionsMenu PresetHost;
    static GameOptionsMenu ModeHost;
    static GameOptionsMenu AssignHost;
    static GameOptionsMenu PlayHost;
    static GameOptionsMenu EasyHost;
    static GameOptionsMenu WordsHost;
    static GameOptionsMenu LookHost;
    static GameOptionsMenu StyleHost;
    static GameOptionsMenu AddonHost;
    static GameOptionsMenu ModeratorHost;
    static SettingsSearchBox SearchBox;
    static string searchQuery = "";
    static GameSettingMenu OpenMenu;
    static int ReturnTab = 1;

    const float CatX = -2.96f, CatTopY = 0.93f, CatStepY = 0.42f;
    const float CatScaleX = 1f, CatScaleY = 0.74f;
    const int CatFitCount = 7;
    const float RailY = 1.62f, RailW = 2.62f;
    const float CatArtHeight = 1.05f, CatIconHeight = 0.8f, CatArtPicked = 1.15f;
    static readonly Vector2 SearchBoxPosition = new(-2.3f, 2.6f);
    const float SearchBoxWidth = 2.1f;
    static readonly Vector2 JumpButtonPosition = new(-0.47f, 2.6f);
    const float SearchBoxHeight = 0.42f;
    const float TourButtonX = 0.82f;

    internal static bool HasTab(int tabNum) => Available(tabNum);

    internal static void OpenTab(int tabNum)
    {
        if (OpenMenu && HasTab(tabNum)) OpenMenu.ChangeTab(tabNum, false);
    }

    sealed class Cat
    {
        public PassiveButton Button;
        public int TabNum;
        public TabGroup? Tab;
        public bool Presets;
        public bool Mode;
        public bool Assign;
        public bool Play;
        public bool Easy;
        public bool Words;
        public bool Look;
        public bool Active;
        public bool Addon;
        public bool Moderator;
        public TextMeshPro Label;
        public string Shown;
        public Transform Art;
        public Vector3 ArtPos, ArtScale;
        public int ArtOrder;
        public float ArtLift;
    }
    static readonly List<Cat> Cats = new();
    internal static IEnumerable<Transform> CatButtons => Cats.Where(c => c.Button).Select(c => c.Button.transform);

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

    static string ModeLabel() => string.Format(Translator.GetString("MenuCat.ModeOf"), SettingsUI.SettingsPages.ModeTitle());

    static string LabelOf(Cat cat) =>
        SettingsUI.MenuStyle.Now?.LabelOf(cat.TabNum) is { } styled ? styled
        : cat.Presets ? Translator.GetString("MenuCat.Presets")
        : cat.Mode ? ModeLabel()
        : cat.Assign ? Translator.GetString("MenuCat.Assign")
        : cat.Play ? Translator.GetString("MenuCat.Play")
        : cat.Easy ? Translator.GetString("MenuCat.Easy")
        : cat.Words ? Translator.GetString("MenuCat.Words")
        : cat.Look ? Translator.GetString("MenuCat.Look")
        : cat.Addon ? Translator.GetString("MenuCat.Addon")
        : cat.Moderator ? Translator.GetString("MenuCat.Moderator")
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

    static SettingsUI.MenuSection SectionOf(int tab)
    {
        if (tab == ModGameOptionsMenu.PresetTab || tab == ModGameOptionsMenu.AddonTab || tab == ModGameOptionsMenu.ModeratorTab) return SettingsUI.MenuSection.Presets;
        if (tab == ModGameOptionsMenu.PlayTab || tab == ModGameOptionsMenu.ModeTab || tab == ModGameOptionsMenu.EasyTab) return SettingsUI.MenuSection.Mode;
        if (tab < ModGameOptionsMenu.FirstModTab || tab == ModGameOptionsMenu.WordsTab || tab == ModGameOptionsMenu.LookTab || tab == ModGameOptionsMenu.FirstModTab + (int)TabGroup.ModMainSettings) return SettingsUI.MenuSection.Rules;
        return SettingsUI.MenuSection.Roles;
    }

    static SettingsUI.MenuSection section = SettingsUI.MenuSection.Mode;
    static readonly Dictionary<SettingsUI.MenuSection, int> lastTabOf = new();
    static int lastTab = -1;

    static void PickSection(SettingsUI.MenuSection to)
    {
        if (!OpenMenu) return;
        if (Remote && !RemotePresets && to == SettingsUI.MenuSection.Presets) { SettingsUI.MenuHints.Say(Translator.GetString(SettingsUI.SettingsViewer.On ? "SettingsViewer.Locked" : "RemoteSettings.HostPage")); return; }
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
        else if (OpenMenu && SettingsUI.SettingsViewer.On) SettingsUI.MenuHints.Say(SettingsUI.SettingsPages.CannotEdit);
    }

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

    internal static bool StyledOpen => OpenMenu && SettingsUI.MenuStyle.On;

    static bool RemotePresets => !SettingsUI.SettingsViewer.On && (Modules.Net.RemoteSettings.MayPreset || Modules.Net.RemoteSettings.MayVote);
    static bool HostTab(int tab) => tab == 0 && SettingsUI.SettingsViewer.On || tab == ModGameOptionsMenu.EasyTab && SettingsUI.SettingsViewer.On || tab == ModGameOptionsMenu.PresetTab && !RemotePresets || tab == ModGameOptionsMenu.AddonTab || tab == ModGameOptionsMenu.ModeratorTab || tab == ModGameOptionsMenu.WordsTab;
    static bool Remote => Modules.Net.RemoteSettings.Allowed || SettingsUI.SettingsViewer.On;

    internal static bool Available(int tab)
    {
        if (Remote && HostTab(tab)) return false;
        if (tab == 0) return SettingsUI.MenuStyle.On;
        if (tab == 1 || tab == ModGameOptionsMenu.PlayTab || tab == ModGameOptionsMenu.PresetTab || tab == ModGameOptionsMenu.WordsTab || tab == ModGameOptionsMenu.LookTab || tab == ModGameOptionsMenu.AddonTab || tab == ModGameOptionsMenu.ModeratorTab) return true;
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
        if (tab == ModGameOptionsMenu.PresetTab || tab == ModGameOptionsMenu.WordsTab || tab == ModGameOptionsMenu.LookTab || tab == ModGameOptionsMenu.AddonTab || tab == ModGameOptionsMenu.ModeratorTab) return null;
        if (tab == ModGameOptionsMenu.PlayTab) return "MenuHint.Play";
        if (tab == ModGameOptionsMenu.EasyTab) return "MenuHint.Easy";
        if (tab == ModGameOptionsMenu.SearchTab || tab == 1 || tab == ModGameOptionsMenu.ModeTab || tab == ModGameOptionsMenu.AssignTab
            || tab == ModGameOptionsMenu.FirstModTab + (int)TabGroup.ModMainSettings)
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

    public static void RefreshCategoryLabels()
    {
        if (OpenMenu == null) return;
        if (ShownCatsKey() != builtCatsKey)
        {
            BuildCats(OpenMenu);
            return;
        }
        foreach (var cat in Cats)
        {
            if (cat.Label == null) continue;
            var text = LabelOf(cat);
            if (text == cat.Shown) continue;
            cat.Shown = text;
            cat.Label.text = text;
        }
    }

    internal static bool IsRoleHost(GameOptionsMenu menu) => menu && RoleHost && menu.Pointer == RoleHost.Pointer;
    internal static bool IsModTabMenu(GameOptionsMenu menu) => menu && ModTab && menu.Pointer == ModTab.Pointer;
    internal static bool IsPresetHost(GameOptionsMenu menu) => menu && PresetHost && menu.Pointer == PresetHost.Pointer;
    internal static bool IsModeHost(GameOptionsMenu menu) => menu && ModeHost && menu.Pointer == ModeHost.Pointer;
    internal static bool IsAssignHost(GameOptionsMenu menu) => menu && AssignHost && menu.Pointer == AssignHost.Pointer;
    internal static bool IsPlayHost(GameOptionsMenu menu) => menu && PlayHost && menu.Pointer == PlayHost.Pointer;
    internal static bool IsEasyHost(GameOptionsMenu menu) => menu && EasyHost && menu.Pointer == EasyHost.Pointer;
    internal static bool IsLookHost(GameOptionsMenu menu) => menu && LookHost && menu.Pointer == LookHost.Pointer;
    internal static bool IsWordsHost(GameOptionsMenu menu) => menu && WordsHost && menu.Pointer == WordsHost.Pointer;
    internal static bool IsAddonHost(GameOptionsMenu menu) => menu && AddonHost && menu.Pointer == AddonHost.Pointer;
    internal static bool IsModeratorHost(GameOptionsMenu menu) => menu && ModeratorHost && menu.Pointer == ModeratorHost.Pointer;
    internal static bool IsStyleHost(GameOptionsMenu menu) => menu && StyleHost && menu.Pointer == StyleHost.Pointer;
    internal static bool IsPageHost(GameOptionsMenu menu) => IsStyleHost(menu) || IsAddonHost(menu) || IsModeratorHost(menu) || IsWordsHost(menu) || IsLookHost(menu) || IsRoleHost(menu) || IsModTabMenu(menu) || IsPresetHost(menu) || IsModeHost(menu) || IsAssignHost(menu) || IsPlayHost(menu) || IsEasyHost(menu);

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

    static void AddCat(GameSettingMenu menu, Cat cat, float step, float scaleY)
    {
        var proto = templateGameSettingsButton;
        var btn = Object.Instantiate(proto, menu.GameSettingsButton.transform.parent);
        string key = cat.Presets ? "Presets" : cat.Mode ? "Mode" : cat.Assign ? "Assign" : cat.Play ? "Play" : cat.Easy ? "Easy" : cat.Active ? "Active" : cat.Words ? "Words" : cat.Look ? "Look" : cat.Addon ? "Addon" : cat.Moderator ? "Moderator" : cat.Tab?.ToString() ?? "Game";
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
            : cat.Play ? SettingsUI.ModePage.TabColor : cat.Easy ? SettingsUI.EasyPage.TabColor : cat.Active ? ActiveColor : cat.Words ? SettingsUI.WordsPage.TabColor : cat.Look ? SettingsUI.LookPage.TabColor : cat.Addon ? SettingsUI.AddonsPage.TabColor : cat.Moderator ? SettingsUI.ModeratorsPage.TabColor : CatColor(cat.Tab);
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

    static string CrewArtOf(Cat cat) =>
        cat.Play || cat.Easy || cat.Mode || cat.Active || cat.Words || cat.Look || cat.Addon || cat.Moderator || cat.Tab == TabGroup.GhostRoles ? null
        : cat.Presets || cat.Assign ? "Presets"
        : cat.Tab?.ToString() ?? "Game";

    static string IconOf(Cat cat) =>
        cat.Play || cat.Easy ? SettingsUI.VanillaArt.Runner
        : cat.Words ? SettingsUI.VanillaArt.Copy
        : cat.Active || cat.Moderator ? SettingsUI.VanillaArt.Crowd
        : cat.Tab == TabGroup.GhostRoles ? SettingsUI.VanillaArt.Ghost
        : SettingsUI.VanillaArt.Cog;

    internal static Sprite CrewArt(string name) => Utils.LoadSprite($"TownOfHost_L.Resources.MenuCat_{name}.png", 100f, mipmaps: true);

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
        float aspect = ls.y / ls.x;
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
        if (SettingsUI.SettingsViewer.On) text = Translator.GetString("SettingsViewer.Locked");
        desc.text = text + (PresetChanged ? PresetChangedWarning : "");
        FitDescription(desc);
    }

    static float DescBaseSize;

    static void FitDescription(TextMeshPro desc)
    {
        if (DescBaseSize <= 0f) return;
        desc.enableAutoSizing = true;
        desc.fontSizeMax = DescBaseSize;
        desc.fontSizeMin = DescBaseSize * 0.3f;
        desc.overflowMode = TextOverflowModes.Truncate;
        desc.ForceMeshUpdate();
    }

    static void HighlightCat(int tabNum)
    {
        if (SettingsUI.MenuStyle.Now is { } style) tabNum = style.CatOf(tabNum);
        foreach (var cat in Cats)
        {
            if (cat.Button == null) continue;
            bool on = cat.TabNum == tabNum;
            cat.Button.SelectButton(on);
            if (cat.Art == null) continue;
            var art = cat.Art;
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
        // 日本語入力の変換中は、半角の 1 文字が全角 (「ｓ」など) で来る
        if (q.Length == 1 && q[0] is < (char)0x80 or >= '！' and <= '～') q = "";
        bool onSearch = ModGameOptionsMenu.TabIndex == ModGameOptionsMenu.SearchTab;
        if (SettingsSearch.Tokens(q).Length == 0)
        {
            searchQuery = "";
            if (onSearch) OpenMenu.ChangeTab(ReturnTab, false);
            return;
        }
        searchQuery = q;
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

        foreach (var vanillaButton in new[] { __instance.GameSettingsButton, __instance.RoleSettingsButton, __instance.GamePresetsButton })
        {
            vanillaButton.gameObject.SetActive(false);
            __instance.ControllerSelectable.Remove(vanillaButton);
        }
        var gameSettingsLabel = __instance.transform.FindChild("GameSettingsLabel");
        if (gameSettingsLabel != null) gameSettingsLabel.gameObject.SetActive(styled);

        ShowCrewHelp(__instance);
        __instance.transform.Find("Background")?.gameObject.SetActive(styled);

        var buttonParent = __instance.GameSettingsButton.transform.parent;
        var searchPos = new Vector3(SearchBoxPosition.x, SearchBoxPosition.y, __instance.GameSettingsButton.transform.localPosition.z);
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
        if (!styled && !Remote) SettingsUI.SettingsTour.Create(buttonParent, new Vector3(TourButtonX, SearchBoxPosition.y, searchPos.z), __instance.transform, __instance.gameObject.layer);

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

        Cats.Clear();
        generalSet = SettingsUI.SettingsPages.GeneralGroups().SelectMany(g => g.Opts).Select(o => o.Item).ToHashSet();
        modeSet = SettingsUI.SettingsPages.ModeGroups().SelectMany(g => g.Opts).Select(o => o.Item).ToHashSet();
        assignSet = SettingsUI.SettingsPages.AssignGroups().SelectMany(g => g.Opts).Select(o => o.Item).ToHashSet();
        int start = SettingsUI.SettingsTour.FirstTime && Available(ModGameOptionsMenu.EasyTab) ? ModGameOptionsMenu.EasyTab : ModGameOptionsMenu.PlayTab;
        int first = lastTab >= 0 && Available(lastTab) ? lastTab : styled || Remote ? 1 : start;
        section = SectionOf(first);
        BuildCats(__instance);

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
        LookHost = Object.Instantiate(templateGameOptionsMenu, __instance.GameSettingsTab.transform.parent);
        LookHost.name = "LookPage";
        LookHost.gameObject.SetActive(false);

        AddonHost = Object.Instantiate(templateGameOptionsMenu, __instance.GameSettingsTab.transform.parent);
        AddonHost.name = "AddonsPage";
        AddonHost.gameObject.SetActive(false);
        ModeratorHost = Object.Instantiate(templateGameOptionsMenu, __instance.GameSettingsTab.transform.parent);
        ModeratorHost.name = "ModeratorsPage";
        ModeratorHost.gameObject.SetActive(false);
        StyleHost = Object.Instantiate(templateGameOptionsMenu, __instance.GameSettingsTab.transform.parent);
        StyleHost.name = "StylePage";
        StyleHost.gameObject.SetActive(false);

        __instance.ChangeTab(first, false);
    }

    static HashSet<OptionItem> generalSet = new(), modeSet = new(), assignSet = new();
    static string builtCatsKey;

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

    static Cat CatFor(int tab) => tab switch
    {
        _ when tab == ModGameOptionsMenu.PresetTab => new Cat { TabNum = tab, Presets = true },
        _ when tab == ModGameOptionsMenu.PlayTab => new Cat { TabNum = tab, Play = true },
        _ when tab == ModGameOptionsMenu.EasyTab => new Cat { TabNum = tab, Easy = true },
        _ when tab == ModGameOptionsMenu.ModeTab => new Cat { TabNum = tab, Mode = true },
        _ when tab == ModGameOptionsMenu.AssignTab => new Cat { TabNum = tab, Assign = true },
        _ when tab == ModGameOptionsMenu.WordsTab => new Cat { TabNum = tab, Words = true },
        _ when tab == ModGameOptionsMenu.LookTab => new Cat { TabNum = tab, Look = true },
        _ when tab == ModGameOptionsMenu.AddonTab => new Cat { TabNum = tab, Addon = true },
        _ when tab == ModGameOptionsMenu.ModeratorTab => new Cat { TabNum = tab, Moderator = true },
        _ when tab == ModGameOptionsMenu.ActiveTab => new Cat { TabNum = tab, Active = true },
        _ when tab < ModGameOptionsMenu.FirstModTab => new Cat { TabNum = tab },
        _ => new Cat { TabNum = tab, Tab = (TabGroup)(tab - ModGameOptionsMenu.FirstModTab) },
    };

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
        SettingsUI.MenuRail.SetUsable(SettingsUI.MenuSection.Presets, !Remote || RemotePresets);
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
                list.Add(new Cat { TabNum = ModGameOptionsMenu.ModeratorTab, Moderator = true });
                break;
            case SettingsUI.MenuSection.Rules:
                list.Add(new Cat { TabNum = 1 });
                if (general) list.Add(new Cat { TabNum = ModGameOptionsMenu.FirstModTab + (int)TabGroup.ModMainSettings, Tab = TabGroup.ModMainSettings });
                list.Add(new Cat { TabNum = ModGameOptionsMenu.WordsTab, Words = true });
                list.Add(new Cat { TabNum = ModGameOptionsMenu.LookTab, Look = true });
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

        bool onRolePage = cur == ModGameOptionsMenu.SearchTab || cur == ModGameOptionsMenu.ActiveTab
            || (cur >= ModGameOptionsMenu.FirstModTab && cur < ModGameOptionsMenu.SearchTab && cur != ModGameOptionsMenu.FirstModTab + (int)TabGroup.ModMainSettings);
        if (!onRolePage) SettingsUI.RolePage.Unbuild();
        if (cur != ModGameOptionsMenu.SearchTab && !Available(cur)) backToGame = true;
    }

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

    internal static void Restyle() => restyle = OpenMenu;
    internal static bool RestylePending => restyle;

    static void RebuildStyle()
    {
        restyle = false;
        var menu = OpenMenu;
        if (!menu) return;
        Restyling = true;
        try { RebuildAll(menu); }
        finally { Restyling = false; }
    }

    internal static bool Restyling { get; private set; }

    static void RebuildAll(GameSettingMenu menu)
    {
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

    internal static void Tick()
    {
        if (!OpenMenu) return;
        if (restyle) { RebuildStyle(); return; }
        var vanillaMode = GameOptionsManager.Instance != null ? GameOptionsManager.Instance.currentGameMode : openVanillaMode;
        if (vanillaMode != openVanillaMode)
        {
            if (TownOfHostL.Core.VanillaHideAndSeek.IsSwitching || !GameManager.Instance) return;
            openVanillaMode = vanillaMode;
            RebuildForMode();
            return;
        }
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
        __instance.ControllerSelectable = new();
    }

    [HarmonyPatch(nameof(GameSettingMenu.ChangeTab)), HarmonyPostfix]
    public static void ChangeTabPostfix(GameSettingMenu __instance, int tabNum, [HarmonyArgument(1)] bool previewOnly)
    {
        if (previewOnly || ModGameOptionsMenu.IsModTab(tabNum) || (SettingsUI.MenuStyle.On && StyleHost != null)) return;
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
            if (LookHost != null) LookHost.gameObject.SetActive(false);
            if (StyleHost != null) StyleHost.gameObject.SetActive(false);
            if (AddonHost != null) AddonHost.gameObject.SetActive(false);
            if (ModeratorHost != null) ModeratorHost.gameObject.SetActive(false);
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
            else if (tabNum == ModGameOptionsMenu.ModeratorTab)
            {
                if (ModeratorHost != null)
                {
                    ModeratorHost.gameObject.SetActive(true);
                    SettingsUI.ModeratorsPage.Show();
                    SetDescription(__instance, Translator.GetString("MenuDescriptionText.Moderator"));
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
            else if (tabNum == ModGameOptionsMenu.LookTab)
            {
                if (LookHost != null)
                {
                    LookHost.gameObject.SetActive(true);
                    SettingsUI.LookPage.Show();
                    SetDescription(__instance, Translator.GetString("MenuDescriptionText.Look"));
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
                bool active = tabNum == ModGameOptionsMenu.ActiveTab;
                if (!modPage) SettingsUI.RolePage.Prepare(active ? null : group, isSearch ? searchQuery : "", active);
                shown.gameObject.SetActive(true);
                if (!modPage) SettingsUI.RolePage.Apply();
                SettingsUI.SettingsPages.RefreshFromOutside();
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
    private static bool forced;

    internal static void ForceClose(GameSettingMenu menu)
    {
        if (!menu) return;
        SettingsUI.AskBox.Close();
        if (SettingsUI.OptEditor.IsTyping) SettingsUI.OptEditor.EndInput(false);
        if (SettingsUI.TextField.Typing) SettingsUI.TextField.Blur();
        SettingsUI.VanillaGame.Dirty = false;
        forced = true;
        try { menu.Close(); }
        finally { forced = false; }
    }

    [HarmonyPatch(nameof(GameSettingMenu.Close)), HarmonyPrefix]
    private static bool ClosePrefix()
    {
        if (forced) return true;
        if (SettingsUI.OptEditor.IsTyping)
        {
            SettingsUI.OptEditor.EndInput(false);
            return false;
        }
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
                if (!m || m.GetInstanceID() >= 0 || !purged.Add(m.Pointer)) continue;
                if (!m.name.EndsWith("(Instance)", StringComparison.Ordinal)) continue;
                UnityEngine.Object.Destroy(m);
            }
        }
        purged.Clear();
    }

    [HarmonyPatch(nameof(GameSettingMenu.Close)), HarmonyPostfix]
    private static void ClosePostfix(bool __runOriginal)
    {
        if (__runOriginal) CloseMenu();
    }

    private static void CloseMenu()
    {
        restyle = false;
        PurgeInstancedMaterials(OpenMenu);
        PurgeInstancedMaterials(ModTab);
        PurgeInstancedMaterials(RoleHost);
        PurgeInstancedMaterials(PresetHost);
        PurgeInstancedMaterials(ModeHost);
        PurgeInstancedMaterials(AssignHost);
        PurgeInstancedMaterials(PlayHost);
        PurgeInstancedMaterials(EasyHost);
        PurgeInstancedMaterials(WordsHost);
        PurgeInstancedMaterials(LookHost);
        PurgeInstancedMaterials(StyleHost);
        PurgeInstancedMaterials(AddonHost);
        PurgeInstancedMaterials(ModeratorHost);
        SettingsUI.SettingsPages.Forget();
        if (AmongUsClient.Instance && AmongUsClient.Instance.AmHost) SettingsUI.VanillaGame.OnMenuClosed();
        else
        {
            if (SettingsUI.VanillaGame.Dirty) Modules.Net.RemoteSettings.SendVanilla();
            SettingsUI.VanillaGame.Dirty = false;
        }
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
        if (LookHost != null) UnityEngine.Object.Destroy(LookHost);
        if (StyleHost != null) UnityEngine.Object.Destroy(StyleHost);
        if (AddonHost != null) UnityEngine.Object.Destroy(AddonHost);
        if (ModeratorHost != null) UnityEngine.Object.Destroy(ModeratorHost);
        ModTab = null;
        RoleHost = null;
        PresetHost = null;
        ModeHost = null;
        AssignHost = null;
        PlayHost = null;
        EasyHost = null;
        WordsHost = null;
        LookHost = null;
        StyleHost = null;
        AddonHost = null;
        ModeratorHost = null;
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
