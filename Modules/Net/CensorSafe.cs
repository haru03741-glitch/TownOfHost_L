using System;
using System.Collections.Generic;

namespace TownOfHostL.Modules.Net;

public static class CensorSafe
{
    const string Cut = "</i>", CutInItalic = "<b></b>";
    const int MaxRounds = 9, CacheMax = 1500, FailMax = 3;

    static readonly Dictionary<string, string> cache = new();
    static int skip, fails;

    sealed class SkipScope : IDisposable
    {
        bool done;
        public void Dispose()
        {
            if (done) return;
            done = true;
            skip--;
        }
    }

    public static IDisposable PlayerWords()
    {
        skip++;
        return new SkipScope();
    }

    public static string Pack(string text)
    {
        if (skip > 0 || fails >= FailMax || string.IsNullOrEmpty(text) || text.Length < 2) return text;
        if (cache.TryGetValue(text, out var made)) return made;
        try { made = Make(text); }
        catch (Exception e)
        {
            fails++;
            Logger.Warn($"伏字よけに失敗: {e.Message}", nameof(CensorSafe));
            return text;
        }
        if (cache.Count >= CacheMax) cache.Clear();
        return cache[text] = made;
    }

    static string Make(string text)
    {
        if (BlockedWords.SkipList == null) return text;
        if (text.Contains('乳') && BlockedWords.CensorWords(text, false) != text) text = text.Replace("牛乳", "ミルク");
        string cut = text.Contains("<i>", StringComparison.OrdinalIgnoreCase) ? CutInItalic : Cut;
        for (int round = 0; round < MaxRounds; round++)
        {
            var masked = BlockedWords.CensorWords(text, false);
            if (masked == null || masked == text) break;
            text = CutRuns(text, masked, cut, round % 3);
        }
        return text;
    }

    static string CutRuns(string text, string masked, string cut, int where)
    {
        int len = Math.Min(text.Length, masked.Length);
        var inTag = TagMap(text);
        var at = new List<int>();
        for (int i = 0; i < len; i++)
        {
            if (text[i] == masked[i]) continue;
            int end = i;
            while (end < len && text[end] != masked[end]) end++;
            if (end - i > 1)
            {
                int want = where switch { 1 => (i + end) / 2, 2 => end - 1, _ => i + 1 };
                int pos = -1;
                for (int d = 0; d < end - i && pos < 0; d++)
                {
                    if (Can(want + d)) pos = want + d;
                    else if (Can(want - d)) pos = want - d;
                }
                if (pos >= 0) at.Add(pos);
                bool Can(int p) => p > i && p < end && !inTag[p] && !char.IsLowSurrogate(text[p]) && string.CompareOrdinal(text, p, cut, 0, cut.Length) != 0;
            }
            i = end - 1;
        }
        if (at.Count == 0) return text;
        var sb = new System.Text.StringBuilder(text.Length + at.Count * 7);
        int from = 0;
        foreach (int p in at)
        {
            sb.Append(text, from, p - from).Append(cut);
            from = p;
        }
        return sb.Append(text, from, text.Length - from).ToString();
    }

    static bool[] TagMap(string text)
    {
        var map = new bool[text.Length];
        for (int i = 0; i < text.Length; i++)
        {
            if (text[i] != '<' || !LooksLikeTag(text, i)) continue;
            int end = text.IndexOf('>', i);
            for (int k = i + 1; k <= end; k++) map[k] = true;
            i = end;
        }
        return map;
    }

    static bool LooksLikeTag(string text, int at)
    {
        int end = text.IndexOf('>', at);
        if (end < 0 || end - at < 2 || end - at > 80) return false;
        char c = text[at + 1];
        return c is '/' or '#' or (>= 'a' and <= 'z') or (>= 'A' and <= 'Z');
    }
}
