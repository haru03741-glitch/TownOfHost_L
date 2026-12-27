using System;
using UnityEngine;

namespace TownOfHostL.SettingsUI;

public sealed class TextEdit
{
    private const float FirstRepeat = 0.4f, NextRepeat = 0.035f;

    public string Text { get; private set; } = "";
    public int Caret { get; private set; }
    public int Mark { get; private set; }
    public int MaxLength = 200;
    public bool Multiline;

    private KeyCode _held = KeyCode.None;
    private float _nextAt;
    private bool _wasComposing;

    public bool HasRange => Mark != Caret;
    public int From => Math.Min(Mark, Caret);
    public int To => Math.Max(Mark, Caret);

    public void Reset(string text, bool selectAll = false)
    {
        Text = text ?? "";
        Caret = Text.Length;
        Mark = selectAll ? 0 : Caret;
    }

    public void Sync(string text)
    {
        if (text == Text) return;
        Text = text ?? "";
        Caret = Math.Min(Caret, Text.Length);
        Mark = Caret;
    }

    public void Place(int at, bool extend = false)
    {
        Caret = Math.Clamp(at, 0, Text.Length);
        if (Caret > 0 && Caret < Text.Length && char.IsLowSurrogate(Text[Caret])) Caret--;
        if (!extend) Mark = Caret;
    }

    public void SelectAll()
    {
        Mark = 0;
        Caret = Text.Length;
    }

    private bool RemoveRange()
    {
        if (!HasRange) return false;
        int from = From;
        Text = Text.Remove(from, To - from);
        Caret = Mark = from;
        return true;
    }

    public bool Insert(string s)
    {
        s = s.Replace("\r\n", "\n").Replace('\r', '\n').Replace('\t', ' ');
        if (!Multiline) s = s.Replace("\n", " ");
        bool changed = RemoveRange();
        int room = MaxLength - Text.Length;
        if (s.Length > room) s = s[..Math.Max(room, 0)];
        if (s.Length > 0 && char.IsHighSurrogate(s[^1])) s = s[..^1];
        if (s.Length == 0) return changed;
        Text = Text.Insert(Caret, s);
        Caret = Mark = Caret + s.Length;
        return true;
    }

    public bool Backspace(bool word = false)
    {
        if (RemoveRange()) return true;
        int to = Step(Caret, -1, word);
        if (to == Caret) return false;
        Text = Text.Remove(to, Caret - to);
        Caret = Mark = to;
        return true;
    }

    public bool Delete(bool word = false)
    {
        if (RemoveRange()) return true;
        int to = Step(Caret, 1, word);
        if (to == Caret) return false;
        Text = Text.Remove(Caret, to - Caret);
        return true;
    }

    public void Move(int dir, bool extend = false, bool word = false)
    {
        if (HasRange && !extend) Place(dir < 0 ? From : To);
        else Place(Step(Caret, dir, word), extend);
    }

    public void MoveLine(int dir, bool extend = false)
    {
        int start = LineStart(Caret), column = Caret - start;
        if (dir < 0)
        {
            if (start == 0) { Place(0, extend); return; }
            int above = LineStart(start - 1);
            Place(Math.Min(above + column, start - 1), extend);
            return;
        }
        int end = LineEnd(Caret);
        if (end == Text.Length) { Place(end, extend); return; }
        Place(Math.Min(end + 1 + column, LineEnd(end + 1)), extend);
    }

    public int LineStart(int at) => at <= 0 ? 0 : Text.LastIndexOf('\n', at - 1) + 1;
    public int LineEnd(int at) => Text.IndexOf('\n', at) is var i && i < 0 ? Text.Length : i;

    private int Step(int at, int dir, bool word)
    {
        int to = Math.Clamp(at + dir, 0, Text.Length);
        if (to > 0 && to < Text.Length && char.IsLowSurrogate(Text[to])) to += dir;
        if (!word) return to;
        while (to > 0 && to < Text.Length && Kind(Text[to - 1]) == Kind(Text[to])) to += dir;
        return to;
    }

    private static int Kind(char c) => char.IsWhiteSpace(c) ? 0 : c < 0x80 ? char.IsLetterOrDigit(c) ? 1 : 2 : c is >= 'ぁ' and <= 'ん' ? 3 : c is >= 'ァ' and <= 'ー' ? 4 : 5;

    private bool Pressed(KeyCode key)
    {
        if (Input.GetKeyDown(key))
        {
            _held = key;
            _nextAt = Time.realtimeSinceStartup + FirstRepeat;
            return true;
        }
        if (_held != key) return false;
        if (!Input.GetKey(key)) { _held = KeyCode.None; return false; }
        if (Time.realtimeSinceStartup < _nextAt) return false;
        _nextAt = Time.realtimeSinceStartup + NextRepeat;
        return true;
    }

    public bool Frame(bool arrowLines, out bool submit)
    {
        submit = false;
        bool changed = false;
        bool ctrl = Input.GetKey(KeyCode.LeftControl) || Input.GetKey(KeyCode.RightControl);
        bool shift = Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift);
        bool composing = !string.IsNullOrEmpty(Input.compositionString);
        if (composing && HasRange) changed |= RemoveRange();
        if (ctrl && !composing)
        {
            if (Input.GetKeyDown(KeyCode.A)) SelectAll();
            else if (Input.GetKeyDown(KeyCode.C) && HasRange) GUIUtility.systemCopyBuffer = Text[From..To];
            else if (Input.GetKeyDown(KeyCode.X) && HasRange)
            {
                GUIUtility.systemCopyBuffer = Text[From..To];
                changed |= RemoveRange();
            }
            else if (Input.GetKeyDown(KeyCode.V)) return Insert(GUIUtility.systemCopyBuffer ?? "") || changed;
        }
        var typed = Platform.TextInput.Frame;
        if (Platform.TextInput.CarriesEditKeys && typed.Length > 0 && !HasRange) Place(Text.Length);
        foreach (char c in typed)
        {
            if (c is '\b' or '\u007f') changed |= Backspace(ctrl || c == '\u007f');
            else if (c is '\n' or '\r')
            {
                if (_wasComposing) continue;
                if (Multiline && !ctrl) changed |= Insert("\n");
                else submit = true;
            }
            else if (!char.IsControl(c)) changed |= Insert(c.ToString());
        }
        if (!composing && !_wasComposing)
        {
            if (Pressed(KeyCode.LeftArrow)) Move(-1, shift, ctrl);
            if (Pressed(KeyCode.RightArrow)) Move(1, shift, ctrl);
            if (arrowLines && Pressed(KeyCode.UpArrow)) MoveLine(-1, shift);
            if (arrowLines && Pressed(KeyCode.DownArrow)) MoveLine(1, shift);
            if (Pressed(KeyCode.Delete)) changed |= Delete(ctrl);
            if (Input.GetKeyDown(KeyCode.Home)) Place(ctrl || !Multiline ? 0 : LineStart(Caret), shift);
            if (Input.GetKeyDown(KeyCode.End)) Place(ctrl || !Multiline ? Text.Length : LineEnd(Caret), shift);
        }
        else _held = KeyCode.None;
        _wasComposing = composing;
        return changed;
    }
}
