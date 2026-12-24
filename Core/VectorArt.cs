using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace TownOfHostL.Core;

/// <summary>
/// ふちの無いなめらかな図形 (丸・楕円・帯・弓形) を重ねて、CNO の名前の絵を組む。座標と大きさはワールドの長さで、CNO の位置が (0, 0)。
/// 先に足した物ほど奥に描く。半透明の色 (#RGBA) を重ねると光になる。
///
/// 組み方: 本編に入っているフォント (Barlow-Bold) の記号を、図形として使う。
/// - 行は 1 行だけ。mspace で 1 文字の升をごく狭い同じ幅にし (文字は升の真ん中に来る)、space で升を好きな x へ動かす。
///   字詰めや文字の幅が効かないので、重ねた図形がずれない。
/// - 横の伸び縮みは &lt;scale&gt;。回す時は &lt;rotate&gt; で、scale とは一緒に使えない (後に書いた方だけが効く)。
///   回す絵の帯は、文字の縦横の比のままの <see cref="RotatedBar"/>・<see cref="RotatedPost"/> を並べて描く。
/// - 最後に、ほかのどの文字よりも上下に大きい透明な丸を置く。名前の文字は縦の中央揃えなので、これで絵の高さが中身によらず決まる。
/// - 上下は行ごとの「&lt;size=数&gt;&lt;voffset=数em&gt;」の組で書く (CNO が絵を下げる分も、この組に足される)。
/// CNO の絵は 600 バイトまで。同じ大きさ・高さの図形を続けて足すと短くなる。
/// </summary>
public sealed class VectorArt
{
    private const string FontTag = "<font=\"Barlow-Bold SDF\">";
    // 文字の大きさ 1 の 1em のワールドの長さ
    private const float Em = 0.07f;
    // 升の幅 (最初の文字の em)
    private const float Cell = 0.1f;
    // 基準の丸の、上下の真ん中 (基準の線からの em) と、そこから上下の端まで (フォントの上 1.0・下 0.2)
    private const float Middle = 0.4f, HalfLine = 0.6f, Ascent = 1f, Descent = 0.2f;

    // 文字の幅・高さ・真ん中の高さ (em。フォントの数値)
    private static readonly Dictionary<char, (float w, float h, float cy)> Glyphs = new()
    {
        ['•'] = (0.2589f, 0.2601f, 0.2760f),
        ['–'] = (0.4190f, 0.1209f, 0.2835f),
        ['—'] = (0.6010f, 0.1198f, 0.2840f),
        ['\\'] = (0.3990f, 0.7000f, 0.3500f),
        ['I'] = (0.1410f, 0.7000f, 0.3500f),
        ['('] = (0.2701f, 0.8499f, 0.3340f),
        [')'] = (0.2701f, 0.8499f, 0.3340f),
        ['<'] = (0.4281f, 0.4930f, 0.2734f),
        ['>'] = (0.4281f, 0.4930f, 0.2745f),
        ['/'] = (0.4069f, 0.7000f, 0.3500f),
        ['C'] = (0.5189f, 0.7160f, 0.3499f),
        ['N'] = (0.5431f, 0.7000f, 0.3500f),
        ['°'] = (0.3379f, 0.3371f, 0.6395f),
        // Barlow には無いので、予備のフォント (Noto Sans) の字で出る
        ['★'] = (0.9237f, 0.8837f, 0.3790f),
    };
    /// <summary>回す帯の、太さに対する長さ</summary>
    public const float BarRatio = 0.6010f / 0.1198f;

    private readonly struct Shape
    {
        public readonly char Glyph;
        public readonly float X, Y, Size, Scale;
        public readonly string Color;
        public Shape(char glyph, float x, float y, float size, float scale, string color)
        {
            Glyph = glyph; X = x; Y = y; Size = size; Scale = scale; Color = color;
        }
    }

    private readonly List<Shape> shapes = new();
    private readonly float? rotation;

    /// <summary>回す時は角度 (度・反時計回り)。図形の座標は回す前の向きで書く</summary>
    public VectorArt(float? rotation = null) => this.rotation = rotation;

    /// <summary>丸。<paramref name="stretch"/> は横の倍率 (楕円。回す絵では使えない)</summary>
    public VectorArt Dot(float x, float y, float diameter, string color, float stretch = 1f)
        => Add('•', x, y, diameter / Glyphs['•'].h / Em, stretch, color);

    /// <summary>星。回す絵では、星も一緒に回る</summary>
    public VectorArt Star(float x, float y, float size, string color) => Add('★', x, y, size / Glyphs['★'].h / Em, 1f, color);

    /// <summary>帯 (四角)</summary>
    public VectorArt Bar(float x, float y, float width, float height, string color) => Glyph('–', x, y, width, height, color);

    /// <summary>x0 から <paramref name="dir"/> (1 か -1) の側へ伸びる長い帯。伸ばした帯の端はぼけるので、ぼけた分だけ先から始める</summary>
    public VectorArt LongBar(float x0, float y, float length, float height, string color, float dir)
    {
        float soft = 0.0115f * length / (BarRatio * height);
        return Bar(dir * (x0 + soft + length / 2f), y, length, height, color);
    }

    /// <summary>文字の形を、決めた幅と高さで置く</summary>
    public VectorArt Glyph(char glyph, float x, float y, float width, float height, string color)
    {
        var g = Glyphs[glyph];
        float size = height / g.h / Em;
        return Add(glyph, x, y, size, width / (g.w * size * Em), color);
    }

    /// <summary>回す絵の、向きに沿った帯。長さは太さの <see cref="BarRatio"/> 倍</summary>
    public VectorArt RotatedBar(float x, float y, float height, string color) => Add('—', x, y, height / Glyphs['—'].h / Em, 1f, color);

    /// <summary>回す絵の、x0 から x1 までの帯 (短い帯をつなげる)</summary>
    public VectorArt RotatedRow(float x0, float x1, float y, float height, string color)
    {
        float bar = BarRatio * height;
        int count = Math.Max(1, (int)Math.Ceiling((x1 - x0) / (bar * 0.985f) - 1e-4f));
        for (int i = 0; i < count; i++)
            RotatedBar(count == 1 ? (x0 + x1) / 2f : x0 + bar / 2f + (x1 - x0 - bar) * i / (count - 1), y, height, color);
        return this;
    }

    /// <summary>回す絵の、向きに直角な帯。太さは長さの 0.2 倍</summary>
    public VectorArt RotatedPost(float x, float y, float height, string color) => Add('I', x, y, height / Glyphs['I'].h / Em, 1f, color);

    /// <summary>回す絵の、くさび形の先 (tip から後ろへ、高さ height まで広がる)。長さは高さの <see cref="WedgeRatio"/> 倍</summary>
    public VectorArt RotatedWedge(float tip, float y, float height, string color)
    {
        // 山形の文字の中を、ふちに接する丸で埋める
        float length = WedgeRatio * height;
        return Add('<', tip + length / 2f, y, height / Glyphs['<'].h / Em, 1f, color)
            .Dot(tip + length, y, height * 0.86f, color)
            .Dot(tip + length * 0.62f, y, height * 0.52f, color);
    }
    public const float WedgeRatio = 0.4281f / 0.4930f;

    /// <summary>回す絵の、前へふくらんだ弓形</summary>
    public VectorArt RotatedArc(float x, float y, float height, string color) => Add(')', x, y, height / Glyphs[')'].h / Em, 1f, color);

    /// <summary>縦長の渦のポータル。<paramref name="dark"/> は渦の溝、<paramref name="main"/> は渦、<paramref name="light"/> は真ん中の光 (#RGB)</summary>
    public static string Portal(string dark, string main, string light) => new VectorArt()
        .Dot(0f, 0f, 1.3f, main + "3", 0.7f)
        .Dot(0f, 0f, 1.06f, main, 0.64f)
        .Dot(0f, 0f, 0.93f, dark, 0.6f)
        // 真ん中へ巻き込む渦
        .Dot(-0.05f, 0.05f, 0.72f, main + "8", 0.58f)
        .Dot(0.04f, -0.03f, 0.56f, dark, 0.56f)
        .Dot(-0.03f, 0.03f, 0.4f, main, 0.56f)
        .Dot(0.02f, -0.01f, 0.27f, light, 0.56f)
        .Dot(0f, 0f, 0.13f, "#FFF", 0.6f)
        .Build();

    /// <summary>床に広がる血だまり。spread は飛び散りの広がり、shine は光の色 (null なら無し)</summary>
    public static VectorArt Splat(string color, string shine, float spread = 1f)
    {
        float q = spread;
        var art = new VectorArt()
            .Dot(0f, 0f, 0.34f, color, 3f)
            .Dot(0.12f * q, 0.14f * q, 0.26f, color, 2.4f)
            .Dot(-0.16f * q, -0.14f * q, 0.24f, color, 2.5f)
            .Dot(0.62f * q, 0.1f * q, 0.13f, color, 2f)
            .Dot(-0.66f * q, 0.06f * q, 0.11f, color, 2f)
            .Dot(0.45f * q, -0.17f * q, 0.09f, color, 2f)
            .Dot(-0.4f * q, 0.25f * q, 0.09f, color, 1.6f)
            .Dot(0.84f * q, -0.05f * q, 0.05f, color, 1.6f)
            .Dot(-0.88f * q, -0.08f * q, 0.05f, color, 1.6f);
        return shine == null ? art : art.Dot(-0.12f, 0.05f, 0.1f, shine, 3.2f);
    }

    /// <summary>色を 3 桁 (#RGB) で書く</summary>
    public static string Hex3(UnityEngine.Color c)
    {
        static char D(float x) => "0123456789ABCDEF"[Math.Clamp((int)Math.Round(x * 15f), 0, 15)];
        return $"#{D(c.r)}{D(c.g)}{D(c.b)}";
    }

    private VectorArt Add(char glyph, float x, float y, float size, float scale, string color)
    {
        shapes.Add(new Shape(glyph, x, y, size, scale, color));
        return this;
    }

    public string Build()
    {
        var sb = new StringBuilder(FontTag);
        double rad = (rotation ?? 0f) * Math.PI / 180.0;
        float cos = (float)Math.Cos(rad), sin = (float)Math.Sin(rad);
        if (rotation is { } rot) sb.Append("<rotate=").Append(Num(rot, "0.#")).Append('>');

        float anchor = 1f;
        foreach (var s in shapes)
        {
            float y = s.X * sin + s.Y * cos, em = s.Size * Em, cy = Glyphs[s.Glyph].cy;
            anchor = Math.Max(anchor, Math.Max(em * (cy + Descent) - y, em * (Ascent - cy) + y) / (HalfLine * Em));
        }
        anchor = (float)Math.Ceiling(anchor);
        float middle = Middle * anchor * Em;

        float pen = 0f, cell = -1f;
        string lastSize = null, lastOffset = null, lastColor = null, lastScale = "1";
        foreach (var s in shapes)
        {
            float x = s.X * cos - s.Y * sin, y = s.X * sin + s.Y * cos;
            var size = Num(s.Size, "0.#");
            float em = float.Parse(size, CultureInfo.InvariantCulture) * Em;
            var offset = Num((y + middle) / em - Glyphs[s.Glyph].cy, "0.##");
            if (size != lastSize || offset != lastOffset)
            {
                sb.Append("<size=").Append(size).Append("><voffset=").Append(offset).Append("em>");
                lastSize = size;
                lastOffset = offset;
            }
            if (cell < 0f)
            {
                sb.Append("<mspace=.1em>");
                cell = Cell * em;
            }
            var scale = Num(s.Scale, "0.##");
            if (rotation == null && scale != lastScale)
            {
                sb.Append("<scale=").Append(Short(scale)).Append('>');
                lastScale = scale;
            }
            pen += Space(sb, (x - pen) / em) * em;
            if (s.Color != lastColor)
            {
                sb.Append('<').Append(s.Color).Append('>');
                lastColor = s.Color;
            }
            sb.Append(s.Glyph);
            pen += cell;
        }
        sb.Append("<size=").Append(Num(anchor, "0")).Append("><voffset=0em>");
        Space(sb, -pen / (anchor * Em));
        return sb.Append("<#0000>•").ToString();
    }

    // 書いた数 (丸めた後) を返す。丸めの差がたまらないよう、続きはこの値で数える
    private static float Space(StringBuilder sb, float em)
    {
        var text = Num(em, "0.##");
        if (text == "0") return 0f;
        sb.Append("<space=").Append(Short(text)).Append("em>");
        return float.Parse(text, CultureInfo.InvariantCulture);
    }

    private static string Num(float v, string format)
    {
        var text = v.ToString(format, CultureInfo.InvariantCulture);
        return text == "-0" ? "0" : text;
    }

    // 0.5 を .5 と書いてバイトを減らす (size と voffset は CNO の側が読み直すので縮めない)
    private static string Short(string text)
        => text.StartsWith("0.") ? text[1..] : text.StartsWith("-0.") ? "-" + text[2..] : text;
}
