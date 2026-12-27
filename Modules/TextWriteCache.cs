using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using Il2CppInterop.Runtime;
using TMPro;

namespace TownOfHostL.Modules;

public static class TextWriteCache
{
    struct Entry
    {
        public string Text;
        public IntPtr Native;
    }

    static readonly Dictionary<IntPtr, Entry> Entries = new();
    static int textOffset = -1;

    static int TextOffset
    {
        get
        {
            if (textOffset < 0) textOffset = ResolveOffset(Il2CppClassPointerStore<TMP_Text>.NativeClassPtr, "m_text");
            return textOffset;
        }
    }

    static int ResolveOffset(IntPtr klass, string name) => Core.NativeObject.ResolveOffset(klass, name);

    public static bool IsCurrent(TMP_Text tmp, string value)
    {
        if (value == null) return false;
        IntPtr p = tmp.Pointer;
        int off = TextOffset;
        if (off == 0 || p == IntPtr.Zero) return false;
        IntPtr current = Marshal.ReadIntPtr(p, off);
        return current != IntPtr.Zero && Entries.TryGetValue(p, out var e) && e.Native == current && string.Equals(e.Text, value, StringComparison.Ordinal);
    }

    public static void Remember(TMP_Text tmp, string value)
    {
        if (value == null) return;
        IntPtr p = tmp.Pointer;
        int off = TextOffset;
        if (off == 0 || p == IntPtr.Zero) return;
        if (Entries.Count > 512) Entries.Clear();
        Entries[p] = new Entry { Text = value, Native = Marshal.ReadIntPtr(p, off) };
    }

    public static void SetText(TMP_Text tmp, string value)
    {
        value ??= "";
        IntPtr p = tmp.Pointer;
        int off = TextOffset;
        if (off == 0 || p == IntPtr.Zero)
        {
            tmp.text = value;
            return;
        }
        IntPtr current = Marshal.ReadIntPtr(p, off);
        if (Entries.TryGetValue(p, out var e) && e.Native == current && current != IntPtr.Zero && string.Equals(e.Text, value, StringComparison.Ordinal))
            return;
        tmp.text = value;
        if (Entries.Count > 512) Entries.Clear();
        Entries[p] = new Entry { Text = value, Native = Marshal.ReadIntPtr(p, off) };
    }
}
