using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using TownOfHostL.Roles.Core;

namespace TownOfHostL.Modules;

public static class LangGuard
{
    public sealed record Reason(string Text, object Arg = null)
    {
        public override string ToString() => string.Format(Translator.GetString(Text), Arg);
    }

    private const int NameBytes = 120, TitleBytes = 150, TextBytes = 400;

    private static readonly Regex Slot = new(@"\{(\d{1,2})([,:][^{}]*)?\}", RegexOptions.CultureInvariant);
    private static readonly string[] Pairs = { "color", "size", "b", "i", "u", "s" };

    private static List<(int n, string all)> Slots(string s)
    {
        var rest = s.Replace("{{", "").Replace("}}", "");
        var list = Slot.Matches(rest).Select(m => (int.Parse(m.Groups[1].Value), m.Value)).ToList();
        return Slot.Replace(rest, "").IndexOfAny(new[] { '{', '}' }) >= 0 ? null : list;
    }

    public static string SlotsOf(string original)
        => Slots(original) is { Count: > 0 } s ? string.Join(" ", s.Select(x => x.all).Distinct()) : "";

    public static bool IsRoleName(string key) => Enum.TryParse<CustomRoles>(key, out _) && !char.IsDigit(key[0]);

    public static int MaxBytes(string key, string original)
    {
        int b = Encoding.UTF8.GetByteCount(original);
        if (IsRoleName(key)) return Math.Max(NameBytes, b);
        return key.Contains("Title", StringComparison.Ordinal) ? Math.Max(TitleBytes, b * 2) : Math.Max(TextBytes, b * 3);
    }

    public static bool Check(string key, IReadOnlyList<string> originals, ref string text, out Reason why)
    {
        why = null;
        if (originals.Count == 0) return true;
        var original = originals[0];
        var sb = new StringBuilder(text.Length);
        foreach (char c in text) if (c is '\n' or '\t' || !char.IsControl(c)) sb.Append(c);
        text = sb.ToString();
        if (IsRoleName(key) && !original.Contains('\n')) text = text.Replace("\n", " ").Trim();

        var allowed = new HashSet<string>();
        bool formatted = true;
        foreach (var o in originals)
        {
            if (Slots(o) is not { } slots) { formatted = false; break; }
            foreach (var (n, all) in slots) { allowed.Add(all); allowed.Add("{" + n + "}"); }
        }
        if (formatted)
        {
            if (Slots(text) is not { } mine) { why = new("LangGuard.Brace", "{ }"); return false; }
            var bad = mine.FirstOrDefault(x => !allowed.Contains(x.all));
            if (bad.all != null) { why = new("LangGuard.Slot", bad.all); return false; }
        }
        foreach (var tag in Pairs)
        {
            int open = Open(text, tag) - Open(original, tag);
            for (; open > 0; open--) text += $"</{tag}>";
        }
        int max = MaxBytes(key, original), bytes = Encoding.UTF8.GetByteCount(text);
        if (bytes > max) { why = new("LangGuard.Long", (bytes - max + 2) / 3); return false; }
        return true;
    }

    private static int Open(string s, string tag)
        => Regex.Matches(s, $@"<{tag}(=[^<>]*)?>", RegexOptions.IgnoreCase).Count - Regex.Matches(s, $"</{tag}>", RegexOptions.IgnoreCase).Count;
}
