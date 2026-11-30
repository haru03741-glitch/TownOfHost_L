using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;

namespace TownOfHostL.Modules;

/// <summary>
/// 翻訳ファイル (Resources/Lang/&lt;言語&gt;.jsonc と、遊ぶ人が置く Language/&lt;言語&gt;.jsonc) の読み書き。
/// 中身は "キー": "訳" の並び。改行のある訳は 1 行ずつの配列 ["1 行目", "2 行目"] でも書ける。
/// // と /* */ のコメント、最後の , は自由に書いてよい。
/// tools/lang.ps1 もこのファイルをそのまま読み込んで使うので、ゲームの型には触れない。
/// </summary>
public sealed class LangFile
{
    /// <summary>訳の元になる言語。キーの一覧・並び・見出しはこのファイルに合わせる。</summary>
    public const string Master = "ja_JP";

    /// <summary>ファイル名と、本編の SupportedLangs の番号。ここにある言語はファイルを置くだけで増やせる。</summary>
    public static readonly (string Code, int Id)[] Languages =
    {
        ("en_US", 0), ("es_419", 1), ("pt_BR", 2), ("pt_PT", 3), ("ko_KR", 4), ("ru_RU", 5), ("nl_NL", 6), ("fil_PH", 7),
        ("fr_FR", 8), ("de_DE", 9), ("it_IT", 10), ("ja_JP", 11), ("es_ES", 12), ("zh_CN", 13), ("zh_TW", 14), ("ga_IE", 15),
    };

    public static string CodeOf(int id) => Languages.FirstOrDefault(l => l.Id == id).Code;

    public sealed class FormatError : Exception
    {
        public readonly int Line;
        public FormatError(int line, string message) : base($"{line} 行目: {message}") { Line = line; }
    }

    public sealed class Entry
    {
        public string Key;
        public string Value;
        public int Line;
        /// <summary>この行の前にあるコメント。空文字は空行。</summary>
        public List<string> Lead = new();
    }

    /// <summary>{ より前のコメント (翻訳した人の名前など)。</summary>
    public List<string> Head = new();
    public List<Entry> Entries = new();

    public Dictionary<string, Entry> ToMap()
    {
        var map = new Dictionary<string, Entry>(Entries.Count);
        foreach (var e in Entries) map[e.Key] = e;
        return map;
    }

    // ---- 読む ----

    public static LangFile Parse(string text) => new Parser(text).Run();

    private sealed class Parser
    {
        private readonly string s;
        private int pos;
        private int line = 1;

        public Parser(string text) => s = text;

        public LangFile Run()
        {
            var file = new LangFile();
            if (s.Length > 0 && s[0] == '﻿') pos++;
            SkipSpace(file.Head);
            Expect('{');
            while (true)
            {
                var entry = new Entry();
                SkipSpace(entry.Lead);
                if (Peek() == '}') break;
                entry.Line = line;
                if (Peek() != '"') throw Error("\"キー\" がありません。前の行の書き方も見てください");
                entry.Key = ReadString();
                if (entry.Key.Length == 0) throw Error("キーが空です");
                SkipSpace(null);
                Expect(':');
                SkipSpace(null);
                entry.Value = Peek() == '[' ? ReadLines() : Peek() == '"' ? ReadString() : throw Error($"「{entry.Key}」の訳が \" か [ で始まっていません");
                file.Entries.Add(entry);
                SkipSpace(null);
                if (Peek() == ',') pos++;
                else if (Peek() != '}') throw Error($"「{entry.Key}」の行の終わりに , がありません", entry.Line);
            }
            pos++;
            SkipSpace(null);
            if (pos < s.Length) throw Error("最後の } の後に余分な文字があります");
            return file;
        }

        private char Peek() => pos < s.Length ? s[pos] : '\0';
        private FormatError Error(string message, int at = 0) => new(at > 0 ? at : line, message);

        private void Expect(char c)
        {
            if (Peek() != c) throw Error($"{c} がありません");
            pos++;
        }

        // 空白とコメントを読み飛ばす。lead があれば、コメントと空行 (続く分は 1 つ) を覚える
        private void SkipSpace(List<string> lead)
        {
            int newlines = 0;
            while (pos < s.Length)
            {
                char c = s[pos];
                if (c == '\n')
                {
                    line++; pos++;
                    if (++newlines == 2) lead?.Add("");
                }
                else if (c is ' ' or '\t' or '\r') pos++;
                else if (c == '/' && pos + 1 < s.Length && s[pos + 1] == '/')
                {
                    int end = s.IndexOf('\n', pos);
                    if (end < 0) end = s.Length;
                    lead?.Add(s.Substring(pos, end - pos).TrimEnd());
                    pos = end;
                    newlines = 0;
                }
                else if (c == '/' && pos + 1 < s.Length && s[pos + 1] == '*')
                {
                    int end = s.IndexOf("*/", pos + 2, StringComparison.Ordinal);
                    if (end < 0) throw Error("/* を閉じる */ がありません");
                    var body = s.Substring(pos, end + 2 - pos);
                    line += body.Count(x => x == '\n');
                    lead?.Add(body.Replace("\r", ""));
                    pos = end + 2;
                    newlines = 0;
                }
                else break;
            }
        }

        private string ReadLines()
        {
            int start = line;
            pos++;
            var lines = new List<string>();
            while (true)
            {
                SkipSpace(null);
                if (Peek() == ']') break;
                if (Peek() != '"') throw Error("[ ] の中に \" で囲んでいない物があるか、] がありません", start);
                lines.Add(ReadString());
                SkipSpace(null);
                if (Peek() == ',') pos++;
                else if (Peek() != ']') throw Error("[ ] の中の行の終わりに , がありません");
            }
            pos++;
            return string.Join("\n", lines);
        }

        private string ReadString()
        {
            int start = ++pos;
            StringBuilder sb = null;
            while (pos < s.Length)
            {
                char c = s[pos];
                if (c == '"')
                {
                    var tail = s.Substring(start, pos - start);
                    pos++;
                    return sb == null ? tail : sb.Append(tail).ToString();
                }
                if (c == '\n') break;
                if (c != '\\') { pos++; continue; }
                (sb ??= new StringBuilder()).Append(s, start, pos - start);
                pos++;
                char e = Peek();
                pos++;
                switch (e)
                {
                    case 'n': sb.Append('\n'); break;
                    case 'r': sb.Append('\r'); break;
                    case 't': sb.Append('\t'); break;
                    case 'b': sb.Append('\b'); break;
                    case 'f': sb.Append('\f'); break;
                    case '"' or '\\' or '/': sb.Append(e); break;
                    case 'u':
                        if (pos + 4 > s.Length || !ushort.TryParse(s.AsSpan(pos, 4), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out var code))
                            throw Error("\\u の後は 16 進数 4 桁です");
                        sb.Append((char)code);
                        pos += 4;
                        break;
                    default: throw Error($"\\{e} は使えません (改行は \\n、\\ そのものは \\\\)");
                }
                start = pos;
            }
            throw Error("\" が閉じていません (訳の中の \" は \\\" と書く)");
        }
    }

    // ---- 書く ----

    /// <summary>まだ訳の無いキーの行。元の日本語と英語をコメントで添える。</summary>
    public static Entry TodoEntry(string key, string ja, string en)
    {
        var entry = new Entry { Key = key, Value = "" };
        entry.Lead.Add("");
        if (!string.IsNullOrEmpty(ja)) entry.Lead.Add("// ja: " + OneLine(ja));
        if (!string.IsNullOrEmpty(en)) entry.Lead.Add("// en: " + OneLine(en));
        return entry;
        static string OneLine(string s) => s.Replace("\n", "\\n").Replace("\r", "\\r").Replace("\t", "\\t");
    }

    /// <summary>決まった形で書き出す。改行のある訳は 1 行ずつの配列にする。</summary>
    public string Write()
    {
        var sb = new StringBuilder();
        foreach (var c in Head) sb.Append(c).Append('\n');
        sb.Append("{\n");
        bool first = true;
        foreach (var e in Entries)
        {
            foreach (var c in e.Lead)
            {
                // { の直後に空行は要らない
                if (c.Length == 0 && first) continue;
                sb.Append(c.Length == 0 ? "" : "  ").Append(c).Append('\n');
                first = false;
            }
            first = false;
            sb.Append("  ").Append(Quote(e.Key)).Append(": ");
            if (e.Value.Contains('\n'))
            {
                sb.Append("[\n");
                foreach (var l in e.Value.Split('\n')) sb.Append("    ").Append(Quote(l)).Append(",\n");
                sb.Length -= 2;
                sb.Append("\n  ]");
            }
            else sb.Append(Quote(e.Value));
            sb.Append(",\n");
        }
        if (Entries.Count > 0) sb.Length -= 2;
        else sb.Length -= 1;
        return sb.Append("\n}\n").ToString();
    }

    private static string Quote(string text)
    {
        var sb = new StringBuilder(text.Length + 2).Append('"');
        foreach (char c in text)
        {
            if (c is '"' or '\\') sb.Append('\\').Append(c);
            else if (c == '\n') sb.Append("\\n");
            else if (c == '\r') sb.Append("\\r");
            else if (c == '\t') sb.Append("\\t");
            else if (c < ' ') sb.Append("\\u").Append(((int)c).ToString("x4"));
            else sb.Append(c);
        }
        return sb.Append('"').ToString();
    }

    /// <summary>
    /// 訳のある行だけを、元になる言語の並び・見出しで組み直す。元に無いキーは落ちる。
    /// </summary>
    public LangFile Arrange(LangFile master)
    {
        var map = ToMap();
        var result = new LangFile { Head = Head };
        var masterComments = new HashSet<string>(master.Entries.SelectMany(e => e.Lead).Where(c => c.Length > 0));
        var pending = new List<string>();
        foreach (var m in master.Entries)
        {
            foreach (var c in m.Lead)
            {
                if (c.Length == 0)
                {
                    if (pending.Count == 0 || pending[^1].Length > 0) pending.Add("");
                }
                // 訳が 1 つも無かった見出しは捨てる
                else
                {
                    if (IsHeading(c)) pending.Clear();
                    if (IsHeading(c) && result.Entries.Count > 0) pending.Add("");
                    pending.Add(c);
                }
            }
            if (!map.TryGetValue(m.Key, out var own) || own.Value.Length == 0)
            {
                // 訳の無い行だけに付いていたコメントは捨てる (見出しは次の行へ持ち越す)
                pending.RemoveAll(c => c.Length > 0 && !IsHeading(c));
                continue;
            }
            // その言語のファイルにだけあるコメント (訳した人の覚え書き) は残す
            var notes = own.Lead.Where(c => c.Length > 0 && !IsHeading(c) && !masterComments.Contains(c));
            result.Entries.Add(new Entry { Key = m.Key, Value = own.Value, Lead = pending.Concat(notes).ToList() });
            pending = new List<string>();
        }
        return result;
    }

    private static bool IsHeading(string comment) => comment.StartsWith("// ====", StringComparison.Ordinal);
}
