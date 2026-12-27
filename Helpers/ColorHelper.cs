using UnityEngine;

namespace TownOfHostL;

public static partial class ColorHelper
{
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
        if (v > ReadableVal) v = ReadableVal;
        return Color.HSVToRGB(h, s, v);
    }

    private const float MarkerSat = 1f;
    private const float MarkerVal = 1f;
    private const float MarkerAlpha = 0.2f;
    private const float ReadableSat = 0.8f;
    private const float ReadableVal = 0.9f;
}
