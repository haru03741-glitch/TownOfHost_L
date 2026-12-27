using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace TownOfHostL.Modules;

public static class Base62
{
    private const string Chars = "0123456789ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz";

    public static int ToInt(string base62)
    {
        var isNegative = base62.StartsWith('-');
        if (isNegative)
        {
            base62 = base62[1..];
        }
        base62 = new string(base62.Reverse().ToArray());
        var result = 0;
        for (var i = 0; i < base62.Length; i++)
        {
            var c = base62[i];
            var index = Chars.IndexOf(c);
            if (index < 0)
            {
                throw new ArgumentException($"{c}は62進の数字として適切ではありません");
            }
            result += index * (int)Math.Pow(62, i);
        }
        if (isNegative)
        {
            result *= -1;
        }
        return result;
    }
}
