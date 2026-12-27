// Based on https://github.com/haru03741-glitch/More-Roles-Plus src/Options/SettingsPages.cs (GPL-3.0),
// which is based on https://github.com/Dolly1016/Nebula-Public NebulaPluginNova/Configuration/ConfigurationVariations.cs (GPL-3.0)
using System;
using System.Collections.Generic;
using AmongUs.GameOptions;
using System.Linq;
using HarmonyLib;
using TownOfHostL.Roles.Core;
using UnityEngine;

namespace TownOfHostL.SettingsUI;

internal static class SettingsPages
{
    public static readonly SectionPage General = new("generalpage", () => Translator.GetString("MenuCat.ModMainSettings"),
        GameSettingMenuPatch.CatColor(TabGroup.ModMainSettings), () => GeneralGroups());

    public static readonly SectionPage Game = new("gamepage", () => Translator.GetString("MenuCat.Game"),
        GameSettingMenuPatch.CatColor(null), () => GameGroups(), null, VanillaGame.Rebuild, TopKey) { HeroSub = MapName, HasPreview = true };

    public static readonly SectionPage Mode = new("modepage", ModeTitle, ModeColor, ModeGroups, SeekerTop, null, () => SeekerKey());

    internal static readonly Color AssignColor = new(0.55f, 0.75f, 1f, 1f);
    public static readonly SectionPage Assign = new("assignpage", () => Translator.GetString("MenuCat.Assign"), () => AssignColor, AssignGroups);

    internal static readonly Color FreeColor = new(1f, 0.69f, 0.37f, 1f);
    public static readonly SectionPage Free = new("freepage", () => Translator.GetString("MenuCat.Free"), () => FreeColor, FreeGroups);

    public static bool AnyBuilt => ModePage.Built || EasyPage.Built || PresetPage.Built || WordsPage.Built || General.Built || Game.Built || Mode.Built || Assign.Built || Free.Built || RolePage.Built || (MenuStyle.Now?.Built ?? false) || AddonsPage.Built || ModeratorsPage.Built;

    public static GameOptionsMenu GameTab;

    public static void Forget()
    {
        OptEditor.EndInput(false);
        UiFx.Clear();
        GameTab = null;
        General.Forget();
        Game.Forget();
        Mode.Forget();
        Assign.Forget();
        Free.Forget();
        ModePage.Forget();
        EasyPage.Forget();
        RolePage.Forget();
        MenuStyle.ForgetAll();
        PageLook.Forget();
        AddonsPage.Forget();
        ModeratorsPage.Forget();
        PresetPage.Forget();
        WordsPage.Forget();
        Footage.ReleaseAll();
        Tooltip.Hide();
        OptHistory.Clear();
        SettingsCover.Reset();
        JumpMenu.Forget();
        RolePickMenu.Forget();
        SettingsTour.Forget();
    }

    public static void RefreshMarks()
    {
        General.RefreshMarks();
        Game.RefreshMarks();
        Mode.RefreshMarks();
        Assign.RefreshMarks();
        Free.RefreshMarks();
    }

    public static void RefreshFromOutside()
    {
        RefreshOtherPages();
        RolePage.RefreshFromOutside();
        PresetPage.RefreshFromOutside();
    }

    public static void RefreshOtherPages()
    {
        General.RefreshFromOutside();
        Game.RefreshFromOutside();
        Mode.RefreshFromOutside();
        Assign.RefreshFromOutside();
        Free.RefreshFromOutside();
        ModePage.RefreshFromOutside();
        EasyPage.RefreshFromOutside();
        MenuStyle.Now?.RefreshFromOutside();
        ModeratorsPage.RefreshFromOutside();
    }

    public static int ResetAll()
    {
        Modules.PresetBackup.Auto("auto");
        int n = 0;
        Batch(() =>
        {
            foreach (var o in OptionItem.AllOptions)
                if (!ChatCommandTable.IsModeratorOption(o) && MenuOpt.IsEnabled(o) && MenuOpt.Of(o).Changed && MenuOpt.Of(o).ResetToDefault()) n++;
        });
        return n;
    }

    public static string SetChances(int? percent)
    {
        Modules.PresetBackup.Auto("auto");
        int changed = 0;
        Batch(() =>
        {
            foreach (var opt in Options.CustomRoleSpawnChances.Values)
            {
                if (opt.Tab == TabGroup.ModMainSettings || !MenuOpt.IsEnabled(opt)) continue;
                if (MenuOpt.Of(opt).Restore((percent ?? IRandom.Instance.Next(0, 11) * 10) / 10)) changed++;
            }
        });
        return string.Format(Translator.GetString("MenuStyle.Changed"), changed);
    }

    private static int _batch;
    public static bool Batching => _batch > 0;

    public static void Batch(System.Action write)
    {
        _batch++;
        try { write(); }
        finally { _batch--; }
        if (_batch == 0) RefreshAllSafe();
    }

    public static void RefreshAll()
    {
        RefreshFromOutside();
        GameSettingMenuPatch.RefreshCategoryLabels();
    }

    public static void RefreshAllSafe()
    {
        if (!AnyBuilt) return;
        try { RefreshAll(); }
        catch (Exception ex) { Logger.Exception(ex, "SettingsPages"); }
    }

    public static void AfterEdited(MenuOpt opt)
    {
        var item = opt.Item;
        if (item == null) return;
        if (item is PresetOptionItem) GameSettingMenuPatch.NotifyPresetChanged();
    }

    private static readonly HashSet<string> GeneralHeads = new() { "Head.System", "Head.Participation", "Head.ArtStyle" };

    internal static List<(SectionPage.Group group, OptionItem head)> TohlSections()
    {
        var list = new List<(SectionPage.Group, OptionItem)>();
        SectionPage.Group cur = null;
        OptionItem curHead = null;
        foreach (var option in OptionItem.AllOptions)
        {
            if (option.Tab != TabGroup.ModMainSettings || RoleSet.IsSwitch(option) || ChatCommandTable.IsModeratorOption(option)) continue;
            bool section = option is TextOptionItem && option.Parent == null;
            if (section || option.IsHeader)
            {
                cur = new SectionPage.Group { Title = SectionTitle(option), Color = option.NameColor };
                curHead = option;
                list.Add((cur, option));
                if (section) continue;
            }
            else if (option.Parent == null && cur != null && SectionStarts.TryGetValue(option.Name, out var startKey))
            {
                cur = new SectionPage.Group { Title = Translator.GetString(startKey), Color = cur.Color };
                list.Add((cur, curHead));
            }
            else if (option.Parent == null && cur != null && option.Name.StartsWith("MapOption_"))
            {
                cur = new SectionPage.Group { Title = option.GetName(disableColor: true).RemoveHtmlTags(), Color = cur.Color };
                list.Add((cur, curHead));
            }
            if (cur == null)
            {
                cur = new SectionPage.Group { Title = Translator.GetString("MenuCat.ModMainSettings") };
                list.Add((cur, null));
            }
            cur.Opts.Add(MenuOpt.Of(option));
        }
        return list;
    }

    // 見出しの無い所で次の節を始める設定 (Based on https://github.com/waffle-ful/Aeterna-End-K-not Modules/SettingsUI/SettingsPages.cs SectionStarts, GPL-3.0)
    private static readonly Dictionary<string, string> SectionStarts = new()
    {
        ["AutoDisplayLastResult"] = "SettingsUI.Sec.AfterGame",
        ["LadderDeath"] = "Head.Other",
        ["AutoAbortOnDisconnect"] = "SettingsUI.Sec.RoomFlow",
        ["AfkDetect"] = "SettingsUI.Sec.Entry",
        ["AnnounceVotingTime"] = "SettingsUI.Sec.Notices",
        ["Whisper"] = "SettingsUI.Sec.ChatRules",
        ["SuffixMode"] = "SettingsUI.Sec.Names",
        ["AddonShowMode"] = "SettingsUI.Sec.Display",
        ["AntiCheat"] = "SettingsUI.Sec.Safety",
        ["TeamChat"] = "SettingsUI.Sec.TeamChat",
        ["RoleComboNotTogether"] = "SettingsUI.Sec.RoleCombo",
    };

    internal static SectionPage.Group ModeratorGroup()
    {
        var g = new SectionPage.Group { Title = Translator.GetString("MenuCat.Moderator"), Color = ModeratorsPage.TabColor };
        foreach (var head in ChatCommandTable.ModeratorHeads) g.Opts.Add(MenuOpt.Of(head));
        return g;
    }

    private static bool IsGeneral(OptionItem head) => head != null && GeneralHeads.Contains(head.Name);

    private static bool IsAssign(OptionItem head) => head != null && head.Name == "Head.RoleAssign";

    internal static List<SectionPage.Group> AssignGroups()
    {
        var list = new List<SectionPage.Group>();
        foreach (var (g, head) in TohlSections())
            if (IsAssign(head) && !IsModeOnly(head)) list.Add(g);
        return list;
    }

    private static bool IsFree(OptionItem head) => head != null && head.Name is "Head.FreeRules" or "Head.AbilityTrigger";

    internal static List<SectionPage.Group> FreeGroups()
    {
        var list = new List<SectionPage.Group>();
        int no = 0;
        foreach (var (g, head) in TohlSections())
        {
            if (!IsFree(head)) continue;
            var cur = new SectionPage.Group { Title = g.Title, Color = g.Color };
            list.Add(cur);
            foreach (var o in g.Opts)
            {
                if (o.Item.Name == "FreeRule")
                {
                    cur = new SectionPage.Group { Title = string.Format(Translator.GetString("FreeRule"), ++no), Color = g.Color };
                    list.Add(cur);
                }
                cur.Opts.Add(o);
            }
        }
        return list;
    }

    private static bool IsModeOnly(OptionItem head)
        => head != null && head.GameMode != CustomGameMode.All && head.GameMode != CustomGameMode.Standard;

    internal static List<SectionPage.Group> ModeGroups()
    {
        var list = new List<SectionPage.Group>();
        foreach (var (g, head) in TohlSections())
            if (!IsGeneral(head) && IsModeOnly(head)) list.Add(g);
        return list;
    }

    internal static string ModeTitle()
    {
        var label = TownOfHostL.Core.Modes.ModeCatalog.Current.Label;
        return label.HasValue ? Translator.GetString(label.Value.Key).RemoveHtmlTags() : Translator.GetString("MenuCat.Mode");
    }

    internal static Color ModeColor()
    {
        var label = TownOfHostL.Core.Modes.ModeCatalog.Current.Label;
        return label.HasValue ? label.Value.Color : GameSettingMenuPatch.CatColor(null);
    }

    internal static List<SectionPage.Group> GeneralGroups()
    {
        var list = new List<SectionPage.Group>();
        foreach (var (g, head) in TohlSections())
            if (IsGeneral(head)) list.Add(g);
        return list;
    }

    private static string SectionTitle(OptionItem option)
    {
        if (option.IsHeaderName == "" || Enum.IsDefined(typeof(CustomRoles), option.Name))
            return option.GetName(disableColor: true).RemoveHtmlTags();
        return option.IsHeaderName.RemoveHtmlTags();
    }

    internal static List<SectionPage.Group> GameGroups()
    {
        var list = new List<SectionPage.Group>();
        var tohl = TohlSections();
        var rest = new List<SectionPage.Group>();
        foreach (var (g, head) in tohl)
        {
            if (IsGeneral(head) || IsModeOnly(head) || IsAssign(head) || IsFree(head)) continue;
            if (head == Options.GameMode)
            {
                g.Opts.RemoveAll(o => o.Item == Options.GameMode);
                if (g.Opts.Count > 0) list.Add(g);
            }
            else rest.Add(g);
        }
        foreach (var sec in VanillaGame.All)
        {
            var g = new SectionPage.Group { Title = sec.Title };
            g.Opts.AddRange(sec.Opts);
            if (g.Opts.Count > 0) list.Add(g);
        }
        list.AddRange(rest);
        return list;
    }

    private static readonly Color Accent = new(0.5f, 0.85f, 0.75f, 1f);

    private static IGameOptions GameOpts => GameOptionsManager.Instance?.CurrentGameOptions;

    internal static int TopKey() => HashCode.Combine(GameOpts != null ? (int)GameMap.Current : -1, InVanillaHns ? 15 : Options.GameMode.GetValue(), SeekerKey());

    internal static bool InVanillaHns => GameOptionsManager.Instance != null && GameOptionsManager.Instance.currentGameMode == AmongUs.GameOptions.GameModes.HideNSeek;

    private static int SeekerKey() => InVanillaHns ? TownOfHostL.Core.Modes.VanillaHnsSeekerPick.StateKey() : 0;

    private const int SeekerColumns = 5;
    private static readonly Color SeekerOn = new(1f, 0.35f, 0.35f, 1f);

    internal static Widget SeekerTop(bool edit)
    {
        if (!InVanillaHns) return null;
        const float gap = 0.06f;
        var all = TownOfHostL.Core.Modes.VanillaHnsSeekerPick.Candidates();
        int picks = all.Count(TownOfHostL.Core.Modes.VanillaHnsSeekerPick.IsPicked);
        float w = (SectionPage.RowW - gap * (SeekerColumns - 1)) / SeekerColumns;
        var title = new Label(string.Format(Translator.GetString(picks > 0 ? "VanillaHnsPick.Some" : "VanillaHnsPick.None"), picks), 1.3f)
        { Width = SectionPage.RowW, Bold = true, MinFontSize = 0.8f, TextAlign = TMPro.TextAlignmentOptions.Left };
        var column = new Stack(false, title) { Gap = gap, Width = SectionPage.RowW };
        Stack line = null;
        for (int i = 0; i < all.Count; i++)
        {
            if (i % SeekerColumns == 0) column.Add(line = new Stack(true) { Gap = gap, Align = Align.Start });
            var client = all[i];
            bool on = TownOfHostL.Core.Modes.VanillaHnsSeekerPick.IsPicked(client);
            int colorId = client.Character.Data.DefaultOutfit.ColorId;
            var color = colorId >= 0 && colorId < Palette.PlayerColors.Length ? (Color)Palette.PlayerColors[colorId] : Color.white;
            var name = client.Character.Data.PlayerName.RemoveHtmlTags().Replace("\n", " ");
            var label = new Label($"<color=#{TownOfHostL.Platform.HtmlColor.ToRgb(color)}>■</color> {name}", 1.2f)
            { Width = w - 0.12f, NoWrap = true, Bold = on, MinFontSize = 0.6f, TextAlign = TMPro.TextAlignmentOptions.Center };
            line.Add(new Button(label, () =>
            {
                if (!CanEdit()) return;
                TownOfHostL.Core.Modes.VanillaHnsSeekerPick.Toggle(client);
                RefreshAll();
            })
            {
                Size = new Vector2(w, 0.34f),
                Padding = new Vector2(0.06f, 0.02f),
                Color = on ? SeekerOn : OptEditor.Dim,
                Fill = on ? Color.Lerp(Color.black, SeekerOn, 0.4f) : null,
            });
        }
        return column;
    }

    internal static void SelectMode(int index)
    {
        if (InVanillaHns && !TownOfHostL.Core.VanillaHideAndSeek.Request(AmongUs.GameOptions.GameModes.Normal)) return;
        if (Options.GameMode.GetValue() != index) Options.GameMode.SetValue(index);
        RefreshAll();
    }

    internal static Widget MapTop(float rowW, float most)
    {
        var picker = GameTab ? GameTab.MapPicker : null;
        var icons = picker ? picker.AllMapIcons : null;
        if (icons == null || icons.Count == 0) return null;
        int cur = GameOpts != null ? (int)GameMap.Current : -1;
        const float gap = 0.1f;
        var line = new Stack(true) { Gap = gap };
        int count = 1;
        foreach (var icon in icons) if (icon != null && icon.MapIcon) count++;
        float btn = Mathf.Min(most, (rowW - gap * (count - 1)) / count);
        void Add(Sprite sprite, int id, bool flip)
        {
            bool on = id == cur;
            line.Add(new Button(new Picture(sprite, btn - 0.1f, btn - 0.1f) { Fit = true, FlipX = flip }, () => SelectMap(id))
            {
                Size = new Vector2(btn, btn),
                Padding = Vector2.zero,
                Color = on ? Accent : OptEditor.Dim,
                Fill = on ? Color.Lerp(Color.black, Accent, 0.35f) : null,
            });
        }
        foreach (var icon in icons)
        {
            if (icon == null || !icon.MapIcon) continue;
            int id = (int)icon.Name;
            Add(icon.MapIcon, id, false);
            if (icon.Name == MapNames.Skeld) Add(icon.MapIcon, DleksMap.MapId, true);
        }
        return new Stack(true, line) { Width = rowW };
    }

    internal static string MapName()
    {
        var o = GameOpts;
        if (o == null || !TranslationController.Instance) return "";
        if (GameMap.Current == MapNames.Dleks) return Translator.GetString("MapNameDleks");
        StringNames? n = o.MapId switch
        {
            0 => StringNames.MapNameSkeld,
            1 => StringNames.MapNameMira,
            2 => StringNames.MapNamePolus,
            4 => StringNames.MapNameAirship,
            5 => StringNames.MapNameFungle,
            _ => null,
        };
        return n.HasValue ? TranslationController.Instance.GetString(n.Value) : "";
    }

    public static bool CanEdit() => HostCanEdit() || Modules.Net.RemoteSettings.Allowed;

    public static bool HostCanEdit() => AmongUsClient.Instance && AmongUsClient.Instance.AmHost && GameStates.IsLobby && !GameStates.IsInGame
        && !TownOfHostL.Core.VanillaHideAndSeek.IsSwitching;

    internal static void PickMap(int id) => SelectMap(id);
    private static void SelectMap(int id)
    {
        var o = GameOpts;
        if (o == null || !CanEdit() || (int)GameMap.Current == id) return;
        DleksMap.SetLobbyMap(o, (byte)id);
        Modules.Net.RemoteSettings.PickedMap = (byte)id;
        VanillaGame.Dirty = true;
        RefreshAll();
    }
}

[HarmonyPatch(typeof(HudManager))]
[TownOfHostL.Core.Modes.PatchBundle(TownOfHostL.Core.Modes.PatchBundles.Settings)]
internal static class SettingsPagesTick
{
    [HarmonyPatch(nameof(HudManager.Update)), HarmonyPostfix]
    public static void Postfix()
    {
        if (!SettingsPages.AnyBuilt && !GameSettingMenuPatch.RestylePending) return;
        GameSettingMenuPatch.Tick();
        if (!SettingsPages.AnyBuilt) return;
        TextField.Tick();
        UiFx.Tick();
        ScrollView.TickAll();
        SettingsPages.Game.Tick();
        SettingsPages.General.Tick();
        SettingsPages.Mode.Tick();
        SettingsPages.Assign.Tick();
        SettingsPages.Free.Tick();
        ModePage.Tick();
        EasyPage.Tick();
        RolePage.Tick();
        MenuStyle.Now?.Tick();
        SettingsCover.Tick();
        JumpMenu.Tick();
        RolePickMenu.Tick();
        AskBox.Tick();
        OptEditor.Tick();
        RoleCard.Tick();
        SettingsTour.Tick();
    }
}
