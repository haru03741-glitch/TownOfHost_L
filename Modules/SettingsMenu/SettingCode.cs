using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;

namespace TownOfHostL.SettingsUI;

/// <summary>
/// 設定のコードの短い形 (TOHL2.)。プリセットの中身の文 (PresetStore.MakeText) と行き来する。
/// サイトの settingcode.js と同じ形なので、変える時は両方を直す。
///
/// 設定の名前は書かず、名前から作った 28 ビットの印 (Hash) で指す。よく使う印には Resources/CodeKeys.bin の表で番号を付けてあり、
/// 番号の並びの差だけを書く (1 つの設定が 2 バイトほど)。表に無い印 (表を作った後に足した設定) は 28 ビットのまま書くので、
/// 表を作り直し忘れても、版が違っても読める。表は後ろに足すだけで、前の分は変えない (tools/code-keys.py)
///
/// 中身: 確かめの 16 ビット + ビットの並び (上の桁から)
///   文の版 3 / 本編の設定 2 (0 無し・1 基準との差・2 そのまま) / 表にある設定 / 表に無い設定 / 役職の名前 / そのほかの行 (縮めた文)
/// 読めなかった設定は「~印=値」の行にして残す (後の版で読めるようになる)
/// </summary>
internal static class SettingCode
{
    public const string Prefix = "TOHL2.";
    private const int MaxEntries = 20000, MaxText = 512 * 1024;
    private const string VanillaLine = "vanilla.options=", RoleLine = "#role.", TextHeader = "#TOHL-preset ";
    // 本編の設定は、ほとんどの部屋で同じ所が多いので、これとの違いだけを書く。変えない (変えると前のコードが読めなくなる)
    private static readonly byte[] VanillaRef = Convert.FromBase64String("DJQAAAEAZA8AAgAAAgAAoD8AAIA/AACgPwAA8EEEAgUBAAAAAQEAAAAALAEAAAAPAAABAAALBQAAAAMAAAABCAIAAAACAAAPBQQAAAADAAA8AAADAAAAAgAAHg8JAAAAAgAADx4KAAAAAwAADx4BCAAAAAIAAAoBDAAAAAEAAAMSAAAAAQAAHhMAAAABAAAyFQAAAAEAABQ=");

    // ---- 印 ----

    private static uint Mix(string s)
    {
        uint h = 0x811c9dc5;
        foreach (char c in s) h = (h ^ c) * 0x01000193;
        h ^= h >> 16; h *= 0x85ebca6b; h ^= h >> 13; h *= 0xc2b2ae35; h ^= h >> 16;
        return h;
    }
    public static uint Hash(string key) => Mix(key) >> 4;
    public static uint NameHash(string role) => Mix(role) >> 8;

    /// <summary>読めなかった設定の鍵 (~ と 7 桁の印)。そうでなければ null</summary>
    public static uint? Unknown(string key)
        => key.Length == 8 && key[0] == '~' && uint.TryParse(key.AsSpan(1), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out uint h) ? h : null;

    /// <summary>読めなかった役職の名前 (~ と 6 桁の印)。そうでなければ null</summary>
    public static uint? UnknownRole(string name)
        => name.Length == 7 && name[0] == '~' && uint.TryParse(name.AsSpan(1), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out uint h) ? h : null;

    // ---- 表 ----

    /// <summary>表のファイルを読む: [数 2][k 1][長さ 2][印の差の並び] のくり返し。後から足した分は後ろに続く</summary>
    public static uint[] ReadTable(byte[] file)
    {
        var list = new List<uint>();
        for (int at = 0; at + 5 <= file.Length;)
        {
            int n = file[at] << 8 | file[at + 1], k = file[at + 2], len = file[at + 3] << 8 | file[at + 4];
            var r = new Bits(file, at + 5, len);
            long last = -1;
            for (int i = 0; i < n; i++) list.Add((uint)(last += r.Rice(k) + 1));
            at += 5 + len;
        }
        return list.ToArray();
    }

    // ---- 文 → コード ----

    /// <param name="known">印から、この版の設定の鍵を引く (無ければ null)。別の鍵と印が重なった時に、名前のまま書くため</param>
    public static string Pack(string text, uint[] table, Func<uint, string> known)
    {
        var number = new Dictionary<uint, int>();
        for (int i = 0; i < table.Length; i++) number.TryAdd(table[i], i);
        var lines = text.Replace("\r", "").Split('\n');
        int version = int.Parse(lines[0].AsSpan(TextHeader.Length), NumberStyles.None, CultureInfo.InvariantCulture);
        var entries = new Dictionary<uint, uint>();
        var names = new Dictionary<uint, uint>();
        var rest = new List<string>();
        byte[] vanilla = null;
        foreach (var line in lines.Skip(1))
        {
            if (line.Length == 0) continue;
            if (line.StartsWith(VanillaLine, StringComparison.Ordinal) && TryBase64(line[VanillaLine.Length..]) is { } bytes) { vanilla = bytes; continue; }
            int eq = line.LastIndexOf('=');
            if (eq > RoleLine.Length && line.StartsWith(RoleLine, StringComparison.Ordinal))
            {
                var name = line[(eq + 1)..];
                var of = line[RoleLine.Length..eq];
                if (known(KeyHash(of)) is { } other && other != of && Unknown(of) == null) { rest.Add(line); continue; }
                names[KeyHash(of)] = UnknownRole(name) ?? NameHash(name);
                continue;
            }
            if (eq > 0 && line[0] != '#' && uint.TryParse(line.AsSpan(eq + 1), NumberStyles.None, CultureInfo.InvariantCulture, out uint v) && v < int.MaxValue)
            {
                var key = line[..eq];
                uint h = KeyHash(key);
                if (known(h) is not { } k || k == key || Unknown(key) != null) { entries[h] = v; continue; }
            }
            rest.Add(line);
        }

        var w = new Bits();
        w.Put((uint)version, 3);
        PutVanilla(w, vanilla);
        var listed = entries.Where(e => number.ContainsKey(e.Key)).Select(e => (at: number[e.Key], e.Key, e.Value)).OrderBy(e => e.at).ToList();
        var others = entries.Where(e => !number.ContainsKey(e.Key)).OrderBy(e => e.Key).ToList();
        w.PutGolomb((uint)listed.Count, 5);
        if (listed.Count > 0)
        {
            var gaps = new List<uint>();
            int last = -1;
            foreach (var e in listed) { gaps.Add((uint)(e.at - last - 1)); last = e.at; }
            int k = BestRice(gaps);
            w.Put((uint)k, 4);
            for (int i = 0; i < listed.Count; i++) { w.PutRice(gaps[i], k); w.PutGolomb(listed[i].Value, 2); }
        }
        w.PutGolomb((uint)others.Count, 0);
        foreach (var (h, v) in others) { w.Put(h, 28); w.PutGolomb(v, 2); }
        // 役職の名前: 何番目の設定か + 名前の印
        var order = listed.Select(e => e.Key).Concat(others.Select(e => e.Key)).ToList();
        var named = order.Select((h, i) => (h, i)).Where(e => names.ContainsKey(e.h)).ToList();
        w.PutGolomb((uint)named.Count, 0);
        foreach (var (h, i) in named) { w.PutGolomb((uint)i, 4); w.Put(names[h], 24); }
        w.Put(rest.Count > 0 ? 1u : 0u, 1);
        if (rest.Count > 0)
        {
            using var ms = new MemoryStream();
            using (var z = new DeflateStream(ms, CompressionLevel.Optimal, true)) z.Write(Encoding.UTF8.GetBytes(string.Join('\n', rest)));
            w.PutGolomb((uint)ms.Length, 5);
            foreach (var b in ms.ToArray()) w.Put(b, 8);
        }
        var body = w.ToArray();
        uint c = Check(body);
        return Prefix + Convert.ToBase64String(new[] { (byte)(c >> 8), (byte)c }.Concat(body).ToArray()).TrimEnd('=').Replace('+', '-').Replace('/', '_');
    }

    // ---- コード → 文 ----

    /// <summary>読めなければ (途中で切れている・書き換わっている) null</summary>
    /// <param name="roleName">鍵と名前の印から、役職を選ぶ設定の役職の名前を引く (この版に無ければ null)</param>
    public static string Unpack(string code, uint[] table, Func<uint, string> known, Func<string, uint, string> roleName)
    {
        try
        {
            if (!code.StartsWith(Prefix, StringComparison.Ordinal)) return null;
            var b64 = code[Prefix.Length..].Replace('-', '+').Replace('_', '/');
            var all = Convert.FromBase64String(b64.PadRight((b64.Length + 3) / 4 * 4, '='));
            if (all.Length < 3 || Check(all.AsSpan(2).ToArray()) != (uint)(all[0] << 8 | all[1])) return null;
            var r = new Bits(all, 2, all.Length - 2);
            var sb = new StringBuilder(TextHeader).Append(r.Get(3)).Append('\n');
            var vanilla = GetVanilla(r);
            var entries = new List<(string key, uint value)>();
            string KeyOf(uint h) => known(h) ?? "~" + h.ToString("x7", CultureInfo.InvariantCulture);
            int n = Count(r.Golomb(5));
            if (n > 0)
            {
                int k = (int)r.Get(4);
                long at = -1;
                for (int i = 0; i < n; i++)
                {
                    at += r.Rice(k) + 1;
                    uint v = r.Golomb(2);
                    // 表に無い番号 = もっと新しい版の設定
                    entries.Add((at < table.Length ? KeyOf(table[at]) : null, v));
                }
            }
            n = Count(r.Golomb(0));
            for (int i = 0; i < n; i++) entries.Add((KeyOf(r.Get(28)), r.Golomb(2)));
            var names = new Dictionary<int, uint>();
            n = Count(r.Golomb(0));
            for (int i = 0; i < n; i++) { int at = (int)r.Golomb(4); names[at] = r.Get(24); }
            for (int i = 0; i < entries.Count; i++)
            {
                var (key, v) = entries[i];
                if (key == null) continue;
                sb.Append(key).Append('=').Append(v.ToString(CultureInfo.InvariantCulture)).Append('\n');
                if (names.TryGetValue(i, out uint nh)) sb.Append(RoleLine).Append(key).Append('=').Append(roleName(key, nh) ?? "~" + nh.ToString("x6", CultureInfo.InvariantCulture)).Append('\n');
            }
            if (vanilla != null) sb.Append(VanillaLine).Append(Convert.ToBase64String(vanilla)).Append('\n');
            if (r.Get(1) == 1)
            {
                int len = (int)r.Golomb(5);
                if (len > all.Length) return null;
                var bytes = new byte[len];
                for (int i = 0; i < len; i++) bytes[i] = (byte)r.Get(8);
                using var z = new DeflateStream(new MemoryStream(bytes), CompressionMode.Decompress);
                using var ms = new MemoryStream();
                var buf = new byte[4096];
                for (int got; (got = z.Read(buf, 0, buf.Length)) > 0;)
                {
                    ms.Write(buf, 0, got);
                    if (ms.Length > MaxText) return null;
                }
                sb.Append(Encoding.UTF8.GetString(ms.ToArray())).Append('\n');
            }
            return sb.ToString();
        }
        catch (Exception e) when (e is FormatException or InvalidDataException or ArgumentException or OverflowException) { return null; }
    }

    // ---- 部品 ----

    private static uint KeyHash(string key) => Unknown(key) ?? Hash(key);

    private static int Count(uint n) => n <= MaxEntries ? (int)n : throw new InvalidDataException();

    private static uint Check(byte[] body)
    {
        uint h = 0x811c9dc5;
        foreach (var b in body) h = (h ^ b) * 0x01000193;
        return (h >> 16 ^ h) & 0xffff;
    }

    private static byte[] TryBase64(string s)
    {
        try { return Convert.FromBase64String(s); }
        catch (FormatException) { return null; }
    }

    private static void PutVanilla(Bits w, byte[] data)
    {
        if (data == null) { w.Put(0, 2); return; }
        var changed = Enumerable.Range(0, Math.Min(data.Length, VanillaRef.Length)).Where(i => data[i] != VanillaRef[i]).ToList();
        bool diff = changed.Count * 12 < Math.Min(data.Length, VanillaRef.Length) * 8;
        w.Put(diff ? 1u : 2u, 2);
        w.PutGolomb((uint)data.Length, 5);
        int from = 0;
        if (diff)
        {
            w.PutGolomb((uint)changed.Count, 2);
            int last = -1;
            foreach (int i in changed) { w.PutGolomb((uint)(i - last - 1), 2); w.Put(data[i], 8); last = i; }
            from = VanillaRef.Length;
        }
        for (int i = from; i < data.Length; i++) w.Put(data[i], 8);
    }

    private static byte[] GetVanilla(Bits r)
    {
        uint kind = r.Get(2);
        if (kind == 0) return null;
        uint len = r.Golomb(5);
        if (kind == 3 || len > 4096) throw new InvalidDataException();
        var data = new byte[len];
        int from = 0;
        if (kind == 1)
        {
            Array.Copy(VanillaRef, data, Math.Min(data.Length, VanillaRef.Length));
            uint n = r.Golomb(2);
            long at = -1;
            for (uint i = 0; i < n; i++)
            {
                at += r.Golomb(2) + 1;
                if (at >= data.Length) throw new InvalidDataException();
                data[at] = (byte)r.Get(8);
            }
            from = VanillaRef.Length;
        }
        for (int i = from; i < data.Length; i++) data[i] = (byte)r.Get(8);
        return data;
    }

    private static int BestRice(List<uint> values)
    {
        int best = 0;
        long size = long.MaxValue;
        for (int k = 0; k < 16; k++)
        {
            long s = values.Sum(v => (v >> k) + 1L + k);
            if (s < size) { size = s; best = k; }
        }
        return best;
    }

    /// <summary>ビットの並びの読み書き (上の桁から)</summary>
    private sealed class Bits
    {
        private readonly List<byte> made;
        private readonly byte[] data;
        private readonly int end;
        private int at;   // ビットの位置

        public Bits() => made = new List<byte>();
        public Bits(byte[] bytes, int start, int length)
        {
            data = bytes;
            at = start * 8;
            end = (start + length) * 8;
            if (end > bytes.Length * 8) throw new InvalidDataException();
        }

        public byte[] ToArray() => made.ToArray();

        public void Put(uint v, int n)
        {
            while (n-- > 0)
            {
                if (at % 8 == 0) made.Add(0);
                if ((v >> n & 1) != 0) made[at / 8] |= (byte)(0x80 >> at % 8);
                at++;
            }
        }
        public uint Get(int n)
        {
            uint v = 0;
            while (n-- > 0)
            {
                if (at >= end) throw new InvalidDataException();
                v = v << 1 | (uint)(data[at / 8] >> 7 - at % 8 & 1);
                at++;
            }
            return v;
        }

        // 小さい数ほど短い (指数ゴロム)
        public void PutGolomb(uint v, int k)
        {
            uint x = v + (1u << k);
            int bits = 32 - System.Numerics.BitOperations.LeadingZeroCount(x);
            Put(0, bits - 1 - k);
            Put(x, bits);
        }
        public uint Golomb(int k)
        {
            int zeros = 0;
            while (Get(1) == 0) if (++zeros + k > 31) throw new InvalidDataException();
            int more = zeros + k;
            return ((1u << more) | Get(more)) - (1u << k);
        }

        public void PutRice(uint v, int k)
        {
            for (uint q = v >> k; q > 0; q--) Put(1, 1);
            Put(0, 1);
            Put(v, k);
        }
        public uint Rice(int k)
        {
            uint q = 0;
            while (Get(1) == 1) q++;
            return q << k | Get(k);
        }
    }
}
