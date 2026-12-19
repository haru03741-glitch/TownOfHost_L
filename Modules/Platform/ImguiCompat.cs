using System;
using UnityEngine;

namespace TownOfHostL.Platform;

/// <summary>
/// IMGUI (GUIStyle・RectOffset) のうち、Android の本編の Unity から削られた口の代わり。
/// </summary>
/// <remarks>
/// 削られているのは setter の一部 (<c>GUIStyle.richText</c>・<c>clipping</c>・<c>fixedWidth</c>・<c>RectOffset.right</c>・
/// <c>GUIStyle.border = …</c> などの丸ごとの代入) と、文字の大きさを測る <c>CalcSize</c>・<c>lineHeight</c>・カーソルの位置。
/// setter は、Unity の本体 (C++) の GUIStyle・RectOffset の欄へ直接書いて代わりにする。欄の位置は機種や版で決め打ちせず、
/// 最初に使う時に、残っている getter / setter で値を書いては読み比べて測る (<see cref="NativeLayout"/>)。
/// 測った位置が getter と 1 つでも合わなければ直接書きは使わず、その setter は何もしない (見た目が少し変わるだけで落ちない)。
/// PC では本物の setter を使う。
/// </remarks>
public static class ImguiCompat
{
    // ===== GUIStyle の setter =====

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

    // ===== RectOffset (GUIStyle の border・padding・margin) =====
    // `style.border = new RectOffset(...)` の代入は Android に無いので、style が持つ RectOffset の中身を書き換える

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

    // ===== 測る =====

    /// <summary><c>GUIStyle.CalcSize</c> と同じ値</summary>
    public static Vector2 CalcSize(GUIStyle s, GUIContent c)
    {
#if ANDROID
        // 0 は「制限なし」 (2026-12 に PC の本物の CalcSize と突き合わせた)
        return s.CalcSizeWithConstraints(c, Vector2.zero);
#else
        return s.CalcSize(c);
#endif
    }

    /// <summary><c>GUIStyle.lineHeight</c> と同じ値</summary>
    public static float LineHeight(GUIStyle s)
    {
#if ANDROID
        return LineHeightManual(s);
#else
        return s.lineHeight;
#endif
    }

    /// <summary>行の間隔を、11 行と 1 行の高さの差から測る (1 行の高さは整数に切られているので、10 行分で割って丸める)</summary>
    public static float LineHeightManual(GUIStyle s)
    {
        float one = s.CalcHeight(OneLine, 100000f), eleven = s.CalcHeight(ElevenLines, 100000f);
        return Mathf.Round((eleven - one) / 10f);
    }

    static readonly GUIContent OneLine = new("A");
    static readonly GUIContent ElevenLines = new("A\nA\nA\nA\nA\nA\nA\nA\nA\nA\nA");

    /// <summary>
    /// 文字列の何文字目の左上 (<c>GUIStyle.GetCursorPixelPosition</c>)。Android には無いので false を返し、呼ぶ側で近い位置を作る
    /// </summary>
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

    /// <summary>画面の点が何文字目か (<c>GUIStyle.GetCursorStringIndex</c>)。Android には無いので false</summary>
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

    /// <summary>
    /// 押している点の上にある物の補足 (<c>GUI.tooltip</c>)。タッチには「重ねる」が無いので Android では常に空
    /// </summary>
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

    /// <summary>IME の変換の窓を出す位置 (Android の本編には画面の点へ直す口が無く、画面のキーボードが自分で出すので何もしない)</summary>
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
