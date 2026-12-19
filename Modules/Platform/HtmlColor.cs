using System;
using System.Runtime.CompilerServices;
using System.Text;
using UnityEngine;

namespace TownOfHostL.Platform;

/// <summary>
/// <c>ColorUtility.TryParseHtmlString</c> / <c>ToHtmlStringRGB</c> / <c>ToHtmlStringRGBA</c> の代わり。
/// Android の本編の Unity からは色の読み取り (<c>ColorUtility.DoTryParseHtmlColor</c>) が削られていて、呼ぶと例外になる。
/// 書き出しの側は本編を呼ぶたびに文字列を本編との間で作り直すので、こちらも自前にする (どの機種でもこの 1 本を通す)。
/// </summary>
/// <remarks>
/// 受け付ける形は Unity 2022.3 の実物と同じ:
/// '#' + 16 進 3/4/6/8 桁 (3/4 桁は 1 桁を 17 倍に広げる・アルファを省くと不透明・大文字小文字は問わない)、
/// または下の色名 (ASCII の大文字小文字は問わない・本編は C の文字列として比べるので NUL から後は見ない)。
/// 前後の空白・'#' の無い 16 進は断る。断った時の out は白。
/// 書き出しは Unity と同じく 0〜1 を 255 倍して偶数への丸めで整数にし、0〜255 に収めてから大文字の 16 進にする。
/// </remarks>
public static class HtmlColor
{
    /// <summary>失敗した時は false で、色は白</summary>
    public static bool TryParse(string text, out Color color)
    {
        if (text != null && TryParseRgba(text.AsSpan(), out uint rgba))
        {
            color = FromRgba(rgba);
            return true;
        }
        color = Color.white;
        return false;
    }

    /// <summary>読めなければ <paramref name="fallback"/></summary>
    public static Color Parse(string text, Color fallback) => TryParse(text, out var c) ? c : fallback;

    /// <summary>0xRRGGBBAA の形で読む</summary>
    public static bool TryParseRgba(ReadOnlySpan<char> s, out uint rgba)
    {
        rgba = 0;
        if (s.IsEmpty) return false;
        if (s[0] != '#') return TryNamed(s, out rgba);

        int digits = s.Length - 1;
        if (digits != 3 && digits != 4 && digits != 6 && digits != 8) return false;

        // 1 桁ずつ表で引き、どれかが範囲の外なら上位ビットが立つ (or で溜めて最後に 1 回だけ見る)
        ReadOnlySpan<byte> table = HexTable;
        uint v = 0, bad = 0;
        for (int i = 1; i < s.Length; i++)
        {
            char c = s[i];
            uint n = c < 128 ? table[c] : 0xFFu;
            bad |= n;
            v = (v << 4) | (n & 0xF);
        }
        if ((bad & 0xF0) != 0) return false;

        rgba = digits switch
        {
            3 => (Wide(v >> 8) << 24) | (Wide(v >> 4) << 16) | (Wide(v) << 8) | 0xFFu,
            4 => (Wide(v >> 12) << 24) | (Wide(v >> 8) << 16) | (Wide(v >> 4) << 8) | Wide(v),
            6 => (v << 8) | 0xFFu,
            _ => v,
        };
        return true;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    static uint Wide(uint nibble) => (nibble & 0xF) * 0x11;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static Color FromRgba(uint rgba)
        => new((rgba >> 24) / 255f, ((rgba >> 16) & 0xFF) / 255f, ((rgba >> 8) & 0xFF) / 255f, (rgba & 0xFF) / 255f);

    static bool TryNamed(ReadOnlySpan<char> s, out uint rgba)
    {
        rgba = 0;
        int nul = s.IndexOf('\0');
        if (nul >= 0) s = s[..nul];
        if (s.Length is < 3 or > 11) return false;

        // ASCII だけを小文字へ (ToLowerInvariant は 'İ' などを別の字に畳む)
        Span<char> l = stackalloc char[11];
        for (int i = 0; i < s.Length; i++)
        {
            char c = s[i];
            if (c > 0x7F) return false;
            l[i] = (uint)(c - 'A') <= 'Z' - 'A' ? (char)(c | 0x20) : c;
        }
        ReadOnlySpan<char> n = l[..s.Length];
        uint? v = n switch
        {
            "red" => 0xFF0000FF,
            "cyan" => 0x00FFFFFF,
            "blue" => 0x0000FFFF,
            "darkblue" => 0x00008BFF,
            "lightblue" => 0xADD8E6FF,
            "purple" => 0x800080FF,
            "yellow" => 0xFFFF00FF,
            "lime" => 0x00FF00FF,
            "fuchsia" => 0xFF00FFFF,
            "white" => 0xFFFFFFFF,
            "silver" => 0xC0C0C0FF,
            "grey" => 0x808080FF,
            "black" => 0x000000FF,
            "orange" => 0xFFA500FF,
            "brown" => 0xA52A2AFF,
            "maroon" => 0x800000FF,
            "green" => 0x008000FF,
            "olive" => 0x808000FF,
            "navy" => 0x000080FF,
            "teal" => 0x008080FF,
            "aqua" => 0x00FFFFFF,
            "magenta" => 0xFF00FFFF,
            "transparent" => 0x00000000,
            _ => null,
        };
        if (v is not uint got) return false;
        rgba = got;
        return true;
    }

    /// <summary>"RRGGBB" ('#' なし・大文字)</summary>
    public static string ToRgb(Color c) => string.Create(6, Pack(c), static (dst, v) => WriteHex(dst, v >> 8, 3));

    /// <summary>"RRGGBBAA" ('#' なし・大文字)</summary>
    public static string ToRgba(Color c) => string.Create(8, Pack(c), static (dst, v) => WriteHex(dst, v, 4));

    /// <summary>"RRGGBB" を文字列を作らずに足す</summary>
    public static StringBuilder AppendRgb(this StringBuilder sb, Color c)
    {
        Span<char> buf = stackalloc char[6];
        WriteHex(buf, Pack(c) >> 8, 3);
        return sb.Append(buf);
    }

    /// <summary>0xRRGGBBAA (Unity の Color → Color32 と同じ丸め)</summary>
    public static uint Pack(Color c) => (Byte(c.r) << 24) | (Byte(c.g) << 16) | (Byte(c.b) << 8) | Byte(c.a);

    // Unity: (byte)Mathf.Clamp(Mathf.RoundToInt(x * 255), 0, 255)。RoundToInt は偶数への丸め
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    static uint Byte(float x)
    {
        float f = x * 255f;
        if (!(f > 0f)) return 0;      // NaN もここで 0
        if (f >= 255f) return 255;
        return (uint)MathF.Round(f);
    }

    static void WriteHex(Span<char> dst, uint v, int bytes)
    {
        ReadOnlySpan<byte> digits = "0123456789ABCDEF"u8;
        for (int i = bytes - 1; i >= 0; i--)
        {
            dst[i * 2 + 1] = (char)digits[(int)(v & 0xF)];
            dst[i * 2] = (char)digits[(int)((v >> 4) & 0xF)];
            v >>= 8;
        }
    }

    // ASCII の 16 進の値 (それ以外は 0xFF)
    static ReadOnlySpan<byte> HexTable => new byte[128]
    {
        255,255,255,255,255,255,255,255,255,255,255,255,255,255,255,255,
        255,255,255,255,255,255,255,255,255,255,255,255,255,255,255,255,
        255,255,255,255,255,255,255,255,255,255,255,255,255,255,255,255,
          0,  1,  2,  3,  4,  5,  6,  7,  8,  9,255,255,255,255,255,255,
        255, 10, 11, 12, 13, 14, 15,255,255,255,255,255,255,255,255,255,
        255,255,255,255,255,255,255,255,255,255,255,255,255,255,255,255,
        255, 10, 11, 12, 13, 14, 15,255,255,255,255,255,255,255,255,255,
        255,255,255,255,255,255,255,255,255,255,255,255,255,255,255,255,
    };
}
