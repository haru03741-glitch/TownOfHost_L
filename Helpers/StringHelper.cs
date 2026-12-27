using System.Text;
using UnityEngine;

namespace TownOfHostL;

public static partial class StringHelper
{
    public static readonly Encoding shiftJIS = CodePagesEncodingProvider.Instance.GetEncoding("Shift_JIS");

    public static string Mark(this string self, Color color, bool bright = true)
    {
        var markingColor = color.ToMarkingColor(bright);
        var markingColorCode = TownOfHostL.Platform.HtmlColor.ToRgba(markingColor);
        return $"<mark=#{markingColorCode}>{self}</mark>";
    }
    public static int GetByteCount(this string self) => shiftJIS.GetByteCount(self);
}
