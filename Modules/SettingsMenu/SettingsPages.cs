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

// 設定画面の「ゲーム」(本編の設定と TOHL のゲームのルール)・「全般」(TOHL の表示・参加の制限など)・
// モードの頁 (かくれんぼなど、今のモードだけの決まりと役職) の頁。本編の設定か TOHL の設定かでは分けず、話題で分ける
internal static class SettingsPages
{
    public static readonly SectionPage General = new("generalpage", () => Translator.GetString("MenuCat.ModMainSettings"),
        GameSettingMenuPatch.CatColor(TabGroup.ModMainSettings), () => GeneralGroups());

    public static readonly SectionPage Game = new("gamepage", () => Translator.GetString("MenuCat.Game"),
        GameSettingMenuPatch.CatColor(null), () => GameGroups(true), null, VanillaGame.Rebuild, TopKey) { HeroSub = MapName, HasPreview = true };

    // 今のモードだけの設定の頁。題と色は今のモードで替わる (通常モードでは出す設定が無く、左の列にも出さない)
    public static readonly SectionPage Mode = new("modepage", ModeTitle, ModeColor, ModeGroups, SeekerTop, null, () => SeekerKey());

    // 配役設定の頁 (役職の割り当ての決まり・同時に出ない役職・一緒に出る役職)
    internal static readonly Color AssignColor = new(0.55f, 0.75f, 1f, 1f);
    public static readonly SectionPage Assign = new("assignpage", () => Translator.GetString("MenuCat.Assign"), () => AssignColor, AssignGroups);

    public static bool AnyBuilt => ModePage.Built || EasyPage.Built || PresetPage.Built || WordsPage.Built || General.Built || Game.Built || Mode.Built || Assign.Built || RolePage.Built || (MenuStyle.Now?.Built ?? false) || AddonsPage.Built;

    // ゲームの頁を作った本編の画面 (マップの絵を借りる)
    public static GameOptionsMenu GameTab;

    // 設定画面を閉じる・開き直す時: 頁と、頁が持つ物 (札・打ち込み欄・取り消しの履歴) を全部忘れる
    public static void Forget()
    {
        OptEditor.EndInput(false);
        // 壊れる物を握ったまま次に開くまで残さない
        UiFx.Clear();
        GameTab = null;
        General.Forget();
        Game.Forget();
        Mode.Forget();
        Assign.Forget();
        ModePage.Forget();
        EasyPage.Forget();
        RolePage.Forget();
        MenuStyle.ForgetAll();
        PageLook.Forget();
        AddonsPage.Forget();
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
    }

    // 外 (プリセット・コマンド・取り消し) で値を変えた後
    public static void RefreshFromOutside()
    {
        RefreshOtherPages();
        RolePage.RefreshFromOutside();
        PresetPage.RefreshFromOutside();
    }

    // 役職の頁 (RoleBrowser) の行で値を変えた後: 役職の頁以外の頁
    public static void RefreshOtherPages()
    {
        General.RefreshFromOutside();
        Game.RefreshFromOutside();
        Mode.RefreshFromOutside();
        Assign.RefreshFromOutside();
        ModePage.RefreshFromOutside();
        EasyPage.RefreshFromOutside();
        MenuStyle.Now?.RefreshFromOutside();
    }

    /// <summary>全部の設定を初期値に戻す (前の設定はバックアップに残る)。戻した数を返す</summary>
    public static int ResetAll()
    {
        Modules.PresetBackup.Auto("auto");
        int n = 0;
        Batch(() =>
        {
            foreach (var o in OptionItem.AllOptions)
                if (MenuOpt.IsEnabled(o) && MenuOpt.Of(o).Changed && MenuOpt.Of(o).ResetToDefault()) n++;
        });
        return n;
    }

    /// <summary>全部の役職の出現率をまとめて決める (null = でたらめ)。結果の文を返す</summary>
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

    // 値をまとめて書き換える間 (設定の文字列の読み込みなど) は値ごとに頁を書き直さず、終わった後に 1 回だけ書き直す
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

    // 画面の外 (OptionItem の値の変更) から呼ぶ形。画面の側の例外を、値を変えた側へ投げない
    public static void RefreshAllSafe()
    {
        if (!AnyBuilt) return;
        try { RefreshAll(); }
        catch (Exception ex) { Logger.Exception(ex, "SettingsPages"); }
    }

    // 頁の行で値を変えた後の、頁の外の後始末。プリセットとゲームモードは出る設定がまるごと変わるので、他の頁も書き直す
    // (押した行を持つ頁は、押した後の後始末が組み直す)
    public static void AfterEdited(MenuOpt opt)
    {
        var item = opt.Item;
        if (item == null) return;
        if (item is PresetOptionItem) GameSettingMenuPatch.NotifyPresetChanged();
    }

    // ---- TOHL の設定 (TabGroup.ModMainSettings) の節: 見出し (TextOptionItem か IsHeader の設定) から次の見出しまで ----

    // 「全般」の頁に置く節の見出し。ここに無い節は「ゲーム」の頁に置く
    private static readonly HashSet<string> GeneralHeads = new() { "Head.System", "Head.Participation", "Head.ArtStyle" };

    // 節と、その見出しの設定 (見出しより前の設定の節は null)
    internal static List<(SectionPage.Group group, OptionItem head)> TohlSections()
    {
        var list = new List<(SectionPage.Group, OptionItem)>();
        SectionPage.Group cur = null;
        OptionItem curHead = null;
        foreach (var option in OptionItem.AllOptions)
        {
            // 役職パックの ON/OFF は、ほかのパックとまとめて「パック」の節に出す (PackOpt)
            if (option.Tab != TabGroup.ModMainSettings || RoleSet.IsSwitch(option)) continue;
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
                // 見出しの無い長い並びを、画面の上だけで話題ごとに切る (設定の並びと保存は変えない)
                cur = new SectionPage.Group { Title = Translator.GetString(startKey), Color = cur.Color };
                list.Add((cur, curHead));
            }
            else if (option.Parent == null && cur != null && option.Name.StartsWith("MapOption_"))
            {
                // マップごとの設定は、マップごとに別の小見出しにする (スケルド・ミラ・ポーラス・エアシップ・ファングル)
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
        ["SuffixMode"] = "SettingsUI.Sec.Names",
        ["AddonShowMode"] = "SettingsUI.Sec.Display",
        ["AntiCheat"] = "SettingsUI.Sec.Safety",
        ["TeamChat"] = "SettingsUI.Sec.TeamChat",
        ["RoleComboNotTogether"] = "SettingsUI.Sec.RoleCombo",
    };

    private static bool IsGeneral(OptionItem head) => head != null && GeneralHeads.Contains(head.Name);

    // 配役設定の頁に置く節 (役職割り当て設定の見出しの節)
    private static bool IsAssign(OptionItem head) => head != null && head.Name == "Head.RoleAssign";

    internal static List<SectionPage.Group> AssignGroups()
    {
        var list = new List<SectionPage.Group>();
        foreach (var (g, head) in TohlSections())
            if (IsAssign(head) && !IsModeOnly(head)) list.Add(g);
        return list;
    }

    // モードの頁に置く節: 見出しが特定のモードだけの設定の節 (かくれんぼの決まり・専用の役職・タスクバトルなど)。
    // どのモードの節も同じ頁に入れておき、今のモードの物だけが出る (モードを変えても節の組み分けは変わらない)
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
        if (PackOpt.Group() is { } packs) list.Add(packs);
        foreach (var (g, head) in TohlSections())
            if (IsGeneral(head)) list.Add(g);
        return list;
    }

    private static string SectionTitle(OptionItem option)
    {
        // 役職の出現率の見出しは役職の紹介文なので、節の名前は役職名にする (紹介文は名前の「?」で読める)
        if (option.IsHeaderName == "" || Enum.IsDefined(typeof(CustomRoles), option.Name))
            return option.GetName(disableColor: true).RemoveHtmlTags();
        return option.IsHeaderName.RemoveHtmlTags();
    }

    // ---- ゲーム: ゲームモードの節 → 本編の設定の節 (本編の並びのまま) → TOHL のゲームのルールの節 ----

    // packs = 全般と同じ「パック」の節も一番上に置くか (検索では 2 回出ないように置かない)
    internal static List<SectionPage.Group> GameGroups(bool packs = false)
    {
        var list = new List<SectionPage.Group>();
        if (packs && PackOpt.Group() is { } mine) list.Add(mine);
        var tohl = TohlSections();
        var rest = new List<SectionPage.Group>();
        foreach (var (g, head) in tohl)
        {
            if (IsGeneral(head) || IsModeOnly(head) || IsAssign(head)) continue;
            if (head == Options.GameMode)
            {
                // ゲームモードは上の段のボタンで選ぶ (本編のかくれんぼも並べるため)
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

    // ---- マップとゲームモード (あそび方の頁 ModePage が使う) ----

    private static readonly Color Accent = new(0.5f, 0.85f, 0.75f, 1f);

    private static IGameOptions GameOpts => GameOptionsManager.Instance?.CurrentGameOptions;

    // あそび方・ゲームの頁の見た目が変わる値 (外で変えた時に組み直すかを決める)
    internal static int TopKey() => HashCode.Combine(GameOpts != null ? (int)GameMap.Current : -1, InVanillaHns ? 15 : Options.GameMode.GetValue(), SeekerKey());

    internal static bool InVanillaHns => GameOptionsManager.Instance != null && GameOptionsManager.Instance.currentGameMode == AmongUs.GameOptions.GameModes.HideNSeek;

    // ---- かくれんぼの鬼の指名 (VanillaHnsSeekerPick): 部屋にいる人のボタンを並べ、押した人が鬼になる ----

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

    // ゲームモードを選ぶ。TOHL のモードは設定の値を変え、本編のかくれんぼは部屋のモードごと切り替える
    internal static void SelectMode(int index)
    {
        // かくれんぼから戻す時は、部屋のモードが戻る前に値だけ決めておく
        if (InVanillaHns && !TownOfHostL.Core.VanillaHideAndSeek.Request(AmongUs.GameOptions.GameModes.Normal)) return;
        if (Options.GameMode.GetValue() != index) Options.GameMode.SetValue(index);
        RefreshAll();
    }

    internal static Widget MapTop(float rowW, float most)
    {
        // 本編の OnEnable を差し替えているので GameSettingMenu.Instance は当てにせず、頁を作った画面のマップの絵を使う
        var picker = GameTab ? GameTab.MapPicker : null;
        var icons = picker ? picker.AllMapIcons : null;
        if (icons == null || icons.Count == 0) return null;
        int cur = GameOpts != null ? (int)GameMap.Current : -1;
        // マップは名前の札を付けず、行の幅いっぱいに並べる (選んだマップの名前は右の見出しに出す)
        const float gap = 0.1f;
        var line = new Stack(true) { Gap = gap };
        // 本編の一覧に反転スケルドを足した数が行に収まる大きさ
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
            // 本編の一覧に反転スケルドは無いので、スケルドの絵を裏返してスケルドの隣に置く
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

    // 値を変えられるのは、ホストがロビーにいる間だけ (画面を開いたまま試合が始まった時に書かせない)
    // モードの切り替えの途中は、頁の本編の行が前のモードの物なので書かせない
    // モデレーターは、許されていれば自分の画面からホストの設定を変えられる (RemoteSettings)
    public static bool CanEdit() => HostCanEdit() || Modules.Net.RemoteSettings.Allowed;

    /// <summary>自分がホストで、ロビーにいて、設定を変えられる (プリセットなど、ホストの PC にある物に触る所はこちら)</summary>
    public static bool HostCanEdit() => AmongUsClient.Instance && AmongUsClient.Instance.AmHost && GameStates.IsLobby && !GameStates.IsInGame
        && !TownOfHostL.Core.VanillaHideAndSeek.IsSwitching;

    // 本編のマップ選びと同じ設定の欄へ書く (同期と保存は画面を閉じた時に本編の仕組みで)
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

// 頁の毎フレームの処理: 打ち込み欄の入力と、本編の窓が開いている間の頁の隠し。頁が無い間は何もしない
[HarmonyPatch(typeof(HudManager))]
[TownOfHostL.Core.Modes.PatchBundle(TownOfHostL.Core.Modes.PatchBundles.Settings)]
internal static class SettingsPagesTick
{
    [HarmonyPatch(nameof(HudManager.Update)), HarmonyPostfix]
    public static void Postfix()
    {
        if (!SettingsPages.AnyBuilt && !GameSettingMenuPatch.RestylePending) return;
        GameSettingMenuPatch.Tick();
        // 画面を閉じた (本編のモードが変わった) 時は、ここで終わり
        if (!SettingsPages.AnyBuilt) return;
        TextField.Tick();
        UiFx.Tick();
        ScrollView.TickAll();
        SettingsPages.Game.Tick();
        SettingsPages.General.Tick();
        SettingsPages.Mode.Tick();
        SettingsPages.Assign.Tick();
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
