using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace TownOfHostL.SettingsUI;

/// <summary>
/// 他の MOD の設定の値を、TOHL の鍵と値へ直す。ゲームの物は使わない (値の行き先は <see cref="ITarget"/> で受け取る)。
/// 他の MOD の保存は「設定の番号 → 選択肢の番号」なので、番号の意味を MOD ごとの表 (Resources/PresetTables) で引き、
/// 選択肢の番号を実際の値 (秒・人数・%・選択肢の名前) に直してから、TOHL の一番近い目盛りへ合わせる。
/// </summary>
internal static class ForeignPreset
{
    /// <summary>写す先の設定</summary>
    internal interface ITarget
    {
        bool IsSwitch { get; }
        /// <summary>選択肢の名前 (数の設定なら null)</summary>
        string[] Selections { get; }
        double Min { get; }
        double Step { get; }
        int Count { get; }
    }

    internal sealed class Row
    {
        public int Id, Parent, Default, Rate = -1;
        public char Kind;                   // B 入り切り・I 数・S 選択肢・ほかは見出しなど
        public double Min, Max, Step;
        public string[] Selections;
        public string Target = "", Name = "";
        public bool IsRole, SameName;       // SameName = TOHL にある同じ名前の役職とは別の物
    }

    internal sealed class Table
    {
        public string Label, Version;
        public readonly Dictionary<int, Row> Rows = new();
        private List<int> _roles;
        public List<int> Roles => _roles ??= Rows.Values.Where(r => r.IsRole).Select(r => r.Id).ToList();
    }

    internal sealed class Result
    {
        public readonly Dictionary<string, int> Values = new();
        /// <summary>出る設定になっていて、写せた役職の数</summary>
        public int Roles;
        /// <summary>出る設定になっていて、TOHL に無い役職</summary>
        public readonly List<string> MissingRoles = new();
        /// <summary>出る設定になっていて、名前は同じでも TOHL では別の役職なので写さなかった物</summary>
        public readonly List<string> DifferentRoles = new();
        /// <summary>写した値が元の値とぴったり同じにならなかった設定 (鍵・元の値・写した値)</summary>
        public readonly List<(string key, double from, double to)> Rounded = new();
        /// <summary>写した役職ごとの、初期値から変えてあったのに TOHL に無い設定の数</summary>
        public readonly Dictionary<string, int> Dropped = new();
        /// <summary>初期値から変えた設定があるか (無ければ手を付けていない枠)</summary>
        public bool Changed;
    }

    private const string TableHeader = "#TOHL-import 1";

    // ---- 表 ----

    public static Table ParseTable(string text)
    {
        var t = new Table();
        foreach (var raw in text.Split('\n'))
        {
            var f = raw.TrimEnd('\r').Split('\t');
            if (f[0] == TableHeader) { t.Label = f[1]; t.Version = f[2]; continue; }
            if (f.Length < 4 || !int.TryParse(f[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out int id)) continue;
            string At(int i) => i < f.Length ? f[i] : "";
            int.TryParse(f[3], NumberStyles.Integer, CultureInfo.InvariantCulture, out int def);
            var r = new Row { Id = id, Parent = int.TryParse(f[1], out int p) ? p : -1, Kind = f[2].Length > 0 ? f[2][0] : ' ', Default = def, Target = At(5), Name = At(7) };
            if (r.Kind == 'S') r.Selections = At(4).Split('|');
            else if (r.Kind == 'I')
            {
                var n = At(4).Split(',');
                if (n.Length < 3) continue;
                r.Min = Num(n[0]); r.Max = Num(n[1]); r.Step = Num(n[2]);
            }
            var mark = At(6);
            r.IsRole = mark.StartsWith('R');
            r.SameName = mark.Contains('N');
            int at = mark.IndexOf('r');
            if (at >= 0 && int.TryParse(mark[(at + 1)..], out int rate)) r.Rate = rate;
            t.Rows[id] = r;
        }
        return t;

        static double Num(string s) => double.Parse(s, NumberStyles.Float, CultureInfo.InvariantCulture);
    }

    /// <summary>この保存がこの表の MOD の物らしいか (0〜1)。表にある役職の番号が、保存にどれだけあるか</summary>
    public static double Score(Table t, IReadOnlyDictionary<int, int> values) =>
        t.Roles.Count == 0 ? 0 : t.Roles.Count(values.ContainsKey) / (double)t.Roles.Count;

    // ---- 保存の形 ----

    /// <summary>保存の JSON を枠ごとの値にする。読めなければ空</summary>
    public static List<Dictionary<int, int>> ParseJson(string json)
    {
        var slots = new List<Dictionary<int, int>>();
        if (string.IsNullOrWhiteSpace(json)) return slots;
        using var doc = JsonDocument.Parse(json.TrimStart('\uFEFF'));
        if (doc.RootElement.ValueKind != JsonValueKind.Object || !doc.RootElement.TryGetProperty("PresetOptions", out var options) || options.ValueKind != JsonValueKind.Object) return slots;
        foreach (var p in options.EnumerateObject())
        {
            if (!int.TryParse(p.Name, NumberStyles.Integer, CultureInfo.InvariantCulture, out int id)) continue;
            if (p.Value.ValueKind == JsonValueKind.Array)
            {
                int i = 0;
                foreach (var v in p.Value.EnumerateArray())
                {
                    if (i >= MaxSlots) break;
                    Put(i++, id, v);
                }
            }
            else Put(0, id, p.Value);   // 枠ごとにファイルを分ける MOD
        }
        return slots;

        void Put(int slot, int id, JsonElement v)
        {
            while (slots.Count <= slot) slots.Add(new());
            if (v.ValueKind == JsonValueKind.Number && v.TryGetInt32(out int n)) slots[slot][id] = n;
        }
    }

    private const int MaxSlots = 32;

    /// <summary>
    /// 書き出しの文字列 (%TOH-KOptions% など) を読む。値が 0 の設定は文字列に書かれないので、表の残りは 0 で埋める。
    /// 見出しを知らない時と、途中で切れている時は false
    /// </summary>
    public static bool ParseString(string text, Func<string, Table> tableOf, out Table table, out Dictionary<int, int> values, out string vanilla)
    {
        table = null; values = null; vanilla = null;
        if (string.IsNullOrEmpty(text)) return false;
        foreach (var (header, label) in Headers)
        {
            int at = text.IndexOf(header, StringComparison.Ordinal);
            if (at < 0) continue;
            int end = text.IndexOf("%End%", at + header.Length, StringComparison.Ordinal);
            if (end < 0) return false;
            var body = text[(at + header.Length)..end];
            int bar = body.IndexOf('|');
            if (bar is >= 0 and < 6) body = body[(bar + 1)..];   // 頭の形式の番号
            var parts = body.Split('&');
            var found = new Dictionary<int, int>();
            int id = 0;
            try
            {
                foreach (var entry in parts[0].Split('!', StringSplitOptions.RemoveEmptyEntries))
                {
                    var f = entry.Split(',');
                    if (f.Length != 2) return false;
                    id += f[0].Length == 0 ? 1 : Modules.Base62.ToInt(f[0]);
                    found[id] = f[1].Length == 0 ? 1 : Modules.Base62.ToInt(f[1]);
                }
            }
            catch (ArgumentException) { return false; }
            if (found.Count == 0) return false;
            table = tableOf(label);
            if (table == null) return false;
            foreach (var row in table.Rows.Keys) found.TryAdd(row, 0);
            values = found;
            if (parts.Length > 1 && parts[1].Length > 0) vanilla = parts[1];
            return true;
        }
        return false;
    }

    private static readonly (string header, string label)[] Headers =
    {
        ("%TOH-KOptions%", "TOHK"), ("%TOH-POptions%", "TOHP"), ("%TOH-hamoOptions%", "TOHhm"), ("%TOH-ShellOptions%", "TOHShell"), ("%TOHOptions%", "TOHZ"),
    };

    // ---- 変換 ----

    /// <param name="targetOf">TOHL の設定を鍵で引く (無ければ null)</param>
    public static Result Convert(Table t, IReadOnlyDictionary<int, int> values, Func<string, ITarget> targetOf)
    {
        var result = new Result();
        // 効いている値を写した先 (親のスイッチを入れてよい物)
        var live = new HashSet<string>();
        // 保存に無い設定 (古いバージョンの保存) は、その MOD の初期値のままとみなす
        int Value(Row r) => values.TryGetValue(r.Id, out int v) ? v : r.Default;

        foreach (var r in t.Rows.Values)
        {
            int v = Value(r);
            if (r.Target.Length > 0 && GateOpen(r, true)) live.Add(r.Target);
            if (v != r.Default && values.ContainsKey(r.Id)) result.Changed = true;
            if (r.IsRole)
            {
                double chance = Chance(r);
                if (r.Target.Length == 0)
                {
                    if (chance > 0) (r.SameName ? result.DifferentRoles : result.MissingRoles).Add(r.Name);
                    continue;
                }
                if (targetOf(r.Target) is { } role) Set(r, role, chance);
                if (chance > 0 && result.Values.ContainsKey(r.Target)) result.Roles++;
                continue;
            }
            if (r.Target.Length == 0)
            {
                if (v != r.Default && RoleOf(r) is { Target.Length: > 0 } owner && Chance(owner) > 0 && r.Kind is 'B' or 'I' or 'S' && !IsRate(r))
                    result.Dropped[owner.Name] = result.Dropped.GetValueOrDefault(owner.Name) + 1;
                continue;
            }
            if (targetOf(r.Target) is not { } to) continue;
            switch (r.Kind)
            {
                case 'B':
                    if (to.IsSwitch) result.Values[r.Target] = v != 0 && GateOpen(r) ? 1 : 0;
                    break;
                case 'I':
                    Set(r, to, Number(r, v));
                    break;
                case 'S' when v >= 0 && v < r.Selections.Length:
                    var name = r.Selections[v];
                    if (to.Selections != null)
                    {
                        int i = Array.FindIndex(to.Selections, s => string.Equals(s, name, StringComparison.OrdinalIgnoreCase));
                        if (i >= 0) result.Values[r.Target] = i;
                        else if (RoleOf(r) is { } o) result.Dropped[o.Name] = result.Dropped.GetValueOrDefault(o.Name) + 1;
                    }
                    // 向きが逆の入り切りは、表の側で「ColoredOn|ColoredOff」の順に書いてある
                    else if (to.IsSwitch)
                    {
                        if (name is "ColoredOn" or "ColoredOff") result.Values[r.Target] = name == "ColoredOn" ? 1 : 0;
                        else if (RoleOf(r) is { } o) result.Dropped[o.Name] = result.Dropped.GetValueOrDefault(o.Name) + 1;
                    }
                    else if (Percent(name) is { } p) Set(r, to, p);
                    break;
            }
        }
        OpenParents();
        return result;

        // 元の MOD には無いスイッチの下へ写した値は、そのスイッチが切れていると効かないので入れる
        void OpenParents()
        {
            foreach (var key in result.Values.Where(v => v.Value != 0 && live.Contains(v.Key)).Select(v => v.Key).ToList())
                for (int at = key.LastIndexOf('/'); at > 0; at = key.LastIndexOf('/', at - 1))
                {
                    var parent = key[..at];
                    if (!result.Values.ContainsKey(parent) && targetOf(parent) is { IsSwitch: true }) result.Values[parent] = 1;
                }
        }

        void Set(Row r, ITarget to, double want)
        {
            if (to.Selections != null || to.Count <= 0 || to.Step <= 0) return;
            int i = (int)Math.Clamp(Math.Round((want - to.Min) / to.Step, MidpointRounding.AwayFromZero), 0, to.Count - 1);
            // 0 でない値を 0 にしない。出現率の 0% は「出ない」、時間や回数の 0 は「無制限」「無し」のことがある
            if (want > 0 && i == 0 && to.Min == 0 && to.Count > 1) i = 1;
            result.Values[r.Target] = i;
            double got = to.Min + to.Step * i;
            if (Math.Abs(got - want) > 0.001 && (!r.IsRole || want > 0) && (RoleOf(r) is not { } o || Chance(o) > 0)) result.Rounded.Add((r.Target, want, got));
        }

        // 役職の出現率 (%)
        double Chance(Row r)
        {
            int v = Value(r);
            if (r.Kind == 'S')
            {
                double p = v >= 0 && v < r.Selections.Length ? Percent(r.Selections[v]) ?? 0 : 0;
                // 入り切りだけの出現率は、別の設定が確率を持つ
                return p > 0 && r.Rate >= 0 && t.Rows.TryGetValue(r.Rate, out var rate) ? Number(rate, Value(rate)) : p;
            }
            return r.Kind == 'B' ? v != 0 ? 100 : 0 : Number(r, v);
        }

        Row RoleOf(Row r)
        {
            for (int n = 0; r != null && n < 16; n++)
            {
                if (r.IsRole) return r;
                t.Rows.TryGetValue(r.Parent, out r);
            }
            return null;
        }

        bool IsRate(Row r) => RoleOf(r)?.Rate == r.Id;

        // 親のスイッチが TOHL では親でない時、親が切ってあれば子も切ってある扱いにする (all = TOHL でも親の物も見る)
        bool GateOpen(Row r, bool all = false)
        {
            var key = r.Target;
            for (int n = 0; n < 16 && t.Rows.TryGetValue(r.Parent, out var p); n++, r = p)
            {
                if (p.IsRole) break;
                if (p.Kind != 'B') continue;   // 数や選択肢の 0 番は「切」とは限らない
                bool parentHere = p.Target.Length > 0 && key.StartsWith(p.Target + "/", StringComparison.Ordinal);
                if ((all || !parentHere) && Value(p) == 0) return false;
            }
            return true;
        }
    }

    // 目盛りの番号を数へ。範囲の外の番号は、元の MOD と同じく反対の端へ回る (-1 は一番大きい値)
    private static double Number(Row r, int index)
    {
        int count = (int)((decimal)(r.Max - r.Min) / (decimal)r.Step) + 1;
        index = index < 0 ? count - 1 : index % count;
        return r.Min + r.Step * index;
    }

    // 「Rate35」→ 35・「RoleOff」→ 0・「RoleRate」→ 100
    private static double? Percent(string s)
    {
        if (s == "RoleOff") return 0;
        if (s == "RoleRate") return 100;
        var m = Regex.Match(s, @"^[A-Za-z]+(\d+)\z");
        return m.Success ? double.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture) : null;
    }
}
