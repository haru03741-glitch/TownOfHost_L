using System;
using UnityEngine;

namespace TownOfHostL.Platform;

public static unsafe class NativeLayout
{
    public static int StyleFontSize { get; private set; } = -1;
    public static int StyleRichText { get; private set; } = -1;
    public static int StyleClipping { get; private set; } = -1;
    public static int StyleFixedWidth { get; private set; } = -1;

    static int state;
    public static bool Ok => Measure();
    public static string Failure { get; private set; }

    const int ScanBytes = 512;
    const int RectRight = 4;

    public static void WriteStyleBool(GUIStyle s, int offset, bool v)
    {
        if (s == null || !Measure()) return;
        var p = s.m_Ptr;
        if (p == IntPtr.Zero) return;
        *((byte*)p + offset) = v ? (byte)1 : (byte)0;
    }

    public static void WriteStyleInt(GUIStyle s, int offset, int v)
    {
        if (s == null || !Measure()) return;
        var p = s.m_Ptr;
        if (p == IntPtr.Zero) return;
        *(int*)((byte*)p + offset) = v;
    }

    public static void WriteStyleFloat(GUIStyle s, int offset, float v)
    {
        if (s == null || !Measure()) return;
        var p = s.m_Ptr;
        if (p == IntPtr.Zero) return;
        *(float*)((byte*)p + offset) = v;
    }

    public static void WriteRectOffsetRight(RectOffset o, int v)
    {
        if (o == null || !Measure()) return;
        var p = o.m_Ptr;
        if (p == IntPtr.Zero) return;
        *(int*)((byte*)p + RectRight) = v;
    }

    public static bool ReadStyleBool(GUIStyle s, int offset) => *((byte*)s.m_Ptr + offset) != 0;
    public static int ReadStyleInt(GUIStyle s, int offset) => *(int*)((byte*)s.m_Ptr + offset);

    static bool Measure()
    {
        if (state != 0) return state > 0;
        state = -1;
        try
        {
            Failure = MeasureRectOffset() ?? MeasureStyle();
            if (Failure == null)
            {
                state = 1;
                PlatformLog.Info($"本体の欄の位置を測った: fontSize={StyleFontSize} richText={StyleRichText} clipping={StyleClipping} fixedWidth={StyleFixedWidth}");
            }
            else PlatformLog.Warn($"本体の欄の位置を測れなかったので、削られた setter は何もしない: {Failure}");
        }
        catch (Exception e)
        {
            Failure = e.GetType().Name + ": " + e.Message;
            PlatformLog.Warn("本体の欄の位置を測る途中で例外: " + Failure);
        }
        return state > 0;
    }

    static string MeasureRectOffset()
    {
        var o = new RectOffset();
        byte* p = (byte*)o.m_Ptr;
        if (p == null) return "RectOffset の本体が無い";
        o.left = 0x1A2B;
        o.top = 0x2B3C;
        o.bottom = 0x3C4D;
        if (*(int*)p != 0x1A2B || *(int*)(p + 8) != 0x2B3C || *(int*)(p + 12) != 0x3C4D) return "RectOffset の left/top/bottom の位置が違う";
        *(int*)(p + RectRight) = 0x4D5E;
        if (o.right != 0x4D5E) return "RectOffset の right の位置が違う";
        return null;
    }

    static string MeasureStyle()
    {
        var s = new GUIStyle();
        byte* p = (byte*)s.m_Ptr;
        if (p == null) return "GUIStyle の本体が無い";

        const int a = 0x3A1F17, b = 0x2B7E05;
        s.fontSize = a;
        int found = -1, count = 0;
        for (int off = 0; off <= ScanBytes - 4; off += 4)
        {
            if (*(int*)(p + off) != a) continue;
            found = off;
            count++;
        }
        if (count != 1) return $"fontSize の候補が {count} 個";
        s.fontSize = b;
        if (*(int*)(p + found) != b) return "fontSize の 2 回目が合わない";
        int f = found;
        s.fontSize = 0;
        if (f < 40) return "fontSize の位置が前すぎる";

        if (!SetterHits(p + f + 4, () => s.fontStyle = FontStyle.BoldAndItalic, (int)FontStyle.BoldAndItalic, () => s.fontStyle = FontStyle.Normal, 0)) return "fontStyle の位置が違う";
        if (!SetterHits(p + f - 40, () => s.alignment = TextAnchor.LowerRight, (int)TextAnchor.LowerRight, () => s.alignment = TextAnchor.UpperLeft, 0)) return "alignment の位置が違う";
        if (!ByteHits(p + f - 36, v => s.wordWrap = v)) return "wordWrap の位置が違う";
        if (!ByteHits(p + f + 8, v => s.stretchWidth = v)) return "stretchWidth の位置が違う";
        if (!ByteHits(p + f + 9, v => s.stretchHeight = v)) return "stretchHeight の位置が違う";
        if (!GetterHits(p + f - 28, (int)ImagePosition.TextOnly, () => (int)s.imagePosition)) return "imagePosition の位置が違う";
        if (!FloatGetterHits(p + f - 8, 123.5f, () => s.fixedWidth)) return "fixedWidth の位置が違う";
        if (!FloatGetterHits(p + f - 4, 77.25f, () => s.fixedHeight)) return "fixedHeight の位置が違う";

        StyleFontSize = f;
        StyleRichText = f - 35;
        StyleClipping = f - 32;
        StyleFixedWidth = f - 8;
        return null;
    }

    static bool SetterHits(byte* at, Action set1, int v1, Action set0, int v0)
    {
        set1();
        bool one = *(int*)at == v1;
        set0();
        return one && *(int*)at == v0;
    }

    static bool ByteHits(byte* at, Action<bool> set)
    {
        set(true);
        bool one = *at == 1;
        set(false);
        return one && *at == 0;
    }

    static bool GetterHits(byte* at, int probe, Func<int> get)
    {
        int before = *(int*)at;
        *(int*)at = probe;
        bool ok = get() == probe;
        *(int*)at = before;
        return ok && get() == before;
    }

    static bool FloatGetterHits(byte* at, float probe, Func<float> get)
    {
        float before = *(float*)at;
        *(float*)at = probe;
        bool ok = get() == probe;
        *(float*)at = before;
        return ok;
    }
}
