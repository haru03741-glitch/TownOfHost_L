using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Text;
using UnityEngine;

namespace TownOfHostL.Platform;

/// <summary>
/// Platform の代わりの部品を確かめる (<c>/dev compat</c>)。
/// PC では、本物の Unity の口と自前の代わりを同じ入力で突き合わせ、違った件数と最初の数件を返す。
/// Android では本物が無いので、欄の位置の測りの結果と、代わりの部品が例外なく動くかだけを返す。
/// </summary>
public static class CompatSelfTest
{
    public static string Run()
    {
        var sb = new StringBuilder();
        sb.Append("Platform compat (").Append(Application.platform).Append(' ').Append(Application.unityVersion).Append(")\n");
        Section(sb, "NativeLayout", NativeLayoutCheck);
#if !ANDROID
        Section(sb, "StyleProbe", StyleProbe);
#endif
        Section(sb, "HtmlColor.TryParse", ParseCheck);
        Section(sb, "HtmlColor.ToRgb/ToRgba", WriteCheck);
        Section(sb, "LayerCollisionMask", LayerCheck);
        Section(sb, "CalcSize", CalcSizeCheck);
        Section(sb, "LineHeight", LineHeightCheck);
        Section(sb, "ClosestPoint", ClosestPointCheck);
        Section(sb, "Bench", Bench);
        return sb.ToString();
    }

    static void Section(StringBuilder sb, string name, Func<string> f)
    {
        string r;
        try { r = f(); }
        catch (Exception e) { r = "例外 " + e.GetType().Name + ": " + e.Message; }
        sb.Append("- ").Append(name).Append(": ").Append(r).Append('\n');
    }

    static string NativeLayoutCheck()
    {
        if (!NativeLayout.Ok) return "測れない: " + NativeLayout.Failure;
        var s = $"fontSize@{NativeLayout.StyleFontSize} richText@{NativeLayout.StyleRichText} clipping@{NativeLayout.StyleClipping} fixedWidth@{NativeLayout.StyleFixedWidth}";
#if ANDROID
        // 本物の getter は無いので、richText の効きを文字の幅で確かめる (タグを字として数えなければ幅が縮む)
        var st = new GUIStyle { fontSize = 20 };
        var c = new GUIContent("<b>abc</b>");
        ImguiCompat.SetRichText(st, false);
        float plain = ImguiCompat.CalcSize(st, c).x;
        ImguiCompat.SetRichText(st, true);
        float rich = ImguiCompat.CalcSize(st, c).x;
        return s + $" / 幅 タグを字として {plain:F1} → 飾りとして {rich:F1} ({(rich < plain ? "効いた" : "効いていない")})";
#else
        int bad = 0, n = 0;
        var rnd = new System.Random(1);
        for (int i = 0; i < 200; i++)
        {
            var st = new GUIStyle();
            bool rich = rnd.Next(2) == 0;
            var clip = rnd.Next(2) == 0 ? TextClipping.Clip : TextClipping.Overflow;
            float fw = rnd.Next(0, 4000) / 8f;
            st.richText = rich;
            st.clipping = clip;
            n++;
            if (NativeLayout.ReadStyleBool(st, NativeLayout.StyleRichText) != rich || NativeLayout.ReadStyleInt(st, NativeLayout.StyleClipping) != (int)clip) bad++;
            // 直接書いて本物の getter で読む
            NativeLayout.WriteStyleBool(st, NativeLayout.StyleRichText, !rich);
            NativeLayout.WriteStyleInt(st, NativeLayout.StyleClipping, (int)(clip == TextClipping.Clip ? TextClipping.Overflow : TextClipping.Clip));
            NativeLayout.WriteStyleFloat(st, NativeLayout.StyleFixedWidth, fw);
            if (st.richText == rich || st.clipping == clip || st.fixedWidth != fw) bad++;
            var o = new RectOffset();
            int right = rnd.Next(-500, 500);
            NativeLayout.WriteRectOffsetRight(o, right);
            if (o.right != right) bad++;
        }
        return s + $" / 本物の口と {n} 件中 {bad} 件違う";
#endif
    }

    // 16 進の形・色名・崩れた物・乱数の文字列
    static IEnumerable<string> ColorInputs()
    {
        string[] fixedCases = { null, "", "#", "#f", "#ff", "#fff", "#ffff", "#fffff", "#ffffff", "#fffffff", "#ffffffff", "#fffffffff",
            "#ABCDEF", "#abcdef", "#AbCdEf12", "#12G", "#-12", " #fff", "#fff ", "fff", "ffffff", "red", "RED", "Red", "grey", "gray",
            "transparent", "lightblue", "LightBlue", "darkblue", "aqua", "magenta", "red\0x", "#ff\0", "ｒｅｄ", "#ＦＦＦ", "İred", "redd", "re" };
        foreach (var s in fixedCases) yield return s;
        var rnd = new System.Random(7);
        const string pool = "0123456789abcdefABCDEFgG# xX-\0";
        for (int i = 0; i < 6000; i++)
        {
            int len = rnd.Next(0, 11);
            var chars = new char[len];
            for (int k = 0; k < len; k++) chars[k] = pool[rnd.Next(pool.Length)];
            if (len > 0 && rnd.Next(3) > 0) chars[0] = '#';
            yield return new string(chars);
        }
    }

    static string ParseCheck()
    {
        int n = 0, bad = 0;
        var first = new StringBuilder();
        foreach (var s in ColorInputs())
        {
            n++;
            bool mine = HtmlColor.TryParse(s, out var a);
#if ANDROID
            _ = mine;
#else
            bool real = ColorUtility.TryParseHtmlString(s, out var b);
            if (mine != real || (real && HtmlColor.Pack(a) != HtmlColor.Pack(b)) || (real && (a.r != b.r || a.g != b.g || a.b != b.b || a.a != b.a)))
            {
                if (bad++ < 5) first.Append($" [{Show(s)}: 自前 {mine} {a} / Unity {real} {b}]");
            }
#endif
        }
#if ANDROID
        return $"{n} 件を例外なく読んだ";
#else
        return $"{n} 件中 {bad} 件違う{first}";
#endif
    }

    static string WriteCheck()
    {
#if ANDROID
        return HtmlColor.ToRgba(new Color(0.2f, 0.4f, 0.6f, 0.8f));
#else
        int n = 0, bad = 0;
        var first = new StringBuilder();
        var rnd = new System.Random(3);
        for (int i = 0; i < 20000; i++)
        {
            float F()
            {
                int k = rnd.Next(10);
                if (k == 0) return (rnd.Next(0, 256) + 0.5f) / 255f; // 丸めの境目
                if (k == 1) return (float)(rnd.NextDouble() * 1.4 - 0.2); // 範囲の外
                return (float)rnd.NextDouble();
            }
            var c = new Color(F(), F(), F(), F());
            n++;
            string a = HtmlColor.ToRgba(c), b = ColorUtility.ToHtmlStringRGBA(c);
            string a3 = HtmlColor.ToRgb(c), b3 = ColorUtility.ToHtmlStringRGB(c);
            if (a != b || a3 != b3)
            {
                if (bad++ < 5) first.Append($" [{c.r:R},{c.g:R},{c.b:R},{c.a:R}: {a}/{b}]");
            }
        }
        return $"{n} 件中 {bad} 件違う{first}";
#endif
    }

    static string LayerCheck()
    {
#if ANDROID
        return "表を使う (本物は無い)";
#else
        int bad = 0;
        var first = new StringBuilder();
        for (int l = 0; l < 32; l++)
        {
            int real = Physics2D.GetLayerCollisionMask(l), baked = Physics2DCompat.BakedLayerCollisionMask(l);
            if (real != baked && bad++ < 5) first.Append($" [層 {l}: 本物 {real} / 表 {baked}]");
        }
        return $"32 層中 {bad} 層違う{first}";
#endif
    }

    static string CalcSizeCheck()
    {
#if ANDROID
        return ImguiCompat.CalcSize(new GUIStyle { fontSize = 20 }, new GUIContent("abc")).ToString();
#else
        string[] texts = { "", "a", "abc def", "日本語のテキスト", "<b>太字</b> と <color=#ff0000>色</color>", "長い行 long line that may wrap around the box many times over", "改行\nあり\n3 行" };
        int n = 0, bad = 0;
        var first = new StringBuilder();
        foreach (int size in new[] { 0, 12, 20, 33 })
            foreach (bool wrap in new[] { false, true })
                foreach (bool rich in new[] { false, true })
                    foreach (var t in texts)
                    {
                        var st = new GUIStyle { fontSize = size, wordWrap = wrap, richText = rich };
                        st.padding.left = 3;
                        st.padding.top = 2;
                        var c = new GUIContent(t);
                        n++;
                        var real = st.CalcSize(c);
                        var mine = st.CalcSizeWithConstraints(c, Vector2.zero);
                        if (real != mine && bad++ < 5) first.Append($" [{size}/{wrap}/{rich} \"{t}\": 本物 {real} / 代わり {mine}]");
                    }
        return $"{n} 件中 {bad} 件違う{first}";
#endif
    }

    static string LineHeightCheck()
    {
#if ANDROID
        return ImguiCompat.LineHeight(new GUIStyle { fontSize = 20 }).ToString("F1");
#else
        int n = 0, bad = 0;
        var first = new StringBuilder();
        foreach (int size in new[] { 0, 9, 12, 16, 20, 22, 33, 48 })
            foreach (int pad in new[] { 0, 4 })
            {
                var st = new GUIStyle { fontSize = size, wordWrap = true };
                st.padding.top = pad;
                st.padding.bottom = pad;
                n++;
                float real = st.lineHeight;
                var p = st.padding;
                float mine = ImguiCompat.LineHeightManual(st);
                if (real != mine && bad++ < 5) first.Append($" [{size}/{pad}: 本物 {real} / 代わり {mine}]");
            }
        return $"{n} 件中 {bad} 件違う{first}";
#endif
    }

    // 今の場面にある当たり判定の全部で、近い点を本物と自前の計算で比べる
    static string ClosestPointCheck()
    {
        var all = UnityEngine.Object.FindObjectsOfType<Collider2D>();
        if (all == null || all.Length == 0) return "当たり判定が無い (ロビーか試合の中で回す)";
        int n = 0, bad = 0;
        var first = new StringBuilder();
        var rnd = new System.Random(5);
        foreach (var c in all)
        {
            if (!c || !c.enabled || !c.gameObject.activeInHierarchy) continue;
            var b = c.bounds;
            for (int i = 0; i < 6; i++)
            {
                var p = new Vector2(b.min.x - 1f + (float)rnd.NextDouble() * (b.size.x + 2f), b.min.y - 1f + (float)rnd.NextDouble() * (b.size.y + 2f));
                var mine = Physics2DCompat.ClosestPointManual(c, p);
                n++;
#if !ANDROID
                var real = c.ClosestPoint(p);
                // 物理の形は縁に少しの厚み (多角形の半径) を持つので、1 cm 程度の差は同じとみなす
                if ((real - mine).magnitude > 0.02f && bad++ < 5) first.Append($" [{c.GetIl2CppType().Name} {c.name}: 本物 {real} / 自前 {mine}]");
#endif
            }
        }
#if ANDROID
        return $"{n} 点を例外なく計算した";
#else
        return $"{n} 点中 {bad} 点が 0.02 より離れた{first}";
#endif
    }

    // 1 回あたりの時間 (本物と自前)
    static string Bench()
    {
        const int N = 20000;
        var sw = Stopwatch.StartNew();
        uint sink = 0;
        for (int i = 0; i < N; i++) { HtmlColor.TryParse("#8AB4F8", out var c); sink += HtmlColor.Pack(c); }
        double mineParse = sw.Elapsed.TotalMilliseconds * 1e6 / N;
        sw.Restart();
        for (int i = 0; i < N; i++) sink += (uint)HtmlColor.ToRgb(new Color(0.2f, 0.4f, 0.6f)).Length;
        double mineWrite = sw.Elapsed.TotalMilliseconds * 1e6 / N;
        var r = $"自前 TryParse {mineParse:F0}ns ToRgb {mineWrite:F0}ns";
#if !ANDROID
        sw.Restart();
        for (int i = 0; i < N; i++) { ColorUtility.TryParseHtmlString("#8AB4F8", out var c); sink += (uint)(c.r * 255); }
        double realParse = sw.Elapsed.TotalMilliseconds * 1e6 / N;
        sw.Restart();
        for (int i = 0; i < N; i++) sink += (uint)ColorUtility.ToHtmlStringRGB(new Color(0.2f, 0.4f, 0.6f)).Length;
        double realWrite = sw.Elapsed.TotalMilliseconds * 1e6 / N;
        r += $" / Unity TryParse {realParse:F0}ns ToHtmlStringRGB {realWrite:F0}ns";
#endif
        return r + (sink == 1 ? "" : "");
    }

#if !ANDROID
    // 本物の setter で 2 回違う値を入れ、変わったバイトの位置を並べる (欄の並びを調べる)
    static unsafe string StyleProbe()
    {
        var s = new GUIStyle();
        byte* p = (byte*)s.m_Ptr;
        var sb = new StringBuilder();
        void Probe(string name, Action a, Action b)
        {
            var before = new byte[1024];
            a();
            for (int i = 0; i < 1024; i++) before[i] = p[i];
            b();
            sb.Append(name).Append('@');
            for (int i = 0; i < 1024; i++) if (p[i] != before[i]) sb.Append(i).Append(',');
            sb.Append(' ');
        }
        Probe("fontSize", () => s.fontSize = 11, () => s.fontSize = 0x1234);
        Probe("fontStyle", () => s.fontStyle = FontStyle.Normal, () => s.fontStyle = FontStyle.BoldAndItalic);
        Probe("alignment", () => s.alignment = TextAnchor.UpperLeft, () => s.alignment = TextAnchor.LowerRight);
        Probe("wordWrap", () => s.wordWrap = false, () => s.wordWrap = true);
        Probe("richText", () => s.richText = false, () => s.richText = true);
        Probe("clipping", () => s.clipping = TextClipping.Overflow, () => s.clipping = TextClipping.Clip);
        Probe("imagePosition", () => s.imagePosition = ImagePosition.ImageLeft, () => s.imagePosition = ImagePosition.TextOnly);
        Probe("contentOffset", () => s.contentOffset = Vector2.zero, () => s.contentOffset = new Vector2(3, 5));
        Probe("fixedWidth", () => s.fixedWidth = 0, () => s.fixedWidth = 12.5f);
        Probe("fixedHeight", () => s.fixedHeight = 0, () => s.fixedHeight = 12.5f);
        Probe("stretchWidth", () => s.stretchWidth = false, () => s.stretchWidth = true);
        Probe("stretchHeight", () => s.stretchHeight = false, () => s.stretchHeight = true);
        return sb.ToString();
    }
#endif

    static string Show(string s) => s == null ? "null" : s.Replace("\0", "\\0");
}
