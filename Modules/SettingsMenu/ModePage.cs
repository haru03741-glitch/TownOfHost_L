using System;
using System.Collections.Generic;
using TMPro;
using TownOfHostL.Core.Modes;
using UnityEngine;
using Object = UnityEngine.Object;

namespace TownOfHostL.SettingsUI;

// 設定画面の「あそび方」の頁。真ん中 = ゲームモードの大きな札 (そのモードの試合の映像・名前・ひとこと) とマップの札、
// 右 = 選んでいる (当てている) モードの決まりと、次に開く頁へのボタン。
// 映像は当てている札と選んでいる札だけを動かす。押すとその場で切り替わり、画面は閉じない。
internal static class ModePage
{
    public static readonly Color TabColor = new(0.5f, 0.85f, 0.75f, 1f);

    private static readonly Vector3 Center = new(4.41f, -2.2f, -6f);
    private const float W = 6.3f, H = 4.15f, SideW = 2.1f, ListW = W - SideW - 0.15f;
    private const float Gap = 0.09f, CardH = 1.4f, PicH = 1.03f;
    private static readonly Color SubText = new(0.78f, 0.81f, 0.87f, 1f), Line = new(0.3f, 0.32f, 0.37f, 1f);

    private sealed class Mode
    {
        public string Key;         // 名前の訳のキー
        public string Film;        // 映像の名前
        public Color Color;
        public Func<bool> On;
        public Action Pick;
        public SpriteRenderer Screen;
        public int Frame = -1;
        public bool Missing;       // 映像が読めなかった (読み直さない)
        public float T;
    }

    private static readonly List<Mode> Modes = new();
    private static GameObject _root;
    private static UiScreen _screen;
    private static Holder _side;
    private static IntPtr _menu;
    private static int _key;
    private static Mode _hover;
    private static bool _sideDirty;
    private static float _last;

    public static bool Built => _root && _screen != null && _screen.Alive;

    private static string Tr(string key) => Translator.GetString(key);

    public static void Forget()
    {
        _screen?.Clear();
        _screen = null;
        if (_root) Object.Destroy(_root);
        _root = null;
        _side = null;
        _menu = IntPtr.Zero;
        _hover = null;
        Modes.Clear();
    }

    public static void Build(GameOptionsMenu m)
    {
        if (Built && m && _menu == m.Pointer) { RefreshFromOutside(); return; }
        Forget();
        if (!m || !UiAssets.Box) return;
        for (int i = 0; i < m.transform.childCount; i++)
        {
            var c = m.transform.GetChild(i);
            if (c.name != "CloseButton") c.gameObject.SetActive(false);
        }
        _root = Widget.Node("Tohl_modeselect", m.transform, m.gameObject.layer);
        _root.transform.localPosition = Center;
        _root.AddComponent<UnityEngine.Rendering.SortingGroup>().sortingOrder = 5;
        SettingsCover.Add(_root);
        _menu = m.Pointer;
        _screen = new UiScreen(_root.transform) { MaxWidth = W, BaseOrder = 1 };
        Rebuild();
    }

    // 外 (コマンド・ほかの頁) でモードかマップが変わっていれば組み直す
    public static void RefreshFromOutside()
    {
        if (Built && SettingsPages.TopKey() != _key) Rebuild();
    }

    private static void Rebuild()
    {
        if (!Built) return;
        _key = SettingsPages.TopKey();
        _hover = null;

        Modes.Clear();
        for (int i = 0; i < Options.gameModes.Length; i++)
        {
            int index = i;
            string key = Options.gameModes[i];
            Modes.Add(new Mode
            {
                Key = key,
                Film = "mode_" + key.ToLowerInvariant(),
                Color = key switch { "TaskBattle" => new Color(0.45f, 0.85f, 1f), "SuddenDeath" => new Color(1f, 0.42f, 0.38f), _ => new Color(0.55f, 0.9f, 0.6f) },
                On = () => !SettingsPages.InVanillaHns && Options.GameMode.GetValue() == index,
                Pick = () => SettingsPages.SelectMode(index),
            });
        }
        Modes.Add(new Mode
        {
            Key = "VanillaHideAndSeekLabel",
            Film = "mode_hideandseek",
            Color = new Color(1f, 0.75f, 0.35f),
            On = () => SettingsPages.InVanillaHns,
            Pick = () => TownOfHostL.Core.VanillaHideAndSeek.Request(AmongUs.GameOptions.GameModes.HideNSeek),
        });

        var left = new Stack(false) { Gap = Gap, Width = ListW };
        float w = (ListW - Gap) / 2f;
        for (int i = 0; i < Modes.Count; i += 2)
        {
            var line = new Stack(true) { Gap = Gap, Align = Align.Start };
            line.Add(Card(Modes[i], w));
            if (i + 1 < Modes.Count) line.Add(Card(Modes[i + 1], w));
            left.Add(line);
        }
        left.Add(new Spacer(ListW, 0.02f));
        left.Add(new Label($"{Tr("ModePage.Map")}  <size=80%><color=#9AA3B5>{SettingsPages.MapName()}</color></size>", 1.5f) { Bold = true, Width = ListW });
        var maps = SettingsPages.MapTop(ListW, 0.66f);
        if (maps != null) left.Add(maps);

        _side = new Holder(new Vector2(SideW, H), Side());
        _screen.Set(new Stack(true, new Holder(new Vector2(ListW, H), left), _side) { Gap = 0.15f, Align = Align.Start });
        // 映像は今のモードの物だけ先に読み、残りは 1 フレームに 1 本ずつ (Tick)
        foreach (var m in Modes) m.Frame = -1;
        var now = Current();
        if (now != null) Show(now, 0);
    }

    private static Widget Card(Mode m, float w)
    {
        bool on = m.On();
        var card = new Layers(w, CardH);
        Button frame = null;
        frame = new Button((Widget)null, () => { if (!m.On() && SettingsPages.CanEdit()) m.Pick(); })
        {
            Size = new Vector2(w, CardH),
            Color = on ? m.Color : Line,
            Fill = on ? Color.Lerp(Color.black, m.Color, 0.25f) : new Color(0.055f, 0.06f, 0.075f, 1f),
            OnHover = () => { _hover = m; m.T = 0f; _sideDirty = true; if (m.Screen) UiFx.Play(m.Screen, UiFx.ChannelColor, 0.12f, p => m.Screen.color = Color.Lerp(Shade(m), Color.white, p)); },
            OnUnhover = () => { if (_hover == m) _hover = null; _sideDirty = true; Show(m, 0); if (m.Screen) m.Screen.color = Shade(m); },
        };
        card.Add(frame, 0f, 0f);
        card.Add(new Film(new Vector2(w - 0.12f, PicH), m, Shade(m)), 0.06f, 0.06f);
        var name = new Label(Tr(m.Key).RemoveHtmlTags(), 1.6f) { Bold = true, NoWrap = true, MinFontSize = 0.9f, Width = w - 0.2f - (on ? 0.62f : 0f), Color = on ? Color.Lerp(m.Color, Color.white, 0.25f) : Color.white };
        card.Add(name, 0.1f, 0.06f, false, true);
        if (on) card.Add(new Label(Tr("ModePage.Now"), 1.05f) { Bold = true, NoWrap = true, MinFontSize = 0.7f, Width = 0.58f, TextAlign = TextAlignmentOptions.Right, Color = m.Color }, 0.1f, 0.09f, true, true);
        return card;
    }

    // 選んでいない札の映像は少し暗く (選んでいる札が目に入りやすいように)
    private static Color Shade(Mode m) => m.On() ? Color.white : new Color(0.62f, 0.62f, 0.66f, 1f);

    private static Mode Current()
    {
        foreach (var m in Modes) if (m.On()) return m;
        return Modes.Count > 0 ? Modes[0] : null;
    }

    private static Widget Side()
    {
        var m = _hover ?? Current();
        var col = new Stack(false) { Gap = 0.09f, Width = SideW };
        if (m == null) return col;
        bool on = m.On();
        col.Add(SectionPage.Hero(SideW, m.Color, Tr(m.Key).RemoveHtmlTags(), on ? Tr("ModePage.Now") : SettingsPages.CanEdit() ? Tr("ModePage.Click") : ""));
        col.Add(new Label(Tr("ModePage.About." + m.Key), 1.25f) { Width = SideW, Color = Color.white });
        if (!on || _hover != null) return col;
        col.Add(new Spacer(SideW, 0.06f));
        // 次に開く頁: そのモードだけの設定・役職・試合のルール (今のモードで開ける物だけ)
        bool first = true;
        void Next(string key, int tab)
        {
            if (!GameSettingMenuPatch.Available(tab)) return;
            col.Add(new Button(new Label(Tr(key), 1.35f) { Bold = true, Width = SideW - 0.3f, MinFontSize = 0.8f, NoWrap = true, TextAlign = TextAlignmentOptions.Center },
                () => GameSettingMenuPatch.Open(tab)) { Size = new Vector2(SideW, 0.42f), Color = first ? m.Color : Line });
            first = false;
        }
        Next("ModePage.ToMode", ModGameOptionsMenu.ModeTab);
        Next("ModePage.ToRoles", GameSettingMenuPatch.FirstRoleTab());
        Next("ModePage.ToRules", 1);
        return col;
    }

    // 映像のコマを映す。映像が無ければ何も映さない (札は名前だけになる)
    private static void Show(Mode m, int frame)
    {
        if (!m.Screen || m.Frame == frame) return;
        var f = Footage.Get(m.Film);
        if (f == null) return;
        m.Frame = frame;
        m.Screen.sprite = f.Frame(frame);
    }

    public static void Tick()
    {
        if (!Built || !_root.activeInHierarchy) return;
        if (_sideDirty)
        {
            _sideDirty = false;
            if (_side?.Screen != null && _side.Screen.Alive) _side.Screen.Set(Side());
        }
        float now = Time.unscaledTime, dt = Math.Min(now - _last, 0.1f);
        _last = now;
        foreach (var m in Modes)
            if (m.Frame < 0 && !m.Missing) { Show(m, 0); m.Missing = m.Frame < 0; break; }
        var run = _hover ?? Current();
        if (run == null) return;
        var f = Footage.Get(run.Film);
        if (f == null || f.Count < 2) return;
        run.T += dt;
        Show(run, (int)(run.T * f.Fps) % f.Count);
    }

    // 札の映像の置き場
    private sealed class Film : Widget
    {
        private readonly Vector2 _size;
        private readonly Mode _mode;
        private readonly Color _shade;

        public Film(Vector2 size, Mode mode, Color shade) { _size = size; _mode = mode; _shade = shade; }

        public override GameObject Build(Transform parent, BuildCtx ctx, float maxWidth, out Vector2 size)
        {
            size = _size;
            var go = Node("Film", parent, ctx.Layer);
            var back = Node(UiScreen.BackName, go.transform, ctx.Layer).AddComponent<SpriteRenderer>();
            back.sprite = UiAssets.Blank;
            back.color = Color.Lerp(Color.black, _mode.Color, 0.14f);
            var b = back.sprite ? back.sprite.bounds.size : Vector3.one;
            back.transform.localScale = new Vector3(_size.x / Math.Max(b.x, 0.0001f), _size.y / Math.Max(b.y, 0.0001f), 1f);
            var sr = Node("Screen", go.transform, ctx.Layer).AddComponent<SpriteRenderer>();
            sr.color = _shade;
            // 映像のコマは幅が 1 単位
            sr.transform.localScale = new Vector3(_size.x, _size.x, 1f);
            sr.transform.localPosition = new Vector3(0f, 0f, -0.01f);
            _mode.Screen = sr;
            return go;
        }
    }
}
