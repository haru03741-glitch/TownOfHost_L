using System;
using System.Globalization;
using System.Text;

namespace TownOfHostL.Core;

/// <summary>
/// ■ を 1 つの点にしたドット絵を、CNO の名前の絵 (TextMeshPro の文字) に組む。
/// ■ には名前の文字の黒いふちが付くので、点の並んだ昔のゲームのような見た目になる。
///
/// 組み方: 行の高さ 0 の行を、行ごとの &lt;voffset&gt; で 1 点ずつ上下にずらして積む。点の幅は &lt;mspace&gt; でそろえる
/// (mspace の em はその時の文字の大きさで数えるので、先に点の大きさにしておく)。
/// 行は 1 行ずつ真ん中にそろう。前後の空きが同じ数の行は空きを書かない (バイトを減らす)。そうでない行は、
/// 行の頭の空きは空白 (幅は数えられる)、行の後ろの空きは &lt;space&gt; と透明な ■ で埋める (後ろの空白は中央揃えで数えられない)。
/// 行ごとの「&lt;size=数&gt;&lt;voffset=数em&gt;」には、CNO が絵を下げる分を足してもらう (<see cref="CustomNetObject"/> の Lowered)。
/// 色は 3 桁 (#RGB) で書いてバイトを減らす。CNO の絵は 600 バイトまでなので、色の切り替えが多い絵は気をつける。
/// </summary>
public static class PixelArt
{
    /// <summary>点の間隔 (em)。点の大きさ 1 につき、およそ 0.057 マス</summary>
    public const float Pixel = 0.7f;

    /// <summary>
    /// <paramref name="rows"/> の文字 1 つを 1 点にして組む。'.' は空き、それ以外は <paramref name="paint"/> で色 (#RGB など) に直す。
    /// <paramref name="size"/> は点の大きさ (文字の大きさ)。絵の真ん中が行の真ん中・幅の真ん中になる。
    /// <paramref name="lift"/> は絵全体を上げる量 (その大きさの em)。
    /// </summary>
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
            // 行は 1 行ずつ真ん中にそろうので、前後の空きが同じ数 (左右に釣り合った行) なら空きは書かなくてよい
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
