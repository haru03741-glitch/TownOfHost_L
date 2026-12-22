using UnityEngine;

namespace TownOfHostL;

public static partial class ColorHelper
{
    /// <summary>蛍光マーカーのような色合いの透過色に変換する</summary>
    /// <param name="bright">最大明度にするかどうか．黒っぽい色を黒っぽいままにしたい場合はfalse</param>
    public static Color ToMarkingColor(this Color color, bool bright = true)
    {
        Color.RGBToHSV(color, out var h, out _, out var v);
        var markingColor = Color.HSVToRGB(h, MarkerSat, bright ? MarkerVal : v).SetAlpha(MarkerAlpha);
        return markingColor;
    }

    public static Color ToReadableColor(this Color color)
    {
        if (color == Palette.ImpostorRed) return color;

        Color.RGBToHSV(color, out var h, out var s, out var v);
        // 適切な彩度でない場合は彩度を変更
        //if (s < ReadableSat) s = ReadableSat;
        // 適切な明度でない場合は明度を変更
        if (v > ReadableVal) v = ReadableVal;
        return Color.HSVToRGB(h, s, v);
    }

    private const float MarkerSat = 1f;
    private const float MarkerVal = 1f;
    private const float MarkerAlpha = 0.2f;
    private const float ReadableSat = 0.8f;
    private const float ReadableVal = 0.9f;
}
