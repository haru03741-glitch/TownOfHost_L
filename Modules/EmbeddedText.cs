using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Reflection;
using System.Text;

namespace TownOfHostL.Modules;

/// <summary>
/// DLL に埋めた資料 (訳・表・効果音) を開く。ビルドで gzip にした物 (名前 + ".gz"・TownOfHost.csproj の TohlPackText) を先に見て、
/// 無ければ元の名前を開く。無ければ null
/// </summary>
public static class EmbeddedText
{
    public static Stream Open(string name)
    {
        var asm = Assembly.GetExecutingAssembly();
        var gz = asm.GetManifestResourceStream(name + ".gz");
        if (gz != null) return new GZipStream(gz, CompressionMode.Decompress);
        return asm.GetManifestResourceStream(name);
    }

    private static string[] keys;

    private static string[] Lines(string name)
    {
        using var stream = Open("TownOfHost_L.Text." + name);
        if (stream == null) return null;
        using var reader = new StreamReader(stream, Encoding.UTF8);
        return reader.ReadToEnd().Split('\n');
    }

    /// <summary>内蔵の訳 (キーと文)。その言語が無ければ空。訳の無いキーは出さない</summary>
    public static IEnumerable<(string Key, string Value)> Lang(string code)
    {
        var values = code == null ? null : Lines(code);
        if (values == null) yield break;
        keys ??= Lines("keys");
        for (int i = 0; i < values.Length && i < keys.Length; i++)
            if (values[i].Length > 0) yield return (keys[i], Unescape(values[i]));
    }

    private static string Unescape(string s)
    {
        if (!s.Contains('\\')) return s;
        var sb = new StringBuilder(s.Length);
        for (int i = 0; i < s.Length; i++)
            sb.Append(s[i] != '\\' || i + 1 == s.Length ? s[i] : s[++i] == 'n' ? '\n' : s[i]);
        return sb.ToString();
    }

    /// <summary>他の MOD の設定の表 1 つ分 (Resources/PresetTables/&lt;name&gt;.txt の行)。無ければ null</summary>
    public static IEnumerable<string> Table(string name)
    {
        var lines = Lines("tables");
        int at = lines == null ? -1 : Array.IndexOf(lines[0].Split(','), name);
        if (at < 0) return null;
        return lines.Skip(1).Select(l => (l, tab: l.IndexOf('\t')))
            .Where(x => (Convert.ToInt32(x.l[..x.tab], 16) >> at & 1) != 0).Select(x => x.l[(x.tab + 1)..]);
    }
}
