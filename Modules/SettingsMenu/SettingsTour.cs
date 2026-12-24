using System;
using System.IO;
using TMPro;
using UnityEngine;

namespace TownOfHostL.SettingsUI;

/// <summary>
/// 設定画面のチュートリアル。初めて設定画面を開いた時に 1 回だけ自動で出し、板の上の「使い方」ボタンとチャットの /tutorial でいつでも見直せる。
/// 手順ごとに説明の窓を板の下の方へ出し、その手順の頁 (プリセット・ゲーム・役職の区分・配役設定・全般) へ左の列と同じように切り替える。
/// 後ろの頁はそのまま触れる (窓が覆うのは下の方だけ)。今のモードに無い頁の手順は飛ばす。
/// </summary>
internal static class SettingsTour
{
    private const string SeenPath = "./TOHL_DATA/SettingsTourSeen.txt";
    private const float BtnW = 1.0f, BtnH = 0.42f, Font = 1.25f;
    private const float PanelW = 5.9f, NavW = 1.15f, NavH = 0.38f;
    // 窓の置き場 (設定画面の座標・下の縁の高さ)。左の列を隠さないよう、板の側へ寄せる
    private const float PanelX = 1.35f, PanelBottom = -2.6f;
    private static readonly Color Line = new(0.36f, 0.38f, 0.42f, 1f);
    private static readonly Color Fill = new(0.12f, 0.13f, 0.15f, 1f);
    private static readonly Color PanelFill = new(0.06f, 0.07f, 0.09f, 0.97f);
    private static readonly Color Accent = new(1f, 0.82f, 0.2f, 1f);
    private static readonly Color Ink = new(0.9f, 0.92f, 0.95f, 1f);
    private static readonly Color Sub = new(0.7f, 0.72f, 0.76f, 1f);
    private static readonly Color Green = new(0.45f, 0.9f, 0.55f, 1f);

    // 手順: 翻訳のキー (SettingsTour.<Key>.Title / .Body) と、出す頁 (-1 = 今の頁のまま)
    private static readonly (string key, Func<int> tab)[] Steps =
    {
        ("Welcome", () => GameSettingMenuPatch.Available(ModGameOptionsMenu.EasyTab) ? ModGameOptionsMenu.EasyTab : 1),
        ("Preset", () => ModGameOptionsMenu.PresetTab),
        ("Game", () => 1),
        ("Values", () => 1),
        ("Roles", () => ModGameOptionsMenu.FirstModTab + (int)TabGroup.ImpostorRoles),
        ("Chance", () => ModGameOptionsMenu.FirstModTab + (int)TabGroup.ImpostorRoles),
        ("Assign", () => ModGameOptionsMenu.AssignTab),
        ("General", () => ModGameOptionsMenu.FirstModTab + (int)TabGroup.ModMainSettings),
        ("Search", () => -1),
        ("Done", () => -1),
    };

    private static UiScreen _button, _panel;
    private static int _step = -1;
    private static float _openedAt;
    private static bool _requested;   // /tutorial で頼まれた (次に設定画面を開いた時に出す)

    public static bool Running => _step >= 0;

    // 設定画面を開いている間は毎フレーム見るので、ファイルを見るのは 1 回だけにする。
    // 印を書けない時も、この起動の間はもう出さない
    private static bool? seen;
    private static bool Seen
    {
        get
        {
            if (seen is bool known) return known;
            try { seen = File.Exists(SeenPath); }
            catch (Exception) { seen = true; }
            return seen.Value;
        }
    }

    /// <summary>この人がまだ使い方の案内を見ていない (= 初めて設定画面を開いた)</summary>
    public static bool FirstTime => !Seen;

    private static void MarkSeen()
    {
        seen = true;
        try
        {
            if (File.Exists(SeenPath)) return;
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(SeenPath)));
            File.WriteAllText(SeenPath, DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));
        }
        catch (Exception e) { Logger.Warn($"チュートリアルを見た印を書けません: {e.Message}", nameof(SettingsTour)); }
    }

    /// <summary>設定画面を開いた時: 板の上の「使い方」ボタンと、説明の窓の置き場を作る</summary>
    public static void Create(Transform buttonParent, Vector3 buttonPos, Transform menu, int layer)
    {
        Forget();
        var b = Widget.Node("Tohl_TourButton", buttonParent, layer);
        b.transform.localPosition = buttonPos;
        b.AddComponent<UnityEngine.Rendering.SortingGroup>().sortingOrder = 20;
        _button = new UiScreen(b.transform) { MaxWidth = BtnW, BaseOrder = 1 };
        _button.Set(new Button(new Label("? " + Translator.GetString("SettingsTour.Button"), Font)
        {
            Bold = true, Width = BtnW - 0.16f, NoWrap = true, MinFontSize = 0.8f, TextAlign = TextAlignmentOptions.Center, Color = Accent,
        }, () => { if (Running) Stop(); else Start(); })
        {
            Size = new Vector2(BtnW, BtnH),
            Padding = new Vector2(0.08f, 0.02f),
            Color = Accent,
            Fill = Fill,
        });

        var p = Widget.Node("Tohl_TourPanel", menu, layer);
        p.transform.localPosition = new Vector3(PanelX, PanelBottom, -45f);
        p.AddComponent<UnityEngine.Rendering.SortingGroup>().sortingOrder = 33;
        _panel = new UiScreen(p.transform) { MaxWidth = PanelW + 0.4f, BaseOrder = 1 };
        _step = -1;
        _openedAt = Time.unscaledTime;
    }

    public static void Forget()
    {
        _button?.Clear();
        _panel?.Clear();
        if (_button != null && _button.Alive) UnityEngine.Object.Destroy(_button.Root.gameObject);
        if (_panel != null && _panel.Alive) UnityEngine.Object.Destroy(_panel.Root.gameObject);
        _button = _panel = null;
        _step = -1;
    }

    /// <summary>/tutorial: 設定画面が開いていれば今出し、無ければ次に開いた時に出す</summary>
    public static void Command(ChatCommandContext c)
    {
        if (_panel != null && _panel.Alive) { Start(); return; }
        _requested = true;
        TownOfHostL.Modules.HostNote.Post(Translator.GetString("SettingsTour.OpenMenu"));
    }

    // 設定画面が開いている間、毎フレーム。初めて開いた時と /tutorial の後は、頁ができるのを少し待ってから出す
    public static void Tick()
    {
        if (_panel == null || !_panel.Alive) return;
        if (Running)
        {
            // 役職の一覧の窓・チャット・ESC の窓が開いている間は隠す (窓はそれらより手前に描かれるので)
            var go = _panel.Root.gameObject;
            var hud = HudManager.InstanceExists ? HudManager.Instance : null;
            bool covered = hud && (hud.Chat && hud.Chat.IsOpenOrOpening || hud.GameMenu && hud.GameMenu.IsOpen);
            bool show = !RolePickMenu.IsOpen && !covered;
            if (go.activeSelf != show) go.SetActive(show);
            return;
        }
        if (Time.unscaledTime - _openedAt < 0.5f) return;
        if (_requested || !Seen)
        {
            _requested = false;
            Start();
        }
    }

    public static void Start()
    {
        if (_panel == null || !_panel.Alive) return;
        MarkSeen();
        _step = -1;
        Go(0, 1);
    }

    public static void Stop()
    {
        _step = -1;
        _panel?.Clear();
        if (_panel != null && _panel.Alive) _panel.Root.gameObject.SetActive(true);
    }

    // index の手順へ (その頁が今のモードに無ければ dir の向きへ飛ばす)
    private static void Go(int index, int dir)
    {
        while (index >= 0 && index < Steps.Length)
        {
            int tab = Steps[index].tab();
            if (tab < 0 || GameSettingMenuPatch.HasTab(tab)) break;
            index += dir;
        }
        if (index < 0 || index >= Steps.Length) { Stop(); return; }
        _step = index;
        int target = Steps[index].tab();
        if (target >= 0 && ModGameOptionsMenu.TabIndex != target) GameSettingMenuPatch.OpenTab(target);
        Build();
    }

    private static int Shown(out int pos)
    {
        // 手順の数と今の番号 (今のモードに無い頁の手順は数えない)
        int count = 0;
        pos = 0;
        for (int i = 0; i < Steps.Length; i++)
        {
            int tab = Steps[i].tab();
            if (tab >= 0 && !GameSettingMenuPatch.HasTab(tab)) continue;
            count++;
            if (i <= _step) pos = count;
        }
        return count;
    }

    private static void Build()
    {
        if (_panel == null || !_panel.Alive || !Running) return;
        string key = Steps[_step].key;
        int count = Shown(out int pos);
        bool last = _step == Steps.Length - 1 || pos >= count;
        float inner = PanelW - 0.3f;

        var head = new Stack(true,
            new Label($"<b>{Translator.GetString("SettingsTour.Title")}</b>  ·  " + Translator.GetString($"SettingsTour.{key}.Title"), 1.5f)
            {
                Color = Accent, Width = inner - 0.8f, NoWrap = true, MinFontSize = 1f,
            },
            new Label($"{pos} / {count}", 1.2f) { Color = Sub, Width = 0.75f, TextAlign = TextAlignmentOptions.Right })
        { Gap = 0.05f, Width = inner };

        var body = new Label(Translator.GetString($"SettingsTour.{key}.Body"), Font) { Color = Ink, Width = inner };

        var nav = new Stack(true,
            NavButton(Translator.GetString("SettingsTour.Close"), Stop, Line),
            new Spacer(inner - NavW * 3f - 0.32f, NavH),
            NavButton("◀ " + Translator.GetString("SettingsTour.Back"), () => { if (pos > 1) Go(_step - 1, -1); }, pos > 1 ? Line : new Color(0.25f, 0.25f, 0.28f, 1f)),
            last
                ? NavButton(Translator.GetString("SettingsTour.Finish"), Stop, Green)
                : NavButton(Translator.GetString("SettingsTour.Next") + " ▶", () => Go(_step + 1, 1), Accent))
        { Gap = 0.1f, Width = inner };

        _panel.Set(new Box(new Stack(false, head, body, nav) { Gap = 0.12f, Width = inner })
        {
            Padding = new Vector2(0.15f, 0.14f), Color = Accent, Fill = PanelFill,
        });
        // 窓の下の縁を決まった高さに揃える (文の長さで窓の高さが変わる)
        var lp = _panel.Root.localPosition;
        _panel.Root.localPosition = new Vector3(PanelX, PanelBottom + _panel.LastSize.y / 2f, lp.z);
        BringToFront();
    }

    private static Button NavButton(string text, Action onClick, Color color)
        => new(new Label(text, 1.2f) { Bold = true, Width = NavW - 0.16f, NoWrap = true, MinFontSize = 0.8f, TextAlign = TextAlignmentOptions.Center, Color = Ink }, onClick)
        {
            Size = new Vector2(NavW, NavH),
            Padding = new Vector2(0.08f, 0.02f),
            Color = color,
            Fill = Fill,
        };

    // 後ろの頁の行 (スクロール欄の中は手前へずらしてある) より手前に置く。押す所は z の小さい物が勝つ (RolePickMenu と同じ)
    private static void BringToFront()
    {
        var root = _panel.Root.parent;
        if (!root) return;
        float minZ = float.MaxValue;
        foreach (var c in root.GetComponentsInChildren<Collider2D>(false))
        {
            if (!c || c.transform.IsChildOf(_panel.Root)) continue;
            minZ = Mathf.Min(minZ, c.transform.position.z);
        }
        if (minZ == float.MaxValue) return;
        var pp = _panel.Root.position;
        _panel.Root.position = new Vector3(pp.x, pp.y, Mathf.Min(pp.z, minZ - 3f));
    }
}
