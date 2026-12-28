using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using TownOfHostL.Platform;
using UnityEngine;

namespace TownOfHostL.Modules;

internal enum LookKind { Ui, Message }
internal enum LookField { Color, Percent, Text, Choice, Toggle, Image }

internal sealed class LookPart
{
    public string Key;
    public LookField Type;
    public int Min, Max, Normal = 100;
    public string[] Choices;
    public bool Shared;
}

internal sealed class LookDesign
{
    public LookKind Kind;
    public string Name = "";
    public bool Builtin;
    public readonly Dictionary<string, string> Values = new();

    public Color? Color(string key) => Values.TryGetValue(key, out var v) && HtmlColor.TryParse(v, out var c) ? c : null;
    public int Number(string key) => Looks.Part(Kind, key) is not { } p ? 100 : Values.TryGetValue(key, out var v) && int.TryParse(v, out var n) ? Math.Clamp(n, p.Min, p.Max) : p.Normal;
    public string Text(string key) => Values.TryGetValue(key, out var v) ? v : "";
    public bool Flag(string key) => Text(key) == "1";
    public void Put(string key, string value)
    {
        if (string.IsNullOrEmpty(value)) Values.Remove(key);
        else Values[key] = value;
    }

    public LookDesign Copy(string name)
    {
        var d = new LookDesign { Kind = Kind, Name = name };
        foreach (var (k, v) in Values) d.Values[k] = v;
        return d;
    }

    public string Code => Looks.Tag + (Kind == LookKind.Ui ? "UI" : "MSG") + ";" + Uri.EscapeDataString(Name) + string.Concat(Values.Select(v => ";" + v.Key + "=" + Uri.EscapeDataString(v.Value)));
}

internal static class Looks
{
    public const string Tag = "TOHLOOK1-";
    public const int NameMax = 20, TitleMax = 24, MineMax = 60;
    private const string LogTag = "Looks";
    private static string FilePath => Path.Combine(Environment.CurrentDirectory, "TOHL_DATA", "looks.txt");

    public static readonly LookPart[] UiParts =
    {
        new() { Key = "base", Type = LookField.Color },
        new() { Key = "button", Type = LookField.Color },
        new() { Key = "line", Type = LookField.Color },
        new() { Key = "ink", Type = LookField.Color },
        new() { Key = "head", Type = LookField.Color },
        new() { Key = "round", Type = LookField.Percent, Min = 0, Max = 200 },
        new() { Key = "alpha", Type = LookField.Percent, Min = 50, Max = 100 },
        new() { Key = "size", Type = LookField.Percent, Min = 80, Max = 125 },
        new() { Key = "winimg", Type = LookField.Image },
        new() { Key = "imgalpha", Type = LookField.Percent, Min = 10, Max = 100 },
        new() { Key = "btnimg", Type = LookField.Image },
        new() { Key = "panelimg", Type = LookField.Image },
    };
    public static readonly string[] Frames = { "std", "kakko", "dash", "square", "diamond", "plain" };
    public static readonly LookPart[] MessageParts =
    {
        new() { Key = "title", Type = LookField.Text, Shared = true },
        new() { Key = "frame", Type = LookField.Choice, Choices = Frames, Shared = true },
        new() { Key = "color", Type = LookField.Color, Shared = true },
        new() { Key = "color2", Type = LookField.Color, Shared = true },
        new() { Key = "bold", Type = LookField.Toggle, Shared = true },
        new() { Key = "italic", Type = LookField.Toggle, Shared = true },
        new() { Key = "ink", Type = LookField.Color },
        new() { Key = "size", Type = LookField.Percent, Min = 80, Max = 130 },
    };
    public static LookPart[] PartsOf(LookKind kind) => kind == LookKind.Ui ? UiParts : MessageParts;
    public static LookPart Part(LookKind kind, string key) => PartsOf(kind).FirstOrDefault(p => p.Key == key);

    private static LookDesign Make(LookKind kind, string key, params (string, string)[] values)
    {
        var d = new LookDesign { Kind = kind, Name = key, Builtin = true };
        foreach (var (k, v) in values) d.Values[k] = v;
        return d;
    }

    private static readonly LookDesign[] Ready =
    {
        Make(LookKind.Ui, "Std"),
        Make(LookKind.Ui, "Night", ("base", "#0b0c10"), ("button", "#23262e"), ("line", "#4a4f5c"), ("ink", "#d9dce3"), ("head", "#a9b4c8")),
        Make(LookKind.Ui, "Sea", ("base", "#082032"), ("button", "#12456b"), ("line", "#2f7ea8"), ("ink", "#e2f3fb"), ("head", "#7fd6f2")),
        Make(LookKind.Ui, "Forest", ("base", "#12211a"), ("button", "#28503a"), ("line", "#5b8f6b"), ("ink", "#eaf3e6"), ("head", "#b6dd8c")),
        Make(LookKind.Ui, "Sakura", ("base", "#2a151e"), ("button", "#6b3049"), ("line", "#c97b98"), ("ink", "#ffeaf1"), ("head", "#ffb3cb")),
        Make(LookKind.Ui, "Sunset", ("base", "#2a1712"), ("button", "#74371f"), ("line", "#c9793f"), ("ink", "#fff0e2"), ("head", "#ffc078")),
        Make(LookKind.Ui, "Paper", ("base", "#ece7db"), ("button", "#cfc6b2"), ("line", "#8c8370"), ("ink", "#2b2822"), ("head", "#7a4a1e")),
        Make(LookKind.Ui, "Clear", ("base", "#000000"), ("button", "#1f1f1f"), ("line", "#ffffff"), ("ink", "#ffffff"), ("head", "#ffff00"), ("size", "110")),
        Make(LookKind.Message, "Std"),
        Make(LookKind.Message, "Simple", ("frame", "plain"), ("color", "#8fb4ff"), ("bold", "1")),
        Make(LookKind.Message, "Calm", ("frame", "kakko"), ("color", "#5f8fd6"), ("ink", "#20242c")),
        Make(LookKind.Message, "Sakura", ("frame", "dash"), ("color", "#ff8fb4"), ("color2", "#ffc4a3"), ("ink", "#5a2b3c")),
        Make(LookKind.Message, "Sea", ("frame", "diamond"), ("color", "#4fb6e8"), ("color2", "#63e0c0"), ("ink", "#0d3a55")),
        Make(LookKind.Message, "Gold", ("frame", "square"), ("color", "#e0ac38"), ("bold", "1"), ("ink", "#4d3a10")),
    };

    private static List<LookDesign> mine;
    public static List<LookDesign> Mine => mine ??= Load();
    public static IEnumerable<LookDesign> All(LookKind kind) => Ready.Concat(Mine).Where(d => d.Kind == kind);
    public static string Label(LookDesign d) => d.Builtin ? Translator.GetString($"Look.{(d.Kind == LookKind.Ui ? "Ui" : "Msg")}.{d.Name}") : d.Name;
    private static string IdOf(LookDesign d) => (d.Builtin ? "*" : "") + d.Name;

    public static int Version { get; private set; }
    private static LookDesign ui, message, trying;

    public static LookDesign Now(LookKind kind)
    {
        if (trying != null && trying.Kind == kind) return trying;
        ref var now = ref kind == LookKind.Ui ? ref ui : ref message;
        if (now != null) return now;
        var id = (kind == LookKind.Ui ? Main.UiLook : Main.MessageLook)?.Value ?? "";
        return now = All(kind).FirstOrDefault(d => IdOf(d) == id) ?? Ready.First(d => d.Kind == kind);
    }

    public static bool InUse(LookDesign d) => trying == null && Now(d.Kind) == d;

    public static void Use(LookDesign d)
    {
        trying = null;
        if (d.Kind == LookKind.Ui) { ui = d; Main.UiLook.Value = IdOf(d); }
        else { message = d; Main.MessageLook.Value = IdOf(d); }
        Version++;
    }

    public static void Try(LookDesign d)
    {
        trying = d;
        Version++;
    }

    public static void Touch() => Version++;

    public static LookDesign Editable()
    {
        if (trying is { Kind: LookKind.Ui }) return trying;
        var now = Now(LookKind.Ui);
        if (!now.Builtin) return now;
        var d = now.Copy(FreeName(LookKind.Ui, ""));
        if (!Keep(d)) return null;
        Use(d);
        return d;
    }

    public static void Edited(LookDesign d)
    {
        if (d != trying) Save();
        Version++;
    }

    public static string FreeName(LookKind kind, string wanted, LookDesign self = null)
    {
        wanted = Clean(wanted, NameMax);
        if (wanted.Length == 0) wanted = Translator.GetString("Look.Mine");
        var name = wanted;
        for (int i = 2; Mine.Any(d => d != self && d.Kind == kind && d.Name == name); i++) name = $"{wanted} {i}";
        return name;
    }

    public static bool Keep(LookDesign d)
    {
        if (!Mine.Contains(d))
        {
            if (Mine.Count >= MineMax) return false;
            Mine.Add(d);
        }
        Save();
        return true;
    }

    public static void Replace(LookDesign old, LookDesign now)
    {
        int at = Mine.IndexOf(old);
        if (at >= 0) Mine[at] = now;
        Save();
    }

    public static void Drop(LookDesign d)
    {
        bool used = InUse(d);
        Mine.Remove(d);
        Save();
        if (used) Use(Ready.First(r => r.Kind == d.Kind));
    }

    public static string Clean(string s, int max)
    {
        s = Regex.Replace(s ?? "", @"[<>\p{C}]", " ").Trim();
        return s.Length > max ? s[..max].TrimEnd() : s;
    }

    public static LookDesign Parse(string code)
    {
        var at = (code ?? "").IndexOf(Tag, StringComparison.Ordinal);
        if (at < 0) return null;
        code = code[(at + Tag.Length)..];
        int end = code.IndexOfAny(new[] { '\r', '\n', ' ', '\t', '`' });
        if (end >= 0) code = code[..end];
        if (code.Length > 8000) return null;
        var bits = code.Split(';');
        if (bits.Length < 2 || bits[0] is not ("UI" or "MSG")) return null;
        var d = new LookDesign { Kind = bits[0] == "UI" ? LookKind.Ui : LookKind.Message };
        try
        {
            d.Name = Clean(Uri.UnescapeDataString(bits[1]), NameMax);
            foreach (var bit in bits.Skip(2))
            {
                int eq = bit.IndexOf('=');
                if (eq <= 0) continue;
                var v = Uri.UnescapeDataString(bit[(eq + 1)..]);
                if (d.Kind == LookKind.Ui && LookLayout.Allowed(bit[..eq], v)) { d.Values[bit[..eq]] = v; continue; }
                if (Part(d.Kind, bit[..eq]) is not { } part) continue;
                bool ok = part.Type switch
                {
                    LookField.Color => v.Length == 7 && HtmlColor.TryParse(v, out _),
                    LookField.Percent => int.TryParse(v, out var n) && n >= part.Min && n <= part.Max,
                    LookField.Choice => part.Choices.Contains(v),
                    LookField.Toggle => v == "1",
                    LookField.Image => LookImages.IsName(v),
                    _ => (v = Clean(v, TitleMax)).Length > 0,
                };
                if (ok) d.Values[part.Key] = v;
            }
        }
        catch (Exception e) { Logger.Warn(e.Message, LogTag); return null; }
        return d;
    }

    private static List<LookDesign> Load()
    {
        var list = new List<LookDesign>();
        try
        {
            if (File.Exists(FilePath))
                foreach (var line in File.ReadAllLines(FilePath, Encoding.UTF8))
                    if (list.Count < MineMax && Parse(line) is { } d && d.Name.Length > 0 && !list.Any(x => x.Kind == d.Kind && x.Name == d.Name)) list.Add(d);
        }
        catch (Exception e) { Logger.Exception(e, LogTag); }
        return list;
    }

    private static void Save()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(FilePath));
            var tmp = FilePath + ".tmp";
            File.WriteAllLines(tmp, Mine.Select(d => d.Code), new UTF8Encoding(false));
            File.Move(tmp, FilePath, true);
        }
        catch (Exception e) { Logger.Exception(e, LogTag); }
    }

    public static string Hex(Color c)
    {
        Color32 b = c;
        return $"#{b.r:x2}{b.g:x2}{b.b:x2}";
    }
    public static float Lum(Color c) => c.r * 0.299f + c.g * 0.587f + c.b * 0.114f;
    public static Color TextOn(Color ground, Color? wanted) =>
        wanted is { } w && Mathf.Abs(Lum(w) - Lum(ground)) > 0.3f ? w : Lum(ground) > 0.5f ? new Color(0.1f, 0.1f, 0.11f) : Color.white;
    public static Color Shift(Color c, float by)
    {
        if (Lum(c) > 0.5f) by = -by;
        return new Color(Mathf.Clamp01(c.r + by), Mathf.Clamp01(c.g + by), Mathf.Clamp01(c.b + by), c.a);
    }

    private static int uiVersion = -1;
    private static Color? uiBase, uiButton, uiLine, uiInk;
    private static string uiButtonImage = "";
    private static float uiRound = 1f;

    private static Color Dim(Color c)
    {
        float lum = Lum(c);
        return lum <= 0.3f ? c : new Color(c.r * 0.3f / lum, c.g * 0.3f / lum, c.b * 0.3f / lum, 1f);
    }

    private static void Sync()
    {
        if (uiVersion == Version) return;
        uiVersion = Version;
        var d = Now(LookKind.Ui);
        uiBase = d.Color("base") is { } b ? Dim(b) : null;
        uiButton = d.Color("button") is { } n ? Dim(n) : null;
        uiLine = d.Color("line");
        uiInk = d.Color("ink") is { } i ? Lum(i) >= 0.6f ? i : Color.Lerp(i, Color.white, 0.75f) : null;
        uiRound = d.Number("round") / 100f;
        uiButtonImage = d.Text("btnimg");
    }

    public static Color Base(Color c) => Dim(c);
    public static Sprite ButtonImage { get { Sync(); return uiButtonImage.Length > 0 ? LookImages.Sliced(uiButtonImage) : null; } }
    public static float Round { get { Sync(); return uiRound; } }

    public static Color Fill(Color c, bool button = false)
    {
        Sync();
        if ((button ? uiButton ?? uiBase : uiBase) is not { } to || c.a <= 0f) return c;
        Color.RGBToHSV(c, out _, out var s, out var v);
        if (v > 0.42f || s >= 0.6f && v >= 0.2f) return c;
        var r = Shift(to, button && uiButton != null ? (v - 0.2f) * 0.4f : (v - 0.1f) * 0.8f);
        r.a = c.a;
        return r;
    }

    public static Color Line(Color c)
    {
        Sync();
        if (uiLine is not { } to || c.a <= 0f) return c;
        Color.RGBToHSV(c, out _, out var s, out var v);
        if (s > 0.35f || v > 0.75f || v < 0.12f) return c;
        to.a = c.a;
        return to;
    }

    public static Color Ink(Color c)
    {
        Sync();
        if (uiInk is not { } to) return c;
        Color.RGBToHSV(c, out _, out var s, out var v);
        if (s > 0.25f || v < 0.6f) return c;
        return new Color(to.r * v, to.g * v, to.b * v, c.a);
    }

    private static readonly Regex Decor = new(@"[【】=＝]+", RegexOptions.Compiled);

    public static bool TitleChanged(LookDesign d) => d.Values.Keys.Any(k => Part(LookKind.Message, k)?.Shared == true);

    public static string TitleOf(LookDesign d, string packColor = null)
    {
        var word = Clean(d.Text("title"), TitleMax);
        var full = Translator.GetString("DefaultSystemMessageTitle");
        if (word.Length == 0) word = Decor.Replace(full, " ").Trim();
        var text = d.Text("frame") switch
        {
            "kakko" => $"【{word}】",
            "dash" => $"― {word} ―",
            "square" => $"■ {word}",
            "diamond" => $"◆ {word} ◆",
            "plain" => word,
            _ => $"【===== {word} =====】",
        };
        var from = d.Color("color") ?? HtmlColor.Parse(packColor ?? "#aaaaff", Color.white);
        if (d.Color("color2") is { } to)
        {
            int parts = Math.Min(8, text.Length);
            var sb = new StringBuilder();
            for (int i = 0; i < parts; i++)
            {
                int a = text.Length * i / parts, b = text.Length * (i + 1) / parts;
                sb.Append($"<{Hex(Color.Lerp(from, to, parts < 2 ? 0f : i / (parts - 1f)))}>").Append(text[a..b]).Append("</color>");
            }
            text = sb.ToString();
        }
        else text = $"<{Hex(from)}>{text}</color>";
        if (d.Flag("bold")) text = $"<b>{text}</b>";
        if (d.Flag("italic")) text = $"<i>{text}</i>";
        return text;
    }
}
