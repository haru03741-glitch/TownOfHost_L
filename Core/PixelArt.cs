using System;
using System.Globalization;
using System.Text;

namespace TownOfHostL.Core;

public static class PixelArt
{
    public const float Pixel = 0.7f;

    public static string Build(string[] rows, Func<char, string> paint, string size, float lift = 0f)
    {
        int width = 0;
        foreach (var row in rows) width = Math.Max(width, row.Length);
        var sb = new StringBuilder();
        sb.Append("<line-height=0><size=").Append(size).Append("><mspace=").Append(Num(Pixel)).Append("em>");
        for (int r = 0; r < rows.Length; r++)
        {
            var row = rows[r];
            int last = row.Length - 1;
            while (last >= 0 && row[last] == '.') last--;
            if (last < 0) continue;
            int first = 0;
            while (row[first] == '.') first++;
            bool balanced = first == width - 1 - last;
            sb.Append('\n');
            sb.Append("<size=").Append(size).Append("><voffset=").Append(Num(((rows.Length - 1) / 2f - r) * Pixel + lift)).Append("em>");
            string cur = null;
            for (int i = balanced ? first : 0; i <= last; i++)
            {
                char c = row[i];
                if (c == '.') { sb.Append(' '); continue; }
                var color = paint(c);
                if (color != cur) { sb.Append('<').Append(color).Append('>'); cur = color; }
                sb.Append('■');
            }
            if (!balanced && last < width - 1)
            {
                if (last < width - 2) sb.Append("<space=").Append(Num((width - 2 - last) * Pixel)).Append("em>");
                sb.Append("<#0000>■");
            }
        }
        return sb.ToString();
    }

    private static string Num(float v) => v.ToString("0.##", CultureInfo.InvariantCulture);
}
