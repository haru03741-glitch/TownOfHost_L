using System;
using System.Collections.Generic;
using System.Linq;
using TMPro;
using UnityEngine;
using TownOfHostL.Modules.Recording;
using Object = UnityEngine.Object;

namespace TownOfHostL.SettingsUI;

internal static class RecorderPage
{
    private const float W = 7.6f, Pad = 0.2f, Inner = W - Pad * 2f, NameW = 1.35f, RowH = 0.36f, MeterW = 1.2f;
    private static readonly Color SubText = new(0.78f, 0.8f, 0.86f, 1f), Dim = new(0.42f, 0.42f, 0.45f, 1f), Warn = new(1f, 0.82f, 0.2f, 1f);
    private static readonly Color Green = new(0.45f, 0.9f, 0.55f), Blue = new(0.4f, 0.75f, 1f), Red = new(1f, 0.45f, 0.45f);
    private static readonly SoundKind[] Kinds = { SoundKind.Game, SoundKind.Mic, SoundKind.Pc };

    private static UiScreen _shade, _panel;
    private static Transform _parent;
    private static List<AudioDevice> _mics = new();
    private static readonly Meter[] Meters = new Meter[3];
    private static readonly Label[] States = new Label[3];
    private static bool _save;
    private static float _nextState;

    public static bool IsOpen => _panel != null;

    public static void Open()
    {
        Close();
        var menu = Object.FindObjectOfType<OptionsMenuBehaviour>();
        if (!menu || !UiAssets.Box) return;
        _parent = menu.transform;
        float z = _parent.position.z;
        foreach (var c in _parent.GetComponentsInChildren<Collider2D>(false)) if (c) z = Mathf.Min(z, c.transform.position.z);
        _shade = Layer("Tohl_RecorderShade", z - 62f, 600, 20f);
        _panel = Layer("Tohl_RecorderPage", z - 63f, 601, W + 0.5f);
        var back = new Button(new Spacer(20f, 12f), Close) { Size = new Vector2(20f, 12f), Padding = Vector2.zero, Color = Color.clear, Hollow = true };
        back.OnHover = () => { if (back.BackRenderer) back.BackRenderer.color = Color.clear; };
        _shade.Set(back);
        _mics = ScreenRecorder.Mics();
        ScreenRecorder.Preview(true);
        Show();
    }

    private static UiScreen Layer(string name, float z, int order, float width)
    {
        var node = Widget.Node(name, _parent, _parent.gameObject.layer);
        node.transform.localPosition = Vector3.zero;
        var p = node.transform.position;
        node.transform.position = new Vector3(p.x, p.y, z);
        node.AddComponent<UnityEngine.Rendering.SortingGroup>().sortingOrder = order;
        return new UiScreen(node.transform) { MaxWidth = width, BaseOrder = 1 };
    }

    public static void Close()
    {
        if (_panel == null) return;
        SaveVolumes();
        ScreenRecorder.Preview(false);
        foreach (var s in new[] { _shade, _panel })
        {
            s.Clear();
            if (s.Alive) Object.Destroy(s.Root.gameObject);
        }
        _shade = _panel = null;
        _parent = null;
    }

    public static void Tick()
    {
        if (_panel == null) return;
        if (!_panel.Alive || !_parent || !_parent.gameObject.activeInHierarchy) { Close(); return; }
        if (_save && !Input.GetMouseButton(0)) SaveVolumes();
        for (int i = 0; i < Kinds.Length; i++) Meters[i]?.Push(ScreenRecorder.Level(Kinds[i]));
        if (Time.unscaledTime < _nextState) return;
        _nextState = Time.unscaledTime + 0.5f;
        for (int i = 0; i < Kinds.Length; i++)
        {
            if (States[i] == null) continue;
            var (text, bad) = StateOf(Kinds[i]);
            States[i].SetText(text);
            if (States[i].Built) States[i].Built.color = bad ? Warn : SubText;
        }
    }

    private static (string, bool) StateOf(SoundKind k)
    {
        if (!ScreenRecorder.Sound(k).On) return (Tr("RecSet.StateOff"), false);
        if (k == SoundKind.Game && ScreenRecorder.GameInPc) return (Tr("RecSet.StateWhole"), false);
        return ScreenRecorder.SoundOpen(k) ? (Tr("RecSet.StateOn"), false) : (Tr("RecSet.StateBad"), true);
    }

    private static void SaveVolumes()
    {
        if (!_save) return;
        _save = false;
        ScreenRecorder.SaveSound();
    }

    private static void Show()
    {
        if (_panel == null) return;
        var page = new Stack(false) { Gap = 0.09f, Width = Inner, Align = Align.Start };
        page.Add(new Stack(true, new Label(Tr("RecSet.Title"), 2.2f) { Bold = true, NoWrap = true, Width = Inner - 1.3f }, Btn(Tr("Close"), 1.2f, Dim, Close, false)) { Gap = 0.1f });
        page.Add(Head("RecSet.Picture"));
        page.Add(Choices("RecSet.Size", ScreenRecorder.Heights.Select(h => h == 0 ? Tr("RecSet.SizeSame") : h + "p").ToArray(), Array.IndexOf(ScreenRecorder.Heights, ScreenRecorder.HeightNow), i => ScreenRecorder.SetPicture(height: ScreenRecorder.Heights[i])));
        page.Add(Choices("RecSet.Fps", ScreenRecorder.Rates.Select(f => f + " fps").ToArray(), Array.IndexOf(ScreenRecorder.Rates, ScreenRecorder.FpsNow), i => ScreenRecorder.SetPicture(fps: ScreenRecorder.Rates[i])));
        page.Add(Choices("RecSet.Clean", Enumerable.Range(0, 4).Select(i => Tr("RecSet.Clean" + i)).ToArray(), ScreenRecorder.LevelNow, i => ScreenRecorder.SetPicture(level: i)));
        var (pw, ph, bits) = ScreenRecorder.Plan();
        page.Add(new Label(string.Format(Tr("RecSet.Plan"), pw, ph, ScreenRecorder.FpsNow, Mathf.RoundToInt(bits / 1e6f), Mathf.RoundToInt((bits + 192000) * 60f / 8e6f)), 1.2f) { Color = Blue, Width = Inner, NoWrap = true, MinFontSize = 0.7f });
        page.Add(new Label(Tr(ScreenRecorder.Recording ? "RecSet.LaterRec" : ScreenRecorder.WaitsForMatch ? "RecSet.LaterReplay" : "RecSet.SizeHint"), 1.1f) { Color = SubText, Width = Inner, NoWrap = true, MinFontSize = 0.7f });
        page.Add(Head("RecSet.Sound"));
        for (int i = 0; i < Kinds.Length; i++) page.Add(SoundRow(i));
        page.Add(MicRow());
        page.Add(new Label(Tr("RecSet.SoundHint"), 1.1f) { Color = SubText, Width = Inner, MaxLines = 2, MinFontSize = 0.7f });
        float bw = (Inner - 0.2f) / 3f;
        page.Add(new Stack(true,
            Btn(Tr(ScreenRecorder.Recording ? "RecSet.Stop" : "RecSet.Start"), bw, ScreenRecorder.Recording ? Red : Green, ScreenRecorder.Toggle),
            Btn(Tr(ScreenRecorder.ReplayOn.Value ? "RecSet.ReplayOn" : "RecSet.ReplayOff"), bw, ScreenRecorder.ReplayOn.Value ? Green : Dim, () =>
            {
                ScreenRecorder.ReplayOn.Value = !ScreenRecorder.ReplayOn.Value;
                ScreenRecorder.OnReplayToggled();
            }),
            Btn(Tr("OpenRecordFolder"), bw, Blue, ScreenRecorder.OpenFolder)) { Gap = 0.1f });
        _nextState = 0f;
        _panel.Set(new Box(page) { Padding = new Vector2(Pad, Pad * 0.8f), Color = new Color(0.45f, 0.48f, 0.54f), Fill = new Color(0.08f, 0.085f, 0.1f, 0.99f) });
    }

    private static Widget Head(string key) => new Label(Tr(key), 1.55f) { Bold = true, Color = Blue, Width = Inner, NoWrap = true };

    private static Widget Choices(string key, string[] names, int now, Action<int> pick)
    {
        const float gap = 0.08f;
        float w = (Inner - NameW - gap * names.Length) / names.Length;
        var row = new Stack(true, new Label(Tr(key), 1.3f) { Width = NameW, NoWrap = true, MinFontSize = 0.7f }) { Gap = gap };
        for (int i = 0; i < names.Length; i++)
        {
            int n = i;
            row.Add(Btn(names[i], w, i == now ? Green : Dim, () => pick(n)));
        }
        return row;
    }

    private static Widget SoundRow(int i)
    {
        var kind = Kinds[i];
        var s = ScreenRecorder.Sound(kind);
        var number = new Label(Mathf.RoundToInt(s.Volume * 100f) + "%", 1.2f) { Width = 0.55f, NoWrap = true };
        Meters[i] = new Meter(MeterW);
        States[i] = new Label("", 1.05f) { Color = SubText, Width = 1.15f, NoWrap = true, MinFontSize = 0.6f };
        return new Stack(true,
            new Label(Tr("RecSet." + kind), 1.3f) { Width = NameW, NoWrap = true, MinFontSize = 0.7f },
            Btn(s.On ? "ON" : "OFF", 0.7f, s.On ? Green : Dim, () => ScreenRecorder.SetSound(kind, !s.On)),
            new Slider(1.75f, s.Volume / 2f, v =>
            {
                float vol = Mathf.Round(v * 40f) / 20f;
                if (Mathf.Abs(vol - s.Volume) > 0.001f)
                {
                    s.Volume = vol;
                    _save = true;
                    number.SetText(Mathf.RoundToInt(vol * 100f) + "%");
                }
                return vol / 2f;
            }) { Color = s.On ? Green : Dim }, number, Meters[i], States[i]) { Gap = 0.1f };
    }

    private static Widget MicRow()
    {
        string id = ScreenRecorder.Sound(SoundKind.Mic).Device;
        int now = _mics.FindIndex(m => m.Id == id);
        string name = id.Length == 0 ? Tr("RecSet.MicDefault") : now < 0 ? Tr("RecSet.MicGone") : _mics[now].Name;
        void Move(int by)
        {
            int n = _mics.Count + 1, at = ((id.Length == 0 ? 0 : now + 1) + by + n) % n;
            ScreenRecorder.SetMic(at == 0 ? "" : _mics[at - 1].Id);
        }
        return new Stack(true,
            new Label(Tr("RecSet.MicPick"), 1.3f) { Width = NameW, NoWrap = true, MinFontSize = 0.7f },
            Btn("<", 0.45f, Blue, () => Move(-1)),
            new Label(name, 1.2f) { Plain = true, Width = Inner - NameW - 1.2f, NoWrap = true, MinFontSize = 0.6f, TextAlign = TextAlignmentOptions.Center },
            Btn(">", 0.45f, Blue, () => Move(1))) { Gap = 0.1f };
    }

    private static Button Btn(string text, float w, Color c, Action act, bool redraw = true) =>
        new(new Label(text, 1.25f) { Bold = true, NoWrap = true, Width = w - 0.1f, MinFontSize = 0.65f, TextAlign = TextAlignmentOptions.Center }, () =>
        {
            try { act(); }
            catch (Exception e) { Logger.Exception(e, "RecorderPage"); }
            if (redraw) Show();
        })
        { Size = new Vector2(w, RowH), Padding = new Vector2(0.05f, 0.02f), Color = c, Fill = Color.Lerp(Color.black, c, c == Dim ? 0.15f : 0.3f) };

    private static string Tr(string key) => Translator.GetString(key);

    private sealed class Meter : Widget
    {
        private const float H = 0.12f;
        private readonly float _width;
        private SpriteRenderer _fill;
        private float _shown;

        public Meter(float width) { _width = width; }

        public override GameObject Build(Transform parent, BuildCtx ctx, float maxWidth, out Vector2 size)
        {
            var go = Node("Meter", parent, ctx.Layer);
            size = new Vector2(_width, H);
            var back = Bar(go.transform, UiScreen.BackName, ctx.Layer, new Color(0.2f, 0.22f, 0.3f));
            back.size = size;
            _fill = Bar(go.transform, UiScreen.FillName, ctx.Layer, Green);
            _shown = 0f;
            Draw();
            return go;
        }

        private static SpriteRenderer Bar(Transform parent, string name, int layer, Color color)
        {
            var sr = Node(name, parent, layer).AddComponent<SpriteRenderer>();
            sr.sprite = MenuArt.Round(H / 2f);
            sr.drawMode = SpriteDrawMode.Sliced;
            sr.color = color;
            return sr;
        }

        public void Push(float peak)
        {
            if (!_fill) return;
            float v = peak <= 0.001f ? 0f : Mathf.Clamp01(1f + 20f * Mathf.Log10(peak) / 60f);
            _shown = Mathf.Max(v, _shown - Time.unscaledDeltaTime * 1.2f);
            Draw();
        }

        private void Draw()
        {
            float w = Mathf.Max(0f, _width * _shown);
            _fill.enabled = w > H;
            if (!_fill.enabled) return;
            _fill.size = new Vector2(w, H);
            _fill.color = _shown > 0.97f ? Red : _shown > 0.85f ? Warn : Green;
            _fill.transform.localPosition = new Vector3((w - _width) / 2f, 0f, 0f);
        }
    }
}
