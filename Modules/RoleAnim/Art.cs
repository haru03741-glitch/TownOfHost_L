using System.Collections.Generic;
using System.Globalization;
using System.IO;
using TownOfHostL.Modules;
using UnityEngine;

namespace TownOfHostL.Modules.RoleAnim;

/// <summary>
/// 舞台の絵。1 枚の大きい絵 (art.png) と、どこに何があるかの表 (art.txt: 名前 左 上 幅 高さ 軸x 軸y) から、使う分だけ切り出す。
/// 体の絵は 2 枚組で、「idle」が体の色を付ける方、「idle'」が目と白い所
/// </summary>
internal static class Art
{
    internal sealed class Pic
    {
        public int X, Y, W, H;
        /// <summary>軸 (左上から)</summary>
        public float Px, Py;
        public Texture2D Tex, Flip;
    }

    private static readonly Dictionary<string, Pic> pics = new();
    private static readonly Dictionary<string, Texture2D> made = new();
    private static byte[] sheet;
    private static int sheetW, sheetH;

    // 文はビルドで gzip にしてある (packs/Gzip.targets)
    private static Stream Open(string name) => typeof(Art).Assembly.GetManifestResourceStream(name + ".gz") is { } gz
        ? new System.IO.Compression.GZipStream(gz, System.IO.Compression.CompressionMode.Decompress) : typeof(Art).Assembly.GetManifestResourceStream(name);

    public static string ReadText(string name)
    {
        using var s = Open(name);
        if (s == null) return "";
        using var r = new StreamReader(s);
        return r.ReadToEnd();
    }

    private static void Load()
    {
        if (pics.Count == 0)
            foreach (var line in ReadText("art.txt").Split('\n'))
            {
                var p = line.Trim().Split(' ');
                if (p.Length < 7) continue;
                pics[p[0]] = new Pic { X = int.Parse(p[1]), Y = int.Parse(p[2]), W = int.Parse(p[3]), H = int.Parse(p[4]), Px = float.Parse(p[5], CultureInfo.InvariantCulture), Py = float.Parse(p[6], CultureInfo.InvariantCulture) };
            }
        if (sheet != null) return;
        using var s = Open("art.png");
        using var ms = new MemoryStream();
        s.CopyTo(ms);
        var tex = new Texture2D(2, 2, TextureFormat.RGBA32, false);
        ImageConversion.LoadImage(tex, ms.ToArray(), false);
        sheetW = tex.width; sheetH = tex.height;
        var px = tex.GetPixels32();
        sheet = new byte[sheetW * sheetH * 4];
        for (int i = 0; i < sheetW * sheetH; i++)
        {
            var c = px[i];
            sheet[i * 4] = c.r; sheet[i * 4 + 1] = c.g; sheet[i * 4 + 2] = c.b; sheet[i * 4 + 3] = c.a;
        }
        Object.Destroy(tex);
    }

    public static Pic Get(string name)
    {
        if (sheet == null) Load();
        return pics.GetValueOrDefault(name);
    }

    public static Texture2D Tex(Pic p, bool flip)
    {
        ref var tex = ref flip ? ref p.Flip : ref p.Tex;
        if (tex) return tex;
        var px = new Color32[p.W * p.H];
        for (int y = 0; y < p.H; y++)
            for (int x = 0; x < p.W; x++)
            {
                // 絵の行は下から
                int at = ((sheetH - 1 - (p.Y + p.H - 1 - y)) * sheetW + p.X + (flip ? p.W - 1 - x : x)) * 4;
                px[y * p.W + x] = new Color32(sheet[at], sheet[at + 1], sheet[at + 2], sheet[at + 3]);
            }
        return tex = Make(px, p.W, p.H);
    }

    private static Texture2D Make(Color32[] px, int w, int h)
    {
        var t = new Texture2D(w, h, TextureFormat.RGBA32, false) { hideFlags = HideFlags.HideAndDontSave, filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp };
        t.SetPixels32(px);
        t.Apply(false, true);
        return t;
    }

    /// <summary>その場で作る絵 (丸・矢印・暗がり)。塗りつぶしだけで、光やぼかしは付けない</summary>
    public static Texture2D Shape(string name)
    {
        if (made.TryGetValue(name, out var t) && t) return t;
        const int n = 64;
        var px = new Color32[n * n];
        for (int y = 0; y < n; y++)
            for (int x = 0; x < n; x++)
            {
                float u = (x + .5f) / n * 2 - 1, v = (y + .5f) / n * 2 - 1, d = Mathf.Sqrt(u * u + v * v), a;
                byte c = 255;
                switch (name)
                {
                    case "disc": a = Mathf.Clamp01((.97f - d) * n / 2); break;
                    case "ring": a = Mathf.Clamp01((.97f - d) * n / 2) * Mathf.Clamp01((d - .86f) * n / 2); break;
                    case "hole": a = Mathf.Clamp01((d - .82f) * n / 2 + .5f); break; // 暗がりの、丸く見える所
                    case "arrow" or "arrowl" or "arrowd": // 右向き (arrowl は左、arrowd は下向き)。黒いふちの付いた矢印
                        {
                            if (name == "arrowl") u = -u;
                            if (name == "arrowd") (u, v) = (-v, u);
                            float head = u > -.05f ? Mathf.Abs(v) + u - .82f : 9f, body = u <= .1f ? Mathf.Max(Mathf.Abs(v) - .24f, -u - .78f) : 9f;
                            float e = Mathf.Min(head, body);
                            a = Mathf.Clamp01((.12f - e) * n / 2); c = (byte)(e < .0f ? 255 : 20);
                            break;
                        }
                    default: a = 1; break;
                }
                px[y * n + x] = new Color32(c, c, c, (byte)(a * 255));
            }
        return made[name] = Make(px, n, n);
    }

    public static void Release()
    {
        sheet = null;
        foreach (var p in pics.Values) { Drop(ref p.Tex); Drop(ref p.Flip); }
        foreach (var k in new List<string>(made.Keys)) { var t = made[k]; Drop(ref t); }
        made.Clear();
    }

    private static void Drop(ref Texture2D t)
    {
        if (!t) { t = null; return; }
        ImguiTex.Forget(t);
        Object.Destroy(t);
        t = null;
    }
}
