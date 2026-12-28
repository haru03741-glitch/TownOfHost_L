// Based on https://github.com/haru03741-glitch/More-Roles-Plus src/UI/TextField.cs (GPL-3.0)
using System;
using System.Collections.Generic;
using System.Text;
using HarmonyLib;
using TMPro;
using UnityEngine;
using TownOfHostL.Modules;
using UnityEngine.Events;

namespace TownOfHostL.SettingsUI;

internal sealed class TextField : Widget
{
    public string Value = "";
    public string Hint = "";
    public int MaxLength = 200;
    public bool Multiline;
    public Vector2 Size;
    public float FontSize = 1.4f;
    public Action<string> OnChange;
    public Action OnSubmit;
    public Action OnBlur;
    public Action OnCancel;
    public bool Selected;

    private static readonly Color Field = new(0.07f, 0.075f, 0.095f, 1f), Edge = new(0.24f, 0.26f, 0.32f, 1f), EdgeFocus = new(0f, 0.9f, 0.46f, 1f);
    private const float Pad = 0.12f;

    private readonly TextEdit _edit = new();
    private int _from;
    private string _drawn;
    private readonly List<(int shown, int value)> _map = new();

    private static TextField _focused;
    private static bool _clickedField;
    private TextMeshPro _text;
    private SpriteRenderer _edge;
    private GameObject _root;

    public static bool Typing => _focused != null && _focused._root;
    public static TextField Focused => _focused;

    public TextField(Vector2 size, string value = "", string hint = "")
    {
        Size = size;
        Value = value ?? "";
        Hint = hint ?? "";
    }

    public override GameObject Build(Transform parent, BuildCtx ctx, float maxWidth, out Vector2 size)
    {
        var go = Node("TextField", parent, ctx.Layer);
        _root = go;
        size = Size;
        float r = Math.Min(0.12f, Size.y / 2f);
        var edge = Node(UiScreen.BackName, go.transform, ctx.Layer).AddComponent<SpriteRenderer>();
        edge.sprite = MenuArt.Round(r);
        edge.drawMode = SpriteDrawMode.Sliced;
        edge.size = Size;
        edge.color = Looks.Line(Edge);
        _edge = edge;
        var fill = Node(UiScreen.FillName, edge.transform, ctx.Layer).AddComponent<SpriteRenderer>();
        fill.transform.localPosition = new Vector3(0f, 0f, -0.01f);
        fill.sprite = MenuArt.Round(Math.Max(r - 0.03f, 0.01f));
        fill.drawMode = SpriteDrawMode.Sliced;
        fill.size = new Vector2(Size.x - 0.06f, Size.y - 0.06f);
        fill.color = Looks.Fill(Field);

        var proto = UiAssets.TextProto;
        if (proto)
        {
            var t = UnityEngine.Object.Instantiate(proto, go.transform);
            t.name = "Text";
            t.gameObject.layer = ctx.Layer;
            t.gameObject.SetActive(true);
            t.transform.localPosition = new Vector3(0f, 0f, -0.02f);
            t.transform.localScale = Vector3.one;
            var rt = t.rectTransform;
            rt.pivot = new Vector2(0.5f, 0.5f);
            rt.anchorMin = rt.anchorMax = new Vector2(0.5f, 0.5f);
            rt.sizeDelta = new Vector2(Size.x - Pad * 2f, Size.y - Pad * 1.2f);
            t.enableAutoSizing = false;
            t.margin = Vector4.zero;
            t.fontSize = FontSize;
            t.fontStyle = FontStyles.Normal;
            t.richText = true;
            t.enableWordWrapping = Multiline;
            t.alignment = Multiline ? TextAlignmentOptions.TopLeft : TextAlignmentOptions.Left;
            _text = t;
        }

        var col = go.AddComponent<BoxCollider2D>();
        col.size = Size;
        var pb = go.AddComponent<PassiveButton>();
        pb.OnClick = new UnityEngine.UI.Button.ButtonClickedEvent();
        pb.OnMouseOver = new UnityEvent();
        pb.OnMouseOut = new UnityEvent();
        if (ctx.ClickMask) pb.ClickMask = ctx.ClickMask;
        pb.OnClick.AddListener(UiActions.Take(Focus, ctx.Slots));
        Refresh();
        return go;
    }

    public void Focus()
    {
        _clickedField = true;
        if (_focused == this)
        {
            if (!Platform.TextInput.CarriesEditKeys) PlaceAtMouse(Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift));
            return;
        }
        var old = _focused;
        _focused = this;
        old?.Refresh();
        old?.OnBlur?.Invoke();
        Platform.TextInput.Begin(Selected ? "" : Value, Multiline);
        Input.imeCompositionMode = IMECompositionMode.On;
        _edit.MaxLength = MaxLength;
        _edit.Multiline = Multiline;
        if (!Selected && !Platform.TextInput.CarriesEditKeys && Value.Length > 0)
        {
            _edit.Reset(Value);
            PlaceAtMouse(false);
        }
        else _edit.Reset(Value, Selected);
        Selected = false;
        Refresh();
    }

    internal TextEdit Edit => _edit;

    internal void Edited()
    {
        Value = _edit.Text;
        OnChange?.Invoke(Value);
        Refresh();
    }

    private void PlaceAtMouse(bool extend)
    {
        var cam = Camera.main;
        if (!cam || !_text) return;
        if (IndexAt(cam.ScreenToWorldPoint(Input.mousePosition)) is { } at) _edit.Place(at, extend);
        _drawn = null;
        Refresh();
    }

    internal int? IndexAt(Vector3 world)
    {
        if (_map.Count == 0) return null;
        try
        {
            _text.ForceMeshUpdate();
            var at = _text.transform.InverseTransformPoint(world);
            var info = _text.textInfo;
            int best = -1;
            float bestLine = float.MaxValue, bestX = float.MaxValue;
            bool right = false;
            int m = 0;
            for (int i = 0; i < info.characterCount; i++)
            {
                var c = info.characterInfo[i];
                while (m < _map.Count && _map[m].shown < c.index) m++;
                if (m >= _map.Count) break;
                if (_map[m].shown != c.index) continue;
                var line = info.lineInfo[c.lineNumber];
                float dy = at.y > line.ascender ? at.y - line.ascender : at.y < line.descender ? line.descender - at.y : 0f;
                float mid = (c.origin + c.xAdvance) / 2f, dx = Math.Abs(at.x - mid);
                if (dy > bestLine + 0.001f || Math.Abs(dy - bestLine) <= 0.001f && dx >= bestX) continue;
                bestLine = dy;
                bestX = dx;
                best = _map[m].value;
                right = at.x > mid && Value[best] != '\n';
            }
            return best < 0 ? null : best + (right ? 1 : 0);
        }
        catch (Exception e)
        {
            Logger.Warn($"押した字の場所が分かりません: {e.Message}", "TextField");
            return null;
        }
    }

    public static int CancelledFrame { get; private set; } = -1;

    public static void Blur()
    {
        var old = _focused;
        _focused = null;
        if (old != null) Platform.TextInput.End();
        Input.imeCompositionMode = IMECompositionMode.Auto;
        old?.Refresh();
        old?.OnBlur?.Invoke();
    }

    public void Set(string v)
    {
        Value = Clip(v ?? "");
        _edit.Sync(Value);
        _drawn = null;
        Refresh();
        OnChange?.Invoke(Value);
    }

    private string Clip(string v)
    {
        if (!Multiline) v = v.Replace("\r", "").Replace("\n", " ");
        else v = v.Replace("\r\n", "\n").Replace('\r', '\n');
        return v.Length > MaxLength ? v.Substring(0, MaxLength) : v;
    }

    private static string Escape(string s) => s.Replace("<", "<​");

    private void Refresh()
    {
        if (!_text) return;
        bool focused = _focused == this;
        if (_edge) _edge.color = focused ? EdgeFocus : Looks.Line(Edge);
        string comp = focused ? Input.compositionString ?? "" : "";
        if (Value.Length == 0 && comp.Length == 0 && !focused)
        {
            _text.text = $"<color=#7E8592>{Escape(Hint)}</color>";
            _drawn = null;
            _map.Clear();
            return;
        }
        bool caret = focused && (int)(Time.realtimeSinceStartup * 2f) % 2 == 0;
        string mark = !focused ? "" : caret ? "<color=#00E676>|</color>" : "<alpha=#00>|<alpha=#FF>";
        string state = $"{focused}\n{_edit.Caret}\n{_edit.Mark}\n{comp}\n{mark}\n{Value}";
        if (state == _drawn) return;
        _drawn = state;
        string tail = (comp.Length > 0 ? $"<u><color=#FFE082>{Escape(comp)}</color></u>" : "") + mark;
        float w = Size.x - Pad * 2f, h = Size.y - Pad * 1.2f;
        int at = focused ? Math.Min(_edit.Caret, Value.Length) : 0;
        bool Fits(int from, int to) => !Overflow(Compose(from, at, to, tail, false), w, h);
        if (Fits(0, Value.Length)) { _from = 0; Show(0, at, Value.Length, tail); return; }
        if (!focused) { Show(0, 0, Last(0, 0, Value.Length, Fits), tail); return; }
        if (Multiline)
        {
            _from = 0;
            while (_from < at && !Fits(_from, at))
            {
                int line = Value.IndexOf('\n', _from, at - _from);
                _from = line >= 0 ? line + 1 : Math.Min(_from + 20, at);
            }
        }
        else
        {
            if (_from >= at) _from = Math.Max(0, at - 4);
            _from = First(_from, at, i => Fits(i, at));
            if (Fits(_from, Value.Length)) _from = First(0, _from, i => Fits(i, Value.Length));
        }
        Show(_from, at, Last(_from, at, Value.Length, Fits), tail);
    }

    private static int First(int low, int high, Func<int, bool> fits)
    {
        while (low < high)
        {
            int mid = (low + high) / 2;
            if (fits(mid)) high = mid;
            else low = mid + 1;
        }
        return low;
    }

    private static int Last(int from, int low, int high, Func<int, int, bool> fits)
    {
        while (low < high)
        {
            int mid = (low + high + 1) / 2;
            if (fits(from, mid)) low = mid;
            else high = mid - 1;
        }
        return low;
    }

    private void Show(int from, int at, int to, string tail) => _text.text = Compose(from, at, to, tail, true);

    private string Compose(int from, int at, int to, string tail, bool map)
    {
        bool focused = tail.Length > 0, range = focused && _edit.HasRange;
        int selFrom = range ? _edit.From : -1, selTo = range ? _edit.To : -1;
        if (map) _map.Clear();
        var sb = new StringBuilder();
        if (from > 0) sb.Append('…');
        for (int i = from; i <= to; i++)
        {
            if (i == selTo) sb.Append("</mark>");
            if (i == at && focused) sb.Append(tail);
            if (range && (i == selFrom || i == from && from > selFrom && from < selTo)) sb.Append("<mark=#00E67666>");
            if (i == to) break;
            if (map) _map.Add((sb.Length, i));
            sb.Append(Value[i]);
            if (Value[i] == '<') sb.Append('\u200B');
        }
        if (range && to < selTo) sb.Append("</mark>");
        if (to < Value.Length) sb.Append('…');
        return sb.ToString();
    }

    private bool Overflow(string s, float w, float h)
    {
        if (!Multiline) return _text.GetPreferredValues(s).x > w;
        return _text.GetPreferredValues(s, w, 0f).y > h;
    }

    public static void Tick()
    {
        var f = _focused;
        if (f == null) { _clickedField = false; return; }
        if (!f._root || !f._root.activeInHierarchy) { Blur(); return; }
        if (Input.GetMouseButtonUp(0))
        {
            if (!_clickedField) { Blur(); return; }
        }
        if (Input.GetMouseButtonDown(0)) _clickedField = false;

        if (f.OnCancel != null && Input.GetKeyDown(KeyCode.Escape)) { CancelledFrame = Time.frameCount; f.OnCancel(); return; }
        f._edit.Sync(f.Value);
        if (f._edit.Frame(f.Multiline, out bool submit))
        {
            f.Value = f._edit.Text;
            f.OnChange?.Invoke(f.Value);
        }
        f.Refresh();
        if (submit) f.OnSubmit?.Invoke();
    }

    [HarmonyPatch(typeof(KeyboardJoystick), nameof(KeyboardJoystick.Update))]
    [TownOfHostL.Core.Modes.PatchBundle(TownOfHostL.Core.Modes.PatchBundles.Settings)]
    private static class MovePatch
    {
        public static bool Prefix() => !Typing;
    }
}
