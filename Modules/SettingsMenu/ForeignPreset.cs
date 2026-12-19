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
        /// <summary>この番号を選べるか (役職を選ぶ設定には、選べない役職がある)</summary>
        bool CanSelect(int index);
    }

    /// <summary>プリセットの枠 1 つ分の値 (設定の番号 → 選択肢の番号)</summary>
    internal sealed class Slot : Dictionary<int, int>
    {
        /// <summary>役職の一覧を持つ設定 (設定の番号 → 役職の設定の番号)。書き出しの文字列には入っていない</summary>
        public readonly Dictionary<int, int[]> Lists = new();
        /// <summary>プリセットごとでなく、全部の枠で共通の値から入れた設定の番号</summary>
        public HashSet<int> Shared = new();
    }

    /// <summary>スポーンする場所 1 つ (名前は部屋の名前の鍵か、付けてあった名前)</summary>
    internal readonly record struct Pin(string Name, double X, double Y);

    internal sealed class Row
    {
        public int Id, Parent, Default, Rate = -1;
        public char Kind;                   // B 入り切り・I 数・S 選択肢・F 役職を 1 つ選ぶ・A 役職の一覧・W スポーンする場所・ほかは見出しなど
        public double Min, Max, Step;
        public string[] Selections;
        public string Target = "", Name = "";
        public string List = "";            // 役職の一覧の使い道 (addon 役職に付ける属性・list 役職を選ぶ設定を順に埋める・group 同時に出ない組)
        public bool ZeroWhenOff;            // 元の親のスイッチが切れている時は 0 (無制限・切) を写す
        public char Team;                   // 役職の陣営 (i インポスター・m マッドメイト・c クルー・n ニュートラル・j ジャッカルの組。要る MOD の表だけ)
        public bool Closed;                 // 元の親のスイッチが切れている時は、選択肢の 2 番目 (「個別に」) にする
        public bool Told;                   // TOHL に無い部屋の設定。変えてあったら知らせる
        public Row To(string target) { var r = (Row)MemberwiseClone(); r.Target = target; return r; }
        public bool IsRole, SameName, Renamed;  // SameName = TOHL にある同じ名前の役職とは別の物・Renamed = 名前の違う役職へ写し、動きも少し違う物
    }

    internal sealed class Table
    {
        public string Label, Version;
        public readonly Dictionary<int, Row> Rows = new();
        /// <summary>1 つの設定を 2 つ以上の行き先へ写す時の、2 つ目からの行</summary>
        public readonly List<Row> More = new();
        public IEnumerable<Row> All => Rows.Values.Concat(More);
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
        /// <summary>出る設定になっていて、名前の違う役職へ写した物 (元の名前・TOHL の役職の鍵)。動きは TOHL の役職の物になる</summary>
        public readonly List<(string from, string to)> Renamed = new();
        /// <summary>写した値が元の値とぴったり同じにならなかった設定 (鍵・元の値・写した値)</summary>
        public readonly List<(string key, double from, double to)> Rounded = new();
        /// <summary>写した役職ごとの、初期値から変えてあったのに TOHL に無い設定の数</summary>
        public readonly Dictionary<string, int> Dropped = new();
        /// <summary>初期値から変えてあったのに TOHL に無い、部屋の設定の名前</summary>
        public readonly List<string> DroppedRoom = new();
        /// <summary>本編の設定 (名前 → 値)。元の枠で手を付けていなければ空</summary>
        public readonly SortedDictionary<string, double> Vanilla = new(StringComparer.Ordinal);
        /// <summary>選んであったスポーンの場所 (マップの番号 → 場所)</summary>
        public readonly SortedDictionary<int, List<Pin>> Spawns = new();
        /// <summary>初期値から変えた設定があるか (無ければ手を付けていない枠)</summary>
        public bool Changed;
    }

    // 属性を付ける人を絞るスイッチの下の設定 (AddOnTeamAssign)
    private const string TeamSwitch = "/AssignByTeam/";
    // 本編の設定・スポーンする場所・陣営の人数の上下限の行き先の頭 (TOHL の設定の鍵ではない)
    private const string VanillaPrefix = "vanilla.", SpawnPrefix = "spawn.", FactionPrefix = "faction.";
    /// <summary>行き先が TOHL の設定の鍵か</summary>
    internal static bool IsOption(Row r) => r.Target.Length > 0 && !r.Target.StartsWith(VanillaPrefix, StringComparison.Ordinal) && !r.Target.StartsWith(SpawnPrefix, StringComparison.Ordinal) && !r.Target.StartsWith(FactionPrefix, StringComparison.Ordinal);
    private static readonly (int id, string name)[] SpawnMaps = { (0, "Skeld"), (1, "MiraHQ"), (2, "Polus"), (4, "Airship"), (5, "Fungle") };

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
            if (r.Kind is 'S' or 'F') r.Selections = At(4).Split('|');
            else if (r.Kind == 'A') r.List = At(4);
            else if (r.Kind == 'W')
            {
                var n = At(4).Split(',');
                r.Min = Num(n[0]); r.Max = Num(n[1]);
            }
            else if (r.Kind == 'I')
            {
                var n = At(4).Split(',');
                if (n.Length < 3) continue;
                r.Min = Num(n[0]); r.Max = Num(n[1]); r.Step = Num(n[2]);
            }
            var mark = At(6);
            r.IsRole = mark.StartsWith('R');
            r.SameName = mark.Contains('N');
            r.Renamed = mark.Contains('=');
            r.ZeroWhenOff = mark.Contains('z');
            r.Told = mark.Contains('d');
            r.Closed = mark.Contains('k');
            if (mark.IndexOf('t') is >= 0 and var team && team + 1 < mark.Length) r.Team = mark[team + 1];
            int at = mark.IndexOf('r');
            if (at >= 0 && int.TryParse(mark[(at + 1)..], out int rate)) r.Rate = rate;
            var targets = r.Target.Split('|');
            r.Target = targets[0];
            t.Rows[id] = r;
            for (int i = 1; i < targets.Length; i++) t.More.Add(r.To(targets[i]));
        }
        return t;

        static double Num(string s) => double.Parse(s, NumberStyles.Float, CultureInfo.InvariantCulture);
    }

    /// <summary>この保存がこの表の MOD の物らしいか (0〜1)。表にある役職の番号が、保存にどれだけあるか</summary>
    public static double Score(Table t, IReadOnlyDictionary<int, int> values) =>
        t.Roles.Count == 0 ? 0 : t.Roles.Count(values.ContainsKey) / (double)t.Roles.Count;

    // ---- 保存の形 ----

    /// <summary>保存の JSON を枠ごとの値にする。読めなければ空</summary>
    public static List<Slot> ParseJson(string json)
    {
        var slots = new List<Slot>();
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
        if (doc.RootElement.TryGetProperty("AssignOptions", out var lists) && lists.ValueKind == JsonValueKind.Object)
            foreach (var p in lists.EnumerateObject())
            {
                if (!int.TryParse(p.Name, NumberStyles.Integer, CultureInfo.InvariantCulture, out int id) || p.Value.ValueKind != JsonValueKind.Object) continue;
                foreach (var s in p.Value.EnumerateObject())
                    if (int.TryParse(s.Name, NumberStyles.Integer, CultureInfo.InvariantCulture, out int slot) && slot >= 0 && slot < slots.Count && s.Value.ValueKind == JsonValueKind.Array)
                        slots[slot].Lists[id] = s.Value.EnumerateArray().Where(v => v.ValueKind == JsonValueKind.Number && v.TryGetInt32(out _)).Select(v => v.GetInt32()).Distinct().ToArray();
            }
        // 全部の枠で共通の値も、TOHL ではプリセットごとの設定へ写すことがある
        AddShared(slots, doc.RootElement);
        return slots;

        void Put(int slot, int id, JsonElement v)
        {
            while (slots.Count <= slot) slots.Add(new());
            if (v.ValueKind == JsonValueKind.Number && v.TryGetInt32(out int n)) slots[slot][id] = n;
        }
    }

    private const int MaxSlots = 32;

    /// <summary>全部の枠で共通の値を、別のファイルから足す (プリセットごとにファイルを分ける MOD)</summary>
    public static void AddShared(List<Slot> slots, string json)
    {
        if (string.IsNullOrWhiteSpace(json)) return;
        using var doc = JsonDocument.Parse(json.TrimStart('\uFEFF'));
        if (doc.RootElement.ValueKind == JsonValueKind.Object) AddShared(slots, doc.RootElement);
    }

    private static void AddShared(List<Slot> slots, JsonElement root)
    {
        if (!root.TryGetProperty("SingleOptions", out var singles) || singles.ValueKind != JsonValueKind.Object) return;
        foreach (var p in singles.EnumerateObject())
            if (int.TryParse(p.Name, NumberStyles.Integer, CultureInfo.InvariantCulture, out int id) && p.Value.ValueKind == JsonValueKind.Number && p.Value.TryGetInt32(out int n))
                foreach (var slot in slots)
                    if (slot.TryAdd(id, n)) slot.Shared.Add(id);
    }

    /// <summary>自分で決めたスポーンの場所のファイル (CustomSpawns.txt) の、選んである組を読む (マップの番号 → 場所)</summary>
    public static Dictionary<int, List<Pin>> ParseCustomSpawns(string json)
    {
        var result = new Dictionary<int, List<Pin>>();
        if (string.IsNullOrWhiteSpace(json)) return result;
        using var doc = JsonDocument.Parse(json.TrimStart('\uFEFF'));
        if (doc.RootElement.ValueKind != JsonValueKind.Object || !doc.RootElement.TryGetProperty("Presets", out var presets) || presets.ValueKind != JsonValueKind.Array) return result;
        int current = doc.RootElement.TryGetProperty("CurrentPresetId", out var c) && c.ValueKind == JsonValueKind.Number && c.TryGetInt32(out int n) ? n : 0;
        if (current < 0 || current >= presets.GetArrayLength() || presets[current].ValueKind != JsonValueKind.Object || !presets[current].TryGetProperty("SpawnMaps", out var maps) || maps.ValueKind != JsonValueKind.Object) return result;
        foreach (var m in maps.EnumerateObject())
        {
            int id = Array.FindIndex(SpawnMaps, x => x.name == m.Name || x.id.ToString(CultureInfo.InvariantCulture) == m.Name);
            if (id < 0 || m.Value.ValueKind != JsonValueKind.Object || !m.Value.TryGetProperty("Points", out var points) || points.ValueKind != JsonValueKind.Array) continue;
            var list = new List<Pin>();
            foreach (var p in points.EnumerateArray())
                if (p.ValueKind == JsonValueKind.Object && p.TryGetProperty("Position", out var pos) && pos.ValueKind == JsonValueKind.Object
                    && pos.TryGetProperty("x", out var x) && pos.TryGetProperty("y", out var y) && x.ValueKind == JsonValueKind.Number && y.ValueKind == JsonValueKind.Number)
                    list.Add(new(p.TryGetProperty("Name", out var name) && name.ValueKind == JsonValueKind.String ? name.GetString() : "", x.GetDouble(), y.GetDouble()));
            if (list.Count > 0) result[SpawnMaps[id].id] = list;
        }
        return result;
    }

    /// <summary>
    /// 書き出しの文字列 (%TOH-KOptions% など) を読む。値が 0 の設定は文字列に書かれないので、表の残りは 0 で埋める。
    /// 見出しを知らない時と、途中で切れている時は false
    /// </summary>
    public static bool ParseString(string text, Func<string, Table> tableOf, out Table table, out Dictionary<int, int> values, out string vanilla)
    {
        table = null; values = null; vanilla = null;
        if (string.IsNullOrEmpty(text)) return false;
        foreach (var (header, labels) in Headers)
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
            // 見出しが同じ MOD は、番号の合い方で見分ける。初期値が 0 でない設定は、ほぼ必ず文字列に書いてある
            table = labels.Select(tableOf).Where(t => t != null).MaxBy(t => found.Keys.Count(t.Rows.ContainsKey) - t.Rows.Values.Count(r => r.Default != 0 && r.Id >= 0 && !found.ContainsKey(r.Id)));
            if (table == null) return false;
            foreach (var row in table.Rows.Keys) found.TryAdd(row, 0);
            values = found;
            if (parts.Length > 1 && parts[1].Length > 0) vanilla = parts[1];
            return true;
        }
        return false;
    }

    private static readonly (string header, string[] labels)[] Headers =
    {
        ("%TOH-KOptions%", new[] { "TOHK" }), ("%TOH-POptions%", new[] { "TOHP" }), ("%TOH-hamoOptions%", new[] { "TOHhm" }), ("%TOH-ShellOptions%", new[] { "TOHShell" }), ("%TOHOptions%", new[] { "TOHY", "TOHZ" }),
    };

    // ---- 変換 ----

    /// <param name="targetOf">TOHL の設定を鍵で引く (無ければ null)</param>
    /// <param name="customSpawns">自分で決めたスポーンの場所 (設定とは別のファイルにある。無ければ null)</param>
    public static Result Convert(Table t, IReadOnlyDictionary<int, int> values, Func<string, ITarget> targetOf, IReadOnlyDictionary<int, List<Pin>> customSpawns = null)
    {
        var result = new Result();
        // 効いている値を写した先 (親のスイッチを入れてよい物)
        var live = new HashSet<string>();
        // 中身の役職を写せなかったので、入れても空になるスイッチ
        var hollow = new List<string>();
        var lists = (values as Slot)?.Lists;
        var shared = (values as Slot)?.Shared;
        // 保存に無い設定 (古いバージョンの保存) は、その MOD の初期値のままとみなす
        int Value(Row r) => values.TryGetValue(r.Id, out int v) ? v : r.Default;

        foreach (var r in t.All)
        {
            int v = Value(r);
            if (r.Target.Length > 0 && GateOpen(r, true)) live.Add(r.Target);
            if (v != r.Default && values.ContainsKey(r.Id) && shared?.Contains(r.Id) != true) result.Changed = true;
            if (r.Told && v != r.Default && GateOpen(r, true)) result.DroppedRoom.Add(r.Name);
            if (r.Target.Length > 0 && !IsOption(r)) continue;   // 下の Vanilla と Spawns で写す
            if (r.IsRole)
            {
                double chance = Chance(r);
                if (r.Target.Length == 0)
                {
                    if (chance > 0) (r.SameName ? result.DifferentRoles : result.MissingRoles).Add(r.Name);
                    continue;
                }
                if (targetOf(r.Target) is { } role) Set(r, role, chance);
                if (chance > 0 && result.Values.ContainsKey(r.Target))
                {
                    result.Roles++;
                    if (r.Renamed) result.Renamed.Add((r.Name, r.Target));
                }
                continue;
            }
            if (r.Kind == 'A') continue;
            if (r.Target.Length == 0)
            {
                if (v != r.Default && RoleOf(r) is { Target.Length: > 0 } owner && r.Kind is 'B' or 'I' or 'S' or 'F' && !IsRate(r)) Drop(owner);
                continue;
            }
            if (targetOf(r.Target) is not { } to) continue;
            switch (r.Kind)
            {
                case 'B':
                    if (to.IsSwitch) result.Values[r.Target] = v != 0 && GateOpen(r) ? 1 : 0;
                    // 「この陣営にも付く」の入り切りは、陣営ごとの上限へ。切ってある陣営だけを 0 人にする
                    else if (v == 0 && r.Target.EndsWith("Maximum", StringComparison.Ordinal))
                    {
                        result.Values[r.Target] = 0;
                        OpenTeam(r.Target);
                    }
                    break;
                case 'I' when r.Target.Contains(TeamSwitch):
                    // 陣営ごとの上限は、変えてある時だけスイッチごと入れる
                    if (v == r.Default) break;
                    Set(r, to, Number(r, v));
                    OpenTeam(r.Target);
                    break;
                // 出る割合を持つ物を、入れるかどうかだけの設定へ
                case 'I' when to.IsSwitch:
                    result.Values[r.Target] = Number(r, v) > 0 && GateOpen(r) ? 1 : 0;
                    break;
                case 'I' when r.ZeroWhenOff:
                    double limit = GateOpen(r, true) ? Number(r, v) : 0;
                    if (limit > 0) Set(r, to, limit);
                    else result.Values[r.Target] = 0;
                    break;
                case 'I':
                    Set(r, to, Number(r, v));
                    break;
                case 'S' when r.Closed && !GateOpen(r, true):
                    result.Values[r.Target] = 1;
                    break;
                case 'S' when v >= 0 && v < r.Selections.Length:
                    var name = r.Selections[v];
                    if (to.Selections != null)
                    {
                        int i = Array.FindIndex(to.Selections, s => string.Equals(s, name, StringComparison.OrdinalIgnoreCase));
                        if (i >= 0) result.Values[r.Target] = i;
                        else if (RoleOf(r) is { } o) Drop(o);
                    }
                    // 向きが逆の入り切りは、表の側で「ColoredOn|ColoredOff」の順に書いてある
                    else if (to.IsSwitch)
                    {
                        if (name is "ColoredOn" or "ColoredOff") result.Values[r.Target] = name == "ColoredOn" ? 1 : 0;
                        else if (RoleOf(r) is { } o) Drop(o);
                    }
                    else if (Percent(name) is { } p) Set(r, to, p);
                    break;
                case 'F' when v >= 0 && to.Selections != null:
                    int pick = v < r.Selections.Length ? Pick(to, r.Selections[v]) : -1;
                    if (pick >= 0) result.Values[r.Target] = pick;
                    else
                    {
                        if (RoleOf(r) is { } o) Drop(o);
                        // 「他の役職の能力も持つ」だけが入って、役職が空になるのを防ぐ
                        if (t.Rows.TryGetValue(r.Parent, out var p) && p.Kind == 'B' && p.Target.Length > 0 && r.Target.StartsWith(p.Target + "/", StringComparison.Ordinal)) hollow.Add(p.Target);
                    }
                    break;
            }
        }
        foreach (var key in hollow) result.Values[key] = 0;
        if (lists != null) CopyLists();
        Vanilla();
        Spawns();
        Composition();
        Factions();
        OpenParents();
        // 制限そのものを使わない時は、0 (無制限) を書いておかない (後で手で入れた時に初期値から始まるように)
        foreach (var r in t.All)
            if (r.ZeroWhenOff && result.Values.GetValueOrDefault(r.Target) == 0 && result.Values.GetValueOrDefault(r.Target[..r.Target.LastIndexOf('/')]) == 0) result.Values.Remove(r.Target);
        result.Rounded.RemoveAll(x => !result.Values.ContainsKey(x.key));
        return result;

        // 本編の設定。元の MOD は、全部が初期値の枠を「まだ決めていない」とみなして当てない
        void Vanilla()
        {
            var rows = t.Rows.Values.Where(r => r.Target.StartsWith(VanillaPrefix, StringComparison.Ordinal)).ToList();
            if (rows.All(r => Value(r) == r.Default)) return;
            foreach (var r in rows) result.Vanilla[r.Target[VanillaPrefix.Length..]] = r.Kind == 'B' ? Value(r) != 0 ? 1 : 0 : Math.Round(Number(r, Value(r)), 4);
        }

        // ランダムスポーンの場所。元は「選んだ場所だけ (1 つも選んでいなければ全部)」なので、選んであればピンにして、ピンだけに出す
        void Spawns()
        {
            var own = t.Rows.Values.FirstOrDefault(r => r.Target == SpawnPrefix + "on");
            bool useOwn = own != null && Value(own) != 0 && GateOpen(own, true);
            foreach (var (id, map) in SpawnMaps)
            {
                string key = $"MapOption_{map}/RandomSpawn", at = SpawnPrefix + id.ToString(CultureInfo.InvariantCulture);
                var mine = useOwn && customSpawns != null && customSpawns.TryGetValue(id, out var c) ? c : null;
                var picked = t.Rows.Values.Where(r => r.Target == at && Value(r) != 0 && GateOpen(r, true)).Select(r => new Pin(r.Name, r.Min, r.Max)).ToList();
                if (mine != null)
                {
                    picked.AddRange(t.Rows.Values.Where(r => r.Target == SpawnPrefix + "custom" && Value(r) != 0 && GateOpen(r, true) && r.Min <= mine.Count).Select(r => mine[(int)r.Min - 1]));
                    if (picked.Count == 0)
                    {
                        if (result.Values.GetValueOrDefault(key) != 0) picked.AddRange(t.Rows.Values.Where(r => r.Target == at).Select(r => new Pin(r.Name, r.Min, r.Max)));
                        picked.AddRange(mine);
                    }
                }
                if (picked.Count == 0 || targetOf(key + "/CustomSpawn/CustomSpawnOnly") == null) continue;
                result.Spawns[id] = picked;
                result.Values[key] = result.Values[key + "/CustomSpawn"] = result.Values[key + "/CustomSpawn/CustomSpawnOnly"] = 1;
                live.Add(key);
            }
        }

        // 人数ごとの構成。元は決めてある人数だけを上書きし、ほかの人数は全体の人数で配る。TOHL は全部の人数を決める作りなので、残りを全体の人数で埋める
        void Composition()
        {
            const string at = "PlayerCountComposition";
            var rows = t.All.Where(r => r.Target.StartsWith(at + "/", StringComparison.Ordinal)).ToList();
            if (rows.Count == 0) return;
            bool on = result.Values.GetValueOrDefault(at) != 0 && result.Values.GetValueOrDefault("AssignMode") != 0;
            result.Values[at] = on ? 1 : 0;
            foreach (var r in rows)
                if (!on || !GateOpen(r, true)) result.Values.Remove(r.Target);
            if (!on) return;
            for (int n = 3; n <= 15; n++)
                foreach (var type in new[] { "Impostor", "Madmate", "Crewmate", "Neutral" })
                {
                    string low = $"{at}/{at}.{n}.{type}.Min", high = $"{at}/{at}.{n}.{type}.Max";
                    if (targetOf(low) is not { } lowTo || targetOf(high) is not { } highTo) continue;
                    if (!result.Values.TryGetValue(low, out int min) || !result.Values.TryGetValue(high, out int max))
                    {
                        min = result.Values.GetValueOrDefault("AssignMode/RoleTypeMin." + type);
                        max = result.Values.GetValueOrDefault("AssignMode/RoleTypeMax." + type);
                        // インポスターの最多 0 は「本編のインポスター数」の意味なので、その人数にする (分からなければ TOHL の初期値)
                        if (type == "Impostor" && max == 0)
                        {
                            if (!result.Vanilla.TryGetValue("NumImpostors", out double imps) || imps < 1) continue;
                            min = max = (int)imps;
                        }
                    }
                    if (min > max) (min, max) = (max, min);
                    result.Values[low] = Math.Min(min, lowTo.Count - 1);
                    result.Values[high] = Math.Min(max, highTo.Count - 1);
                }
        }

        // 陣営ごとの人数の上下限を、いつも守る MOD。クルーの役職は残りを埋める作りなので、TOHL では人数ごとの構成にする。
        // 入れた役職の数より多い枠は、ただのクルーメイトになってしまうので、入れた役職の数までにする
        void Factions()
        {
            const string at = "PlayerCountComposition";
            var rows = t.Rows.Values.Where(r => r.Target.StartsWith(FactionPrefix, StringComparison.Ordinal)).ToDictionary(r => r.Target[FactionPrefix.Length..]);
            if (rows.Count == 0 || targetOf(at) == null) return;
            int Of(string key) => rows.TryGetValue(key, out var r) ? (int)Number(r, Value(r)) : 0;
            int Roles(char team) => t.Rows.Values.Where(r => r.IsRole && r.Team == team && r.Target.Length > 0 && result.Values.GetValueOrDefault(r.Target) > 0)
                .Sum(r => targetOf(r.Target + "/Maximum") is { Step: > 0 } max ? (int)(max.Min + max.Step * result.Values.GetValueOrDefault(r.Target + "/Maximum")) : 1);
            int madmates = Roles('m'), neutrals = Roles('n'), jackals = Roles('j');
            bool auto = rows.TryGetValue("auto", out var sw) && Value(sw) != 0;
            for (int n = 3; n <= 15; n++)
            {
                // 人数に合わせて上下限を替える設定。決めてある人数のうち、今の人数以下で一番大きい物
                string set = "";
                if (auto)
                    for (int i = 0, best = 0; rows.ContainsKey($"cap.{i}"); i++)
                        if (Of($"cap.{i}") is > 0 and var cap && cap <= n && cap > best) { best = cap; set = $"{i}."; }
                (int min, int max) Range(string team, int limit)
                {
                    int max = Math.Min(Of($"{set}{team}.Max"), limit);
                    return (Math.Min(Of($"{set}{team}.Min"), max), max);
                }
                int impostors = Math.Clamp(Of($"{set}Impostor.Max"), 1, Math.Max(1, Math.Min(3, (n - 1) / 2))), others = n - impostors;
                var neutral = Range("Neutral", neutrals);
                // 別の陣営として数えているジャッカルの組も、TOHL ではニュートラル
                neutral = (neutral.min + Math.Min(Of("Jackal.Min"), jackals), neutral.max + Math.Min(Of("Jackal.Max"), jackals));
                // 小さい部屋で、インポスター以外の人数を超えないようにする
                neutral = (Math.Min(neutral.min, others), Math.Min(neutral.max, others));
                var madmate = (min: Math.Min(Of("Madmate.Min"), Math.Min(madmates, others - neutral.min)), max: Math.Min(Of("Madmate.Max"), Math.Min(madmates, others - neutral.min)));
                Put("Impostor", impostors, impostors);
                Put("Neutral", neutral.min, neutral.max);
                Put("Madmate", madmate.min, madmate.max);
                Put("Crewmate", others - neutral.max - madmate.max, others - neutral.min - madmate.min);

                void Put(string type, int min, int max)
                {
                    foreach (var (end, value) in new[] { ("Min", min), ("Max", max) })
                        if (targetOf($"{at}/{at}.{n}.{type}.{end}") is { } to) result.Values[$"{at}/{at}.{n}.{type}.{end}"] = Math.Clamp(value, 0, to.Count - 1);
                }
            }
            result.Values["AssignMode"] = result.Values[at] = 1;
        }

        // 出ない役職の設定は、知らせに数えない
        void Drop(Row owner)
        {
            if (owner != null && (!owner.IsRole || Chance(owner) > 0)) result.Dropped[owner.Name] = result.Dropped.GetValueOrDefault(owner.Name) + 1;
        }

        void OpenTeam(string key)
        {
            int at = key.IndexOf(TeamSwitch, StringComparison.Ordinal);
            if (at >= 0) result.Values[key[..(at + TeamSwitch.Length - 1)]] = 1;
        }

        // 役職の名前 → 選ぶ番号 (無い役職・選べない役職は -1)
        int Pick(ITarget to, string role)
        {
            int i = role.Length == 0 ? -1 : Array.IndexOf(to.Selections, role);
            return i >= 0 && to.CanSelect(i) ? i : -1;
        }

        void CopyLists()
        {
            int groups = 0;
            foreach (var r in t.Rows.Values)
            {
                if (r.Kind != 'A' || !lists.TryGetValue(r.Id, out var ids) || ids.Length == 0) continue;
                result.Changed = true;
                var owner = RoleOf(r);
                // 一覧の役職・属性の、TOHL での名前 (無い物は飛ばす)
                var names = ids.Select(id => t.Rows.TryGetValue(id, out var x) && x.IsRole ? x.Target : "").Where(n => n.Length > 0).ToList();
                switch (r.List)
                {
                    case "addon":
                        int given = names.Count(n => GiveAddon(r.Target, n));
                        for (int i = given; i < ids.Length; i++) Drop(owner);
                        break;
                    case "list":
                        // 行き先の番号は 0 から順
                        int at = 0, put = 0;
                        var head = r.Target.TrimEnd('0');
                        while (result.Values.ContainsKey(head + at)) at++;
                        foreach (var n in names)
                            if (targetOf(head + at) is { Selections: not null } to && Pick(to, n) is >= 0 and var i) { result.Values[head + at] = i; at++; put++; }
                        for (int i = put; i < ids.Length; i++) Drop(owner);
                        // 陣営ごとの一覧の役職が TOHL に 1 つも無い時は、その陣営の全員に付かないよう上限を 0 にする
                        if (put == 0 && t.Rows.TryGetValue(r.Parent, out var limit) && limit.Target.EndsWith("Maximum", StringComparison.Ordinal)) { result.Values[limit.Target] = 0; OpenTeam(limit.Target); }
                        else if (put > 0) OpenTeam(r.Target);
                        break;
                    case "group":
                        // TOHL に無い役職は出ないので、残りが 1 つ以下の組は要らない
                        if (names.Count < 2) break;
                        string Key(int i) => $"{r.Target}/NotTogether{groups + 1}{(i == 0 ? "A" : i == 1 ? "B" : $"_{i + 1}")}";
                        var picks = names.Select(n => targetOf(Key(0)) is { Selections: not null } to ? Pick(to, n) : -1).Where(i => i >= 0).ToList();
                        if (picks.Count < 2 || targetOf(Key(picks.Count - 1)) == null) { Drop(r); break; }
                        for (int i = 0; i < picks.Count; i++) result.Values[Key(i)] = picks[i];
                        result.Values[r.Target] = 1;
                        groups++;
                        break;
                    default:
                        if (owner is { Target.Length: > 0 }) Drop(owner);
                        break;
                }
            }
        }

        // 役職に属性を付けるスイッチを入れる。元で切ってあった親を入れる時は、ほかの属性が一緒に付かないようにする
        bool GiveAddon(string role, string addon)
        {
            var give = addon switch { "AddWatch" => "Watching", "AddSeer" => "Seeing", "AddLight" => "Lighting", "TieBreaker" => "Tiebreaker", _ => addon };
            foreach (var (parent, child) in new[] { ("AddOnBuffAssign", addon), ("AddOnDebuffAssign", addon), ("addaddons", "Give" + give) })
            {
                string at = $"{role}/{parent}", key = $"{at}/{child}";
                if (targetOf(key) is not { IsSwitch: true }) continue;
                if (result.Values.GetValueOrDefault(at, 1) == 0)
                    foreach (var other in result.Values.Keys.Where(k => k.StartsWith(at + "/", StringComparison.Ordinal)).ToList()) result.Values[other] = 0;
                result.Values[at] = result.Values[key] = 1;
                return true;
            }
            return false;
        }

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
