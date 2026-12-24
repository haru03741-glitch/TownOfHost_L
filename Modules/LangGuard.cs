using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using TownOfHostL.Roles.Core;

namespace TownOfHostL.Modules;

/// <summary>
/// 遊ぶ人が書き換えた文 (Language フォルダ・設定画面の「文の書き換え」) を、使う前に確かめる。
/// 文には {0} のように値をはめる所があり、書き間違えると string.Format が例外を投げる。試合の始まり (イントロ) などで起きると
/// ホストの処理が途中で止まり、全員が真っ暗のまま「ホストとの接続が切れました」になる。長すぎる文も、送れずに届かない。
/// だから、合わない文は使わずに元の文のままにする
/// </summary>
public static class LangGuard
{
    /// <summary>使えない理由。訳は読み込みが終わってから引く (読み込みの途中で引くと、まだ無い訳を待ち続ける)</summary>
    public sealed record Reason(string Text, object Arg = null)
    {
        public override string ToString() => string.Format(Translator.GetString(Text), Arg);
    }

    private const int NameBytes = 120, TitleBytes = 150, TextBytes = 400;

    private static readonly Regex Slot = new(@"\{(\d{1,2})([,:][^{}]*)?\}", RegexOptions.CultureInvariant);
    private static readonly string[] Pairs = { "color", "size", "b", "i", "u", "s" };

    /// <summary>値をはめる所 ({0} など)。string.Format で読めない文なら null</summary>
    private static List<(int n, string all)> Slots(string s)
    {
        var rest = s.Replace("{{", "").Replace("}}", "");
        var list = Slot.Matches(rest).Select(m => (int.Parse(m.Groups[1].Value), m.Value)).ToList();
        return Slot.Replace(rest, "").IndexOfAny(new[] { '{', '}' }) >= 0 ? null : list;
    }

    /// <summary>文に残しておかないといけない所の一覧 (書き換える画面の案内に出す)</summary>
    public static string SlotsOf(string original)
        => Slots(original) is { Count: > 0 } s ? string.Join(" ", s.Select(x => x.all).Distinct()) : "";

    public static bool IsRoleName(string key) => Enum.TryParse<CustomRoles>(key, out _) && !char.IsDigit(key[0]);

    /// <summary>送れる長さ (バイト)</summary>
    public static int MaxBytes(string key, string original)
    {
        int b = Encoding.UTF8.GetByteCount(original);
        if (IsRoleName(key)) return Math.Max(NameBytes, b);
        return key.Contains("Title", StringComparison.Ordinal) ? Math.Max(TitleBytes, b * 2) : Math.Max(TextBytes, b * 3);
    }

    /// <summary>text を直せる所は直す。使えない文なら false (why に理由)</summary>
    /// <param name="originals">元の文 (今の言語の物を先頭に、日本語・英語)</param>
    public static bool Check(string key, IReadOnlyList<string> originals, ref string text, out Reason why)
    {
        why = null;
        if (originals.Count == 0) return true;
        var original = originals[0];
        var sb = new StringBuilder(text.Length);
        foreach (char c in text) if (c is '\n' or '\t' || !char.IsControl(c)) sb.Append(c);
        text = sb.ToString();
        // 1 行の役職名などに改行が入ると、名前の行がずれる
        if (IsRoleName(key) && !original.Contains('\n')) text = text.Replace("\n", " ").Trim();

        var allowed = new HashSet<string>();
        bool formatted = true;
        foreach (var o in originals)
        {
            if (Slots(o) is not { } slots) { formatted = false; break; }   // {name} のように名前で書く文は string.Format に通らない
            foreach (var (n, all) in slots) { allowed.Add(all); allowed.Add("{" + n + "}"); }
        }
        if (formatted)
        {
            if (Slots(text) is not { } mine) { why = new("LangGuard.Brace", "{ }"); return false; }
            var bad = mine.FirstOrDefault(x => !allowed.Contains(x.all));
            if (bad.all != null) { why = new("LangGuard.Slot", bad.all); return false; }
        }
        // 閉じ忘れた色や大きさは、後ろの文にまで付くので閉じる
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
