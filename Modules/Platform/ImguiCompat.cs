using System;
using UnityEngine;

namespace TownOfHostL.Platform;

public static class ImguiCompat
{
    public static void SetRichText(GUIStyle s, bool on)
    {
#if ANDROID
        NativeLayout.WriteStyleBool(s, NativeLayout.StyleRichText, on);
#else
        s.richText = on;
#endif
    }

    public static void SetClipping(GUIStyle s, TextClipping c)
    {
#if ANDROID
        NativeLayout.WriteStyleInt(s, NativeLayout.StyleClipping, (int)c);
#else
        s.clipping = c;
#endif
    }

    public static void SetFixedWidth(GUIStyle s, float w)
    {
#if ANDROID
        NativeLayout.WriteStyleFloat(s, NativeLayout.StyleFixedWidth, w);
#else
        s.fixedWidth = w;
#endif
    }


    public static void SetBorder(GUIStyle s, int all) => Set(s.border, all, all, all, all);
    public static void SetPadding(GUIStyle s, int all) => Set(s.padding, all, all, all, all);
    public static void SetPadding(GUIStyle s, int left, int right, int top, int bottom) => Set(s.padding, left, right, top, bottom);
    public static void SetMargin(GUIStyle s, int all) => Set(s.margin, all, all, all, all);

    public static void Set(RectOffset o, int left, int right, int top, int bottom)
    {
        o.left = left;
        o.top = top;
        o.bottom = bottom;
        SetRight(o, right);
    }

    public static void SetRight(RectOffset o, int right)
    {
#if ANDROID
        NativeLayout.WriteRectOffsetRight(o, right);
#else
        o.right = right;
#endif
    }

    public static Vector2 CalcSize(GUIStyle s, GUIContent c)
    {
#if ANDROID
        return s.CalcSizeWithConstraints(c, Vector2.zero);
#else
        return s.CalcSize(c);
#endif
    }

    public static float LineHeight(GUIStyle s)
    {
#if ANDROID
        return LineHeightManual(s);
#else
        return s.lineHeight;
#endif
    }

    public static float LineHeightManual(GUIStyle s)
    {
        float one = s.CalcHeight(OneLine, 100000f), eleven = s.CalcHeight(ElevenLines, 100000f);
        return Mathf.Round((eleven - one) / 10f);
    }

    static readonly GUIContent OneLine = new("A");
    static readonly GUIContent ElevenLines = new("A\nA\nA\nA\nA\nA\nA\nA\nA\nA\nA");

    public static bool TryGetCursorPixelPosition(GUIStyle s, Rect r, GUIContent c, int index, out Vector2 pos)
    {
#if ANDROID
        pos = default;
        return false;
#else
        pos = s.GetCursorPixelPosition(r, c, index);
        return true;
#endif
    }

    public static bool TryGetCursorStringIndex(GUIStyle s, Rect r, GUIContent c, Vector2 point, out int index)
    {
#if ANDROID
        index = 0;
        return false;
#else
        index = s.GetCursorStringIndex(r, c, point);
        return true;
#endif
    }

    public static string Tooltip
    {
        get
        {
#if ANDROID
            return string.Empty;
#else
            return GUI.tooltip;
#endif
        }
    }

    public static void SetCompositionCursor(Vector2 guiPoint)
    {
#if !ANDROID
        Input.compositionCursorPos = GUIUtility.GUIToScreenPoint(guiPoint);
#endif
    }
}

/// <summary>GUIStyle を組む時に、Android で削られた setter を <see cref="ImguiCompat"/> 経由で書くための続け書き</summary>
public static class GuiStyleBuild
{
    public static GUIStyle Rich(this GUIStyle s, bool on = true) { ImguiCompat.SetRichText(s, on); return s; }
    public static GUIStyle Clip(this GUIStyle s) { ImguiCompat.SetClipping(s, TextClipping.Clip); return s; }
    public static GUIStyle Border(this GUIStyle s, int all) { ImguiCompat.SetBorder(s, all); return s; }
    public static GUIStyle Padding(this GUIStyle s, int all) { ImguiCompat.SetPadding(s, all); return s; }
    public static GUIStyle FixedWidth(this GUIStyle s, float w) { ImguiCompat.SetFixedWidth(s, w); return s; }
}
