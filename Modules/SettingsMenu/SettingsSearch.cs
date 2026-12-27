// Based on https://github.com/haru03741-glitch/More-Roles-Plus src/Options/RoleSearch.cs (GPL-3.0),
// which is based on https://github.com/waffle-ful/Aeterna-End-K-not Modules/OptionSearch.cs (GPL-3.0)
using System;
using System.Collections.Generic;
using System.Text;
using TownOfHostL.SettingsUI;

namespace TownOfHostL;

public static class SettingsSearch
{
    private static readonly Dictionary<MenuOpt, string> Cache = new();

    public static void ClearCache() => Cache.Clear();

    public static string Normalize(string s) => Normalize(s, true);

    private static string Normalize(string s, bool foldKana) => Normalize(s, foldKana, null);

    private static string Normalize(string s, bool foldKana, List<int> map)
    {
        if (string.IsNullOrEmpty(s)) return "";
        var sb = new StringBuilder(s.Length);
        for (int i = 0; i < s.Length; i++)
        {
            char c = s[i];
            if (c >= '！' && c <= '～') c = (char)(c - 0xFEE0);
            else if (foldKana && c >= 'ァ' && c <= 'ヶ') c = (char)(c - 0x60);
            if (c == ' ' || c == '　' || c == '・' || c == '･' || c == '\t') continue;
            sb.Append(char.ToLowerInvariant(c));
            map?.Add(i);
        }
        return sb.ToString();
    }

    public static string Mark(string plain, string[] tokens, string color)
    {
        if (string.IsNullOrEmpty(plain) || tokens.Length == 0) return null;
        var hit = new bool[plain.Length];
        bool any = false;
        var map = new List<int>(plain.Length);
        foreach (bool fold in new[] { true, false })
        {
            map.Clear();
            string n = Normalize(plain, fold, map);
            foreach (var t in tokens)
            {
                for (int at = n.IndexOf(t, StringComparison.Ordinal); at >= 0; at = n.IndexOf(t, at + t.Length, StringComparison.Ordinal))
                {
                    for (int k = at; k < at + t.Length; k++) hit[map[k]] = true;
                    any = true;
                }
            }
        }
        if (!any) return null;
        var sb = new StringBuilder(plain.Length + 32);
        for (int i = 0; i < plain.Length; i++)
        {
            if (hit[i] && (i == 0 || !hit[i - 1])) sb.Append("<color=").Append(color).Append("><u>");
            sb.Append(plain[i]);
            if (hit[i] && (i == plain.Length - 1 || !hit[i + 1])) sb.Append("</u></color>");
        }
        return sb.ToString();
    }

    private static bool HasKatakana(string s)
    {
        foreach (char c in s)
            if (c >= 'ァ' && c <= 'ヶ') return true;
        return false;
    }

    public static string[] Tokens(string query)
    {
        if (string.IsNullOrWhiteSpace(query)) return Array.Empty<string>();
        var parts = query.Split(new[] { ' ', '　', '\t' }, StringSplitOptions.RemoveEmptyEntries);
        var list = new List<string>(parts.Length);
        foreach (var p in parts)
        {
            string n = Normalize(p, !HasKatakana(p));
            if (n.Length > 0) list.Add(n);
        }
        return list.ToArray();
    }

    public static string Haystack(string text) => Normalize(text, true) + "\n" + Normalize(text, false);

    public static string Haystack(MenuOpt opt)
    {
        if (Cache.TryGetValue(opt, out var hay)) return hay;
        hay = Haystack(opt.PlainLabel + "\n" + PlainWords.OldNames(opt.PlainLabel) + "\n" + (opt.Item != null ? opt.Item.Name : ""));
        Cache[opt] = hay;
        return hay;
    }

    public static bool AllIn(string[] tokens, string hay)
    {
        foreach (var t in tokens)
            if (!hay.Contains(t, StringComparison.Ordinal)) return false;
        return true;
    }

    public static bool AnyIn(string[] tokens, string hay)
    {
        foreach (var t in tokens)
            if (hay.Contains(t, StringComparison.Ordinal)) return true;
        return false;
    }
}
