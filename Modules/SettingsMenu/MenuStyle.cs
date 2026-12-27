using System;
using System.Collections.Generic;
using System.Linq;
using TMPro;
using UnityEngine;
using TownOfHostL.Modules;
using TownOfHostL.Roles.Core;
using Object = UnityEngine.Object;

namespace TownOfHostL.SettingsUI;

/// <summary>
/// 設定画面の見た目。L の見た目は本体が持ち (Now == null)、ほかの MOD 風の見た目は画面パック (UIHM・UIK) がこのクラスを継いで持つ。
/// どれにするかはこの端末だけの設定で、画面の下の「画面」のボタンで替える
/// </summary>
internal abstract class MenuStyle
{
    /// <summary>この見た目が入っている画面パック</summary>
    public abstract string Pack { get; }
    /// <summary>切り替えのボタンに出す名前</summary>
    public abstract string Short { get; }

    // ---- 左の列 ----
    /// <summary>左の列に並べる頁 (上から)。shown = 今出せる役職の区分</summary>
    public abstract IEnumerable<int> CatTabs(bool general, IReadOnlyList<TabGroup> shown);
    /// <summary>左の列のボタンの字。null なら L と同じ</summary>
    public abstract string LabelOf(int tab);
    /// <summary>その頁を開いている時に、左の列で光らせる頁</summary>
    public virtual int CatOf(int tab) => tab;
    public abstract Color CatFill(int tab);
    public abstract Color CatPicked { get; }
    public abstract Color CatText { get; }

    /// <summary>左の列のボタンを、本編のボタンの所に本編の形のまま置く時の場所 (本編の「ゲーム設定」のボタンからのずれ) と大きさ。null = hamo 風の縦の列</summary>
    public virtual (Vector2 at, Vector2 scale)? PlaceOf(int tab) => null;
    /// <summary>本編の「?」のクルーの説明の箱を出すか</summary>
    public virtual bool ShowsCrewHelp => false;
    /// <summary>説明の箱に出す文 (その頁を開いた時)</summary>
    public virtual string HelpOf(int tab) => null;
    /// <summary>検索欄の左上と幅と高さ (1 = 本編の座標の 1。原点は画面の左上)</summary>
    public abstract Rect SearchRect { get; }

    // ---- 画面 ----
    public abstract void CreateBar(Transform parent, Vector3 topLeft, int layer);
    public abstract void Forget();
    public abstract bool Built { get; }
    /// <summary>この見た目で出す頁か (そうでない頁は L の物をそのまま使う)</summary>
    public abstract bool Handles(int tab);
    public abstract void Build(GameOptionsMenu menu);
    public abstract void Show(int tab, string query);
    public abstract void RefreshFromOutside();
    public abstract void Tick();
    /// <summary>頁の一番上の札の列</summary>
    public abstract Widget TopRow();

    // ---- 選ぶ ----

    private static MenuStyle[] all;
    private static int allOf;

    /// <summary>ON の画面パックの見た目</summary>
    public static IEnumerable<MenuStyle> Choices
    {
        get
        {
            // パックを後から足すと型が増えるので、その時だけ集め直す
            var types = Packs.AllTypes;
            if (all == null || allOf != types.Length)
            {
                allOf = types.Length;
                all = types.Where(t => !t.IsAbstract && t.IsSubclassOf(typeof(MenuStyle))).Select(t => (MenuStyle)Activator.CreateInstance(t)).ToArray();
            }
            return all.Where(s => Packs.UiOn(s.Pack));
        }
    }

    /// <summary>今の見た目。null = L</summary>
    public static MenuStyle Now => Main.SettingsStyle?.Value is { Length: > 0 } id ? Choices.FirstOrDefault(s => s.Pack == id) : null;
    public static bool On => Now != null;

    public static void Pick(string pack)
    {
        if (Main.SettingsStyle == null || (Now?.Pack ?? "") == pack) return;
        Main.SettingsStyle.Value = pack;
        GameSettingMenuPatch.Restyle();
    }

    /// <summary>作った物を全部片付ける (設定画面を閉じる時)</summary>
    public static void ForgetAll()
    {
        if (all != null) foreach (var s in all) s.Forget();
        if (_switch == null) return;
        _switch.Clear();
        if (_switch.Alive) Object.Destroy(_switch.Root.gameObject);
        _switch = null;
    }

    public static Color TabColor(int tab)
    {
        int g = tab - ModGameOptionsMenu.FirstModTab;
        return tab >= ModGameOptionsMenu.FirstModTab && tab < ModGameOptionsMenu.SearchTab ? GameSettingMenuPatch.CatColor((TabGroup)g) : Color.white;
    }

    // ---- 見た目を替えるボタン ----

    private static UiScreen _switch;
    private const float SwitchH = 0.28f;
    private static readonly Color SwitchOn = new(0.16f, 0.45f, 0.62f), SwitchOff = new(0.2f, 0.22f, 0.27f);

    /// <summary>「画面 [L][hamo][K]」。画面パックを入れていなければ出さない</summary>
    public static void CreateSwitch(Transform parent, Vector3 pos, int layer)
    {
        var choices = Choices.ToArray();
        if (!UiAssets.Box || choices.Length == 0) return;
        _switch = Screen("Tohl_StyleSwitch", parent, pos + new Vector3(choices.Length > 1 ? -0.47f : 0f, 0f, 0f), layer);
        var row = new Stack(true, new Label(Translator.GetString("MenuStyle.Screen"), 1.3f) { Bold = true, NoWrap = true, Width = 0.42f, MinFontSize = 0.7f, Color = Color.white, TextAlign = TextAlignmentOptions.Right }) { Gap = 0.05f };
        string now = Now?.Pack ?? "";
        void Add(string text, string pack) => row.Add(Text(text, text.Length > 2 ? 0.62f : 0.42f, now == pack ? SwitchOn : SwitchOff, () => Pick(pack), SwitchH));
        Add("L", "");
        foreach (var s in choices) Add(s.Short, s.Pack);
        _switch.Set(row);
    }

    public static UiScreen Screen(string name, Transform parent, Vector3 pos, int layer)
    {
        var go = Widget.Node(name, parent, layer);
        go.transform.localPosition = pos;
        go.AddComponent<UnityEngine.Rendering.SortingGroup>().sortingOrder = 20;
        SettingsCover.Add(go);
        return new UiScreen(go.transform) { MaxWidth = 8f, BaseOrder = 1, Anchor = Align.Start };
    }

    public static Button Text(string text, float w, Color c, Action act, float h) =>
        new(new Label(text, 1.35f) { Bold = true, NoWrap = true, Width = w - 0.12f, MinFontSize = 0.7f, TextAlign = TextAlignmentOptions.Center }, act)
        { Size = new Vector2(w, h), Padding = new Vector2(0.06f, 0.02f), Color = c, Fill = c };
}

/// <summary>画面パックの行の色と形 (OptEditor.StyleRow)。大きさは TOH-K の設定画面を測った物</summary>
internal sealed class RowLook
{
    public const float W = 6.22f, Pitch = 0.453f, WidePitch = 0.68f, H = 0.4f, WideH = 0.48f, ValueH = 0.35f, Square = 0.267f;
    /// <summary>字下げの段ごとの札の幅</summary>
    public static readonly float[] Shrink = { 1f, 0.92f, 0.88f, 0.84f, 0.8f };

    public float PlateX = 0.107f, PlateW = 3.84f, MinusX = 4.013f, ValueX = 4.347f, ValueW = 1.533f, PlusX = 5.933f, Font = 1f;
    /// <summary>本編のゲーム設定の行 (灰色の帯に右寄せの名前)</summary>
    public bool Slab;
    /// <summary>札の色。depth = 字下げの段、color = その行だけの色 (無ければ白)、own = 役職などの色で塗る行か</summary>
    public Func<int, Color, bool, Color> Plate;
    public Func<int, Color, bool, Color> Name;

    /// <summary>薄い札の上でも読める濃さにした色</summary>
    public static Color Dark(Color c)
    {
        float lum = c.r * 0.3f + c.g * 0.59f + c.b * 0.11f;
        const float max = 0.36f;
        return lum <= max ? c : new Color(c.r * max / lum, c.g * max / lum, c.b * max / lum, 1f);
    }

    public static readonly RowLook Game = new()
    {
        Slab = true, PlateX = 0.5f, PlateW = 2.72f, MinusX = 3.36f, ValueX = 3.68f, ValueW = 1.08f, PlusX = 4.81f,
        Plate = (_, _, _) => new Color(0.33f, 0.33f, 0.33f), Name = (_, _, _) => Color.white,
    };
}
