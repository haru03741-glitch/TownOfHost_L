using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Reflection;
using UnityEngine;

namespace TownOfHostL.SettingsUI;

internal sealed class Footage
{
    public int W, H, Cols, Count;
    public float Fps = 20f;
    public float[] Values = Array.Empty<float>();
    public int[] Starts = Array.Empty<int>();
    private Texture2D _tex;
    private Sprite[] _frames;

    private static readonly Dictionary<string, Footage> Loaded = new();

    public static Footage Get(string name)
    {
        if (Loaded.TryGetValue(name, out var f) && (f == null || f._tex)) return f;
        f?.Release();
        f = Load(name);
        Loaded[name] = f;
        return f;
    }

    public static void KeepOnly(string name)
    {
        List<string> drop = null;
        foreach (var kv in Loaded)
            if (kv.Key != name && !Kept(kv.Key)) (drop ??= new()).Add(kv.Key);
        if (drop == null) return;
        foreach (var k in drop)
        {
            Loaded[k]?.Release();
            Loaded.Remove(k);
        }
    }

    public static void ReleaseAll()
    {
        KeepOnly(null);
    }

    private static bool Kept(string name) => name.StartsWith("mode_", StringComparison.Ordinal);

    private static Footage Load(string name)
    {
        Footage f = null;
        try
        {
            var asm = Assembly.GetExecutingAssembly();
            string head = "TownOfHost_L.Resources.Footage." + name;
            using var meta = asm.GetManifestResourceStream(head + ".txt");
            using var img = asm.GetManifestResourceStream(head + ".jpg");
            if (meta == null || img == null) return null;
            f = new Footage();
            using (var r = new StreamReader(meta))
            {
                string line;
                while ((line = r.ReadLine()) != null)
                {
                    int eq = line.IndexOf('=');
                    if (eq <= 0) continue;
                    string k = line[..eq], v = line[(eq + 1)..];
                    switch (k)
                    {
                        case "w": f.W = int.Parse(v); break;
                        case "h": f.H = int.Parse(v); break;
                        case "cols": f.Cols = int.Parse(v); break;
                        case "count": f.Count = int.Parse(v); break;
                        case "fps": f.Fps = float.Parse(v, CultureInfo.InvariantCulture); break;
                        case "values": f.Values = Array.ConvertAll(v.Split(','), s => float.Parse(s, CultureInfo.InvariantCulture)); break;
                        case "starts": f.Starts = Array.ConvertAll(v.Split(','), int.Parse); break;
                    }
                }
            }
            if (f.W <= 0 || f.H <= 0 || f.Cols <= 0 || f.Count <= 0) return null;
            using var ms = new MemoryStream();
            img.CopyTo(ms);
            f._tex = new Texture2D(2, 2, TextureFormat.RGB24, false) { name = "TohlFootage_" + name };
            bool kept = Kept(name);
            if (!ImageConversion.LoadImage(f._tex, ms.ToArray(), !kept)) { f.Release(); return null; }
            if (kept)
            {
                f._tex.Compress(false);
                f._tex.Apply(false, true);
            }
            f._tex.hideFlags |= HideFlags.DontUnloadUnusedAsset;
            f._tex.filterMode = FilterMode.Bilinear;
            f._tex.wrapMode = TextureWrapMode.Clamp;
            f._frames = new Sprite[f.Count];
            return f;
        }
        catch (Exception ex)
        {
            f?.Release();
            Logger.Error($"映像 {name} を読めませんでした: {ex.Message}", "Footage");
            return null;
        }
    }

    public Sprite Frame(int i)
    {
        if (_frames == null || !_tex) return null;
        i = ((i % Count) + Count) % Count;
        var sp = _frames[i];
        if (sp) return sp;
        int x = i % Cols * W, y = _tex.height - (i / Cols + 1) * H;
        sp = Sprite.Create(_tex, new Rect(x, y, W, H), new Vector2(0.5f, 0.5f), W);
        sp.hideFlags |= HideFlags.DontUnloadUnusedAsset;
        _frames[i] = sp;
        return sp;
    }

    public (int start, int count) ClipOf(int i)
    {
        if (Starts.Length == 0) return (0, Count);
        i = Math.Clamp(i, 0, Starts.Length - 1);
        int end = i + 1 < Starts.Length ? Starts[i + 1] : Count;
        return (Starts[i], Math.Max(end - Starts[i], 1));
    }

    public int Nearest(float v)
    {
        int best = 0;
        for (int i = 1; i < Values.Length; i++)
            if (Math.Abs(Values[i] - v) < Math.Abs(Values[best] - v)) best = i;
        return best;
    }

    private void Release()
    {
        if (_frames != null)
            foreach (var sp in _frames)
                if (sp) UnityEngine.Object.Destroy(sp);
        _frames = null;
        if (_tex) UnityEngine.Object.Destroy(_tex);
        _tex = null;
    }
}
