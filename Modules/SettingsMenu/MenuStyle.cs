using System;
using System.Collections.Generic;
using System.Linq;
using TMPro;
using UnityEngine;
using TownOfHostL.Modules;
using TownOfHostL.Roles.Core;
using Object = UnityEngine.Object;

namespace TownOfHostL.SettingsUI;

internal abstract class MenuStyle
{
    public abstract string Pack { get; }
    public abstract string Short { get; }

    public abstract IEnumerable<int> CatTabs(bool general, IReadOnlyList<TabGroup> shown);
    public abstract string LabelOf(int tab);
    public virtual int CatOf(int tab) => tab;
    public abstract Color CatFill(int tab);
    public abstract Color CatPicked { get; }
    public abstract Color CatText { get; }

    public virtual (Vector2 at, Vector2 scale)? PlaceOf(int tab) => null;
    public virtual bool ShowsCrewHelp => false;
    public virtual string HelpOf(int tab) => null;
    public abstract Rect SearchRect { get; }

    public abstract void CreateBar(Transform parent, Vector3 topLeft, int layer);
    public abstract void Forget();
    public abstract bool Built { get; }
    public abstract bool Handles(int tab);
    public abstract void Build(GameOptionsMenu menu);
    public abstract void Show(int tab, string query);
    public abstract void RefreshFromOutside();
    public abstract void Tick();
    public abstract Widget TopRow();

    private static MenuStyle[] all;
    private static int allOf;

    public static IEnumerable<MenuStyle> Choices
    {
        get
        {
            var types = Packs.AllTypes;
            if (all == null || allOf != types.Length)
            {
                allOf = types.Length;
                all = types.Where(t => !t.IsAbstract && t.IsSubclassOf(typeof(MenuStyle))).Select(t => (MenuStyle)Activator.CreateInstance(t)).ToArray();
            }
            return all.Where(s => Packs.UiOn(s.Pack));
        }
    }

    public static MenuStyle Now => Main.SettingsStyle?.Value is { Length: > 0 } id ? Choices.FirstOrDefault(s => s.Pack == id) : null;
    public static bool On => Now != null;

    public static void Pick(string pack)
    {
        if (Main.SettingsStyle == null || (Now?.Pack ?? "") == pack) return;
        Main.SettingsStyle.Value = pack;
        GameSettingMenuPatch.Restyle();
    }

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

    private static UiScreen _switch;
    private const float SwitchH = 0.28f;
    private static readonly Color SwitchOn = new(0.16f, 0.45f, 0.62f), SwitchOff = new(0.2f, 0.22f, 0.27f);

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
    public static readonly float[] Shrink = { 1f, 0.92f, 0.88f, 0.84f, 0.8f };

    public float PlateX = 0.107f, PlateW = 3.84f, MinusX = 4.013f, ValueX = 4.347f, ValueW = 1.533f, PlusX = 5.933f, Font = 1f;
    public bool Slab;
    public Func<int, Color, bool, Color> Plate;
    public Func<int, Color, bool, Color> Name;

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
