using System;
using System.Text;

namespace TownOfHostL.Modules.Net;

public static class NameWire
{
    const string Long = "<color=#";

    public static string Pack(string text)
    {
        if (string.IsNullOrEmpty(text)) return text;
        int at = text.IndexOf(Long, StringComparison.Ordinal);
        if (at < 0) return text;
        var sb = new StringBuilder(text.Length);
        int from = 0;
        while (at >= 0)
        {
            int hex = at + Long.Length, end = hex;
            while (end < text.Length && Uri.IsHexDigit(text[end])) end++;
            int digits = end - hex;
            if (end < text.Length && text[end] == '>' && (digits == 6 || digits == 8))
            {
                bool opaque = digits == 8 && (text[end - 1] | 0x20) == 'f' && (text[end - 2] | 0x20) == 'f';
                sb.Append(text, from, at - from).Append("<#").Append(text, hex, opaque ? 6 : digits).Append('>');
                from = end + 1;
            }
            at = text.IndexOf(Long, end, StringComparison.Ordinal);
        }
        return sb.Append(text, from, text.Length - from).ToString();
    }
}
