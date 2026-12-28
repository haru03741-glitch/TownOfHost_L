using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEngine;

namespace TownOfHostL.Modules;

internal static class LookImages
{
    private const long MaxBytes = 12_000_000;
    private const int MaxSide = 4096, MaxFiles = 200;
    private const string LogTag = "LookImages";
    public static string Dir => Path.Combine(Environment.CurrentDirectory, "TOHL_DATA", "LookImages");

    private static readonly Dictionary<string, Texture2D> Textures = new();
    private static readonly Dictionary<string, Sprite> Sprites = new();
    private static readonly HashSet<string> Failed = new();

    public static bool IsName(string s) => !string.IsNullOrEmpty(s) && s.Length <= 80 && s.IndexOfAny(Path.GetInvalidFileNameChars()) < 0 && s.IndexOfAny(new[] { '/', '\\', '<', '>', '|' }) < 0
        && Path.GetExtension(s).ToLowerInvariant() is ".png" or ".jpg" or ".jpeg";

    public static string[] Files()
    {
        try
        {
            Directory.CreateDirectory(Dir);
            return Directory.GetFiles(Dir).Select(Path.GetFileName).Where(IsName).OrderBy(f => f, StringComparer.OrdinalIgnoreCase).Take(MaxFiles).ToArray();
        }
        catch (Exception e) { Logger.Warn(e.Message, LogTag); return Array.Empty<string>(); }
    }

    public static bool OpenFolder()
    {
        try
        {
            Directory.CreateDirectory(Dir);
            System.Diagnostics.Process.Start("explorer.exe", "\"" + Dir + "\"");
            return true;
        }
        catch (Exception e) { Logger.Warn(e.Message, LogTag); return false; }
    }

    public static Texture2D Texture(string name)
    {
        if (!IsName(name) || Failed.Contains(name)) return null;
        if (Textures.TryGetValue(name, out var t) && t) return t;
        try
        {
            var path = Path.Combine(Dir, name);
            if (!File.Exists(path)) { Failed.Add(name); return null; }
            if (new FileInfo(path).Length > MaxBytes) throw new IOException("too large");
            t = new Texture2D(2, 2, TextureFormat.RGBA32, false) { hideFlags = HideFlags.HideAndDontSave, filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp };
            if (!ImageConversion.LoadImage(t, File.ReadAllBytes(path), true) || t.width > MaxSide || t.height > MaxSide)
            {
                UnityEngine.Object.Destroy(t);
                throw new InvalidDataException("not usable");
            }
            return Textures[name] = t;
        }
        catch (Exception e)
        {
            Failed.Add(name);
            Logger.Warn($"{name}: {e.Message}", LogTag);
            return null;
        }
    }

    private static Sprite Keep(string key, Func<Sprite> make)
    {
        if (Sprites.TryGetValue(key, out var s) && s) return s;
        s = make();
        s.hideFlags = HideFlags.HideAndDontSave;
        return Sprites[key] = s;
    }

    private static readonly Vector2 Mid = new(0.5f, 0.5f);

    public static Sprite Whole(string name) => Texture(name) is { } t ? Keep(name, () => Sprite.Create(t, new Rect(0f, 0f, t.width, t.height), Mid, 100f)) : null;

    public static Sprite Cut(string name, float aspect)
    {
        if (Texture(name) is not { } t) return null;
        return Keep($"{name}|{aspect:0.00}", () =>
        {
            float w = Mathf.Min(t.width, t.height * aspect), h = Mathf.Min(t.height, t.width / aspect);
            return Sprite.Create(t, new Rect((t.width - w) / 2f, (t.height - h) / 2f, w, h), Mid, 100f);
        });
    }

    public static Sprite Sliced(string name)
    {
        if (Texture(name) is not { } t) return null;
        return Keep(name + "|9", () =>
        {
            float edge = Mathf.Floor(Mathf.Min(t.width, t.height) / 3f);
            return Sprite.Create(t, new Rect(0f, 0f, t.width, t.height), Mid, Mathf.Max(1f, edge / 0.09f), 0, SpriteMeshType.FullRect, new Vector4(edge, edge, edge, edge));
        });
    }

    public static void Reload()
    {
        foreach (var s in Sprites.Values) if (s) UnityEngine.Object.Destroy(s);
        foreach (var t in Textures.Values) if (t) UnityEngine.Object.Destroy(t);
        Sprites.Clear();
        Textures.Clear();
        Failed.Clear();
    }
}
