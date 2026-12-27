using System;
using TMPro;
using UnityEngine;
using Object = UnityEngine.Object;

namespace TownOfHostL.SettingsUI;

// 設定画面の大きな 4 つの分かれ道 (あそび方・役職・ルール・プリセット)。左の列のいちばん上に、絵と名前の札で並べる。
// 押すと、左の列のボタンがその中の頁だけになる。選んでいる札の下の筋は、選び直すと次の札へ滑る。
internal enum MenuSection { Mode, Roles, Rules, Presets }

internal static class MenuRail
{
    public const float H = 0.74f;
    private const float Gap = 0.05f;
    private static readonly Color Ink = new(0.8f, 0.83f, 0.89f, 1f), Line = new(0.3f, 0.32f, 0.37f, 1f), Ground = new(0.07f, 0.075f, 0.095f, 1f);

    private static readonly (MenuSection section, string icon, Color color)[] Items =
    {
        (MenuSection.Mode, VanillaArt.Runner, ModePage.TabColor),
        (MenuSection.Roles, VanillaArt.Crowd, new Color(1f, 0.62f, 0.4f, 1f)),
        (MenuSection.Rules, VanillaArt.Cog, new Color(0.54f, 0.68f, 1f, 1f)),
        (MenuSection.Presets, VanillaArt.Copy, PresetPage.TabColor),
    };

    private static UiScreen _screen;
    private static GameObject _root;
    private static readonly Button[] Buttons = new Button[Items.Length];
    private static readonly bool[] Usable = new bool[Items.Length];
    private static SpriteRenderer _bar;
    private static int _on = -1;
    private static float _w;

    public static Color ColorOf(MenuSection s) => Items[(int)s].color;

    public static void Create(Transform parent, Vector3 center, float width, int layer, Action<MenuSection> pick)
    {
        Forget();
        if (!UiAssets.Box) return;
        _root = Widget.Node("Tohl_MenuRail", parent, layer);
        _root.transform.localPosition = center;
        _root.AddComponent<UnityEngine.Rendering.SortingGroup>().sortingOrder = 5;
        SettingsCover.Add(_root);
        _screen = new UiScreen(_root.transform) { MaxWidth = width, BaseOrder = 1 };
        _w = (width - Gap * (Items.Length - 1)) / Items.Length;
        var row = new Stack(true) { Gap = Gap };
        for (int i = 0; i < Items.Length; i++)
        {
            var (section, icon, color) = Items[i];
            var face = new Stack(false,
                VanillaArt.Icon(icon, 0.36f, Color.white),
                new Label(Translator.GetString("MenuSection." + section), 1.15f) { Bold = true, NoWrap = true, Width = _w - 0.08f, MinFontSize = 0.65f, TextAlign = TextAlignmentOptions.Center, Color = Ink }) { Gap = 0.02f };
            Usable[i] = true;
            row.Add(Buttons[i] = new Button(face, () => pick(section)) { Size = new Vector2(_w, H), Padding = new Vector2(0.04f, 0.04f), Color = Line, Fill = Ground });
        }
        _screen.Set(row);
        _bar = Widget.Node("Bar", _root.transform, layer).AddComponent<SpriteRenderer>();
        TownOfHostL.Platform.RendererCompat.SelfManaged(_bar);
        _bar.sprite = MenuArt.Round(0.03f);
        _bar.drawMode = SpriteDrawMode.Sliced;
        _bar.size = new Vector2(_w - 0.16f, 0.06f);
        _bar.sortingOrder = 60;
        _bar.enabled = false;
    }

    // コントローラーで選べるボタンに札を足す (左の列のボタンと同じ扱い)
    public static void AddSelectable(Il2CppSystem.Collections.Generic.List<UiElement> list)
    {
        foreach (var b in Buttons)
        {
            var pb = b != null && b.BackRenderer ? b.BackRenderer.transform.parent.GetComponent<PassiveButton>() : null;
            if (pb) list.Add(pb);
        }
    }

    // 左の列のボタンの真ん中に合わせる (親の座標の x)
    public static void AlignTo(float x)
    {
        if (!_root) return;
        var p = _root.transform.localPosition;
        _root.transform.localPosition = new Vector3(x, p.y, p.z);
    }

    public static void Forget()
    {
        _screen?.Clear();
        _screen = null;
        if (_root) Object.Destroy(_root);
        _root = null;
        _bar = null;
        _on = -1;
        Array.Clear(Buttons, 0, Buttons.Length);
    }

    // 今のモードで開く頁が無い札は暗くする (押すと、開けない理由を板の下に出す)
    public static void SetUsable(MenuSection section, bool usable)
    {
        int i = (int)section;
        if (Usable[i] == usable || Buttons[i] == null || !Buttons[i].BackRenderer) return;
        Usable[i] = usable;
        float a = usable ? 1f : 0.3f;
        foreach (var r in Buttons[i].BackRenderer.transform.parent.GetComponentsInChildren<SpriteRenderer>(true))
        {
            if (r == Buttons[i].BackRenderer || r == Buttons[i].FillRenderer) continue;
            var c = r.color;
            r.color = new Color(c.r, c.g, c.b, a);
        }
        foreach (var t in Buttons[i].BackRenderer.transform.parent.GetComponentsInChildren<TextMeshPro>(true)) t.alpha = a;
    }

    // 選んだ札を目立たせる (null = どれも選ばない。検索の結果を出している間)
    public static void Select(MenuSection? section)
    {
        int to = section is MenuSection s ? (int)s : -1;
        if (!_bar || to == _on) return;
        int from = _on;
        _on = to;
        for (int i = 0; i < Items.Length; i++)
        {
            var b = Buttons[i];
            if (b == null || !b.BackRenderer) continue;
            bool on = i == to;
            b.SetColor(on ? Items[i].color : Line);
            if (b.FillRenderer) b.FillRenderer.color = on ? Color.Lerp(Color.black, Items[i].color, 0.32f) : Ground;
        }
        _bar.enabled = to >= 0;
        if (to < 0) return;
        float y = -H / 2f + 0.07f;
        float X(int i) => (i - (Items.Length - 1) / 2f) * (_w + Gap);
        float x0 = from >= 0 ? X(from) : X(to), x1 = X(to);
        var c0 = from >= 0 ? Items[from].color : Items[to].color;
        var c1 = Items[to].color;
        var bar = _bar;
        UiFx.Play(bar, UiFx.ChannelMove, 0.18f, p =>
        {
            float q = UiFx.EaseOut(p);
            bar.transform.localPosition = new Vector3(x0 + (x1 - x0) * q, y, -0.1f);
            bar.color = Color.Lerp(c0, c1, q);
        });
        var t = Buttons[to]?.BackRenderer ? Buttons[to].BackRenderer.transform.parent : null;
        if (from >= 0 && t) UiFx.Pop(t, 0.05f, 0.18f);
    }
}

// 板の下に出す、今の頁の操作の案内 (本編のマウスの絵と短い文)
internal static class MenuHints
{
    private static GameObject _root;
    private static UiScreen _screen;
    private static string _shown;

    public static void Create(Transform parent, Vector3 center, int layer)
    {
        Forget();
        if (!UiAssets.Box) return;
        _root = Widget.Node("Tohl_MenuHints", parent, layer);
        _root.transform.localPosition = center;
        _root.AddComponent<UnityEngine.Rendering.SortingGroup>().sortingOrder = 5;
        SettingsCover.Add(_root);
        _screen = new UiScreen(_root.transform) { MaxWidth = 7f, BaseOrder = 1 };
    }

    // 右は画面を替えるボタン (MenuStyle.CreateSwitch) の場所なので、長い文は縮めてその手前に収める
    private const float Room = 4.2f;
    private static void Put(Widget w)
    {
        _screen.Set(w);
        float s = Mathf.Min(1f, Room / Mathf.Max(_screen.LastSize.x, 0.1f));
        _root.transform.localScale = new Vector3(s, s, 1f);
    }

    public static void Forget()
    {
        _screen?.Clear();
        _screen = null;
        if (_root) Object.Destroy(_root);
        _root = null;
        _shown = null;
    }

    // その場の短い知らせ (次に頁を替えるまで)
    public static void Say(string text)
    {
        if (_screen == null || !_screen.Alive || string.IsNullOrEmpty(text)) return;
        _shown = "";
        Put(new Plate(new Label(text, 1.4f) { Bold = true, TextAlign = TextAlignmentOptions.Center }) { Padding = new Vector2(0.2f, 0.06f), Radius = 0.14f, Color = new Color(0.03f, 0.035f, 0.05f, 0.92f) });
    }

    // key = 案内の文の訳のキー (「|」で区切って並べる)
    public static void Show(string key)
    {
        if (_screen == null || !_screen.Alive || key == _shown) return;
        _shown = key;
        if (key == null) { _screen.Clear(); return; }
        var row = new Stack(true) { Gap = 0.3f };
        foreach (var part in Translator.GetString(key).Split('|'))
            row.Add(new Stack(true, VanillaArt.Icon(VanillaArt.Mouse, 0.22f, new Color(0.85f, 0.88f, 0.94f)), new Label(part.Trim(), 1.3f) { NoWrap = true, Color = new Color(0.9f, 0.92f, 0.96f) }) { Gap = 0.06f });
        Put(new Plate(row) { Padding = new Vector2(0.2f, 0.06f), Radius = 0.14f, Color = new Color(0.03f, 0.035f, 0.05f, 0.88f) });
    }
}
