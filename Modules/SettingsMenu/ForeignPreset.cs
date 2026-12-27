using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace TownOfHostL.SettingsUI;

internal static class ForeignPreset
{
    internal interface ITarget
    {
        bool IsSwitch { get; }
        string[] Selections { get; }
        double Min { get; }
        double Step { get; }
        int Count { get; }
        bool CanSelect(int index);
    }

    internal sealed class Slot : Dictionary<int, int>
    {
        public readonly Dictionary<int, int[]> Lists = new();
        public HashSet<int> Shared = new();
    }

    internal readonly record struct Pin(string Name, double X, double Y);

    internal sealed class Row
    {
        public int Id, Parent, Default, Rate = -1;
        public char Kind;
        public double Min, Max, Step;
        public string[] Selections;
        public string Target = "", Name = "";
        public string List = "";
        public bool ZeroWhenOff;
        public char Team;
        public bool Closed;
        public bool Told;
        public Row To(string target) { var r = (Row)MemberwiseClone(); r.Target = target; return r; }
        public bool IsRole, SameName, Renamed;
    }

    internal sealed class Table
    {
        public string Label, Version;
        public readonly Dictionary<int, Row> Rows = new();
        public readonly List<Row> More = new();
        public IEnumerable<Row> All => Rows.Values.Concat(More);
        private List<int> _roles;
        public List<int> Roles => _roles ??= Rows.Values.Where(r => r.IsRole).Select(r => r.Id).ToList();
    }

    internal sealed class Result
    {
        public readonly Dictionary<string, int> Values = new();
        public int Roles;
        public readonly List<string> MissingRoles = new();
        public readonly List<string> DifferentRoles = new();
        public readonly List<(string from, string to)> Renamed = new();
        public readonly List<(string key, double from, double to)> Rounded = new();
        public readonly Dictionary<string, int> Dropped = new();
        public readonly List<string> DroppedRoom = new();
        public readonly SortedDictionary<string, double> Vanilla = new(StringComparer.Ordinal);
        public readonly SortedDictionary<int, List<Pin>> Spawns = new();
        public bool Changed;
    }

    private const string TeamSwitch = "/AssignByTeam/";
    private const string VanillaPrefix = "vanilla.", SpawnPrefix = "spawn.", FactionPrefix = "faction.";
    internal static bool IsOption(Row r) => r.Target.Length > 0 && !r.Target.StartsWith(VanillaPrefix, StringComparison.Ordinal) && !r.Target.StartsWith(SpawnPrefix, StringComparison.Ordinal) && !r.Target.StartsWith(FactionPrefix, StringComparison.Ordinal);
    private static readonly (int id, string name)[] SpawnMaps = { (0, "Skeld"), (1, "MiraHQ"), (2, "Polus"), (4, "Airship"), (5, "Fungle") };

    private const string TableHeader = "#TOHL-import 1";

    public static Table ParseTable(string text) => ParseTable(text.Split('\n'));

    public static Table ParseTable(System.Collections.Generic.IEnumerable<string> rows)
    {
        var t = new Table();
        foreach (var raw in rows)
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

    public static double Score(Table t, IReadOnlyDictionary<int, int> values) =>
        t.Roles.Count == 0 ? 0 : t.Roles.Count(values.ContainsKey) / (double)t.Roles.Count;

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
            else Put(0, id, p.Value);
        }
        if (doc.RootElement.TryGetProperty("AssignOptions", out var lists) && lists.ValueKind == JsonValueKind.Object)
            foreach (var p in lists.EnumerateObject())
            {
                if (!int.TryParse(p.Name, NumberStyles.Integer, CultureInfo.InvariantCulture, out int id) || p.Value.ValueKind != JsonValueKind.Object) continue;
                foreach (var s in p.Value.EnumerateObject())
                    if (int.TryParse(s.Name, NumberStyles.Integer, CultureInfo.InvariantCulture, out int slot) && slot >= 0 && slot < slots.Count && s.Value.ValueKind == JsonValueKind.Array)
                        slots[slot].Lists[id] = s.Value.EnumerateArray().Where(v => v.ValueKind == JsonValueKind.Number && v.TryGetInt32(out _)).Select(v => v.GetInt32()).Distinct().ToArray();
            }
        AddShared(slots, doc.RootElement);
        return slots;

        void Put(int slot, int id, JsonElement v)
        {
            while (slots.Count <= slot) slots.Add(new());
            if (v.ValueKind == JsonValueKind.Number && v.TryGetInt32(out int n)) slots[slot][id] = n;
        }
    }

    private const int MaxSlots = 32;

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
            if (bar is >= 0 and < 6) body = body[(bar + 1)..];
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

    public static Result Convert(Table t, IReadOnlyDictionary<int, int> values, Func<string, ITarget> targetOf, IReadOnlyDictionary<int, List<Pin>> customSpawns = null)
    {
        var result = new Result();
        var live = new HashSet<string>();
        var hollow = new List<string>();
        var lists = (values as Slot)?.Lists;
        var shared = (values as Slot)?.Shared;
        int Value(Row r) => values.TryGetValue(r.Id, out int v) ? v : r.Default;

        foreach (var r in t.All)
        {
            int v = Value(r);
            if (r.Target.Length > 0 && GateOpen(r, true)) live.Add(r.Target);
            if (v != r.Default && values.ContainsKey(r.Id) && shared?.Contains(r.Id) != true) result.Changed = true;
            if (r.Told && v != r.Default && GateOpen(r, true)) result.DroppedRoom.Add(r.Name);
            if (r.Target.Length > 0 && !IsOption(r)) continue;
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
                    else if (v == 0 && r.Target.EndsWith("Maximum", StringComparison.Ordinal))
                    {
                        result.Values[r.Target] = 0;
                        OpenTeam(r.Target);
                    }
                    break;
                case 'I' when r.Target.Contains(TeamSwitch):
                    if (v == r.Default) break;
                    Set(r, to, Number(r, v));
                    OpenTeam(r.Target);
                    break;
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
        foreach (var r in t.All)
            if (r.ZeroWhenOff && result.Values.GetValueOrDefault(r.Target) == 0 && result.Values.GetValueOrDefault(r.Target[..r.Target.LastIndexOf('/')]) == 0) result.Values.Remove(r.Target);
        result.Rounded.RemoveAll(x => !result.Values.ContainsKey(x.key));
        return result;

        void Vanilla()
        {
            var rows = t.Rows.Values.Where(r => r.Target.StartsWith(VanillaPrefix, StringComparison.Ordinal)).ToList();
            if (rows.All(r => Value(r) == r.Default)) return;
            foreach (var r in rows) result.Vanilla[r.Target[VanillaPrefix.Length..]] = r.Kind == 'B' ? Value(r) != 0 ? 1 : 0 : Math.Round(Number(r, Value(r)), 4);
        }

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
                neutral = (neutral.min + Math.Min(Of("Jackal.Min"), jackals), neutral.max + Math.Min(Of("Jackal.Max"), jackals));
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

        void Drop(Row owner)
        {
            if (owner != null && (!owner.IsRole || Chance(owner) > 0)) result.Dropped[owner.Name] = result.Dropped.GetValueOrDefault(owner.Name) + 1;
        }

        void OpenTeam(string key)
        {
            int at = key.IndexOf(TeamSwitch, StringComparison.Ordinal);
            if (at >= 0) result.Values[key[..(at + TeamSwitch.Length - 1)]] = 1;
        }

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
                var names = ids.Select(id => t.Rows.TryGetValue(id, out var x) && x.IsRole ? x.Target : "").Where(n => n.Length > 0).ToList();
                switch (r.List)
                {
                    case "addon":
                        int given = names.Count(n => GiveAddon(r.Target, n));
                        for (int i = given; i < ids.Length; i++) Drop(owner);
                        break;
                    case "list":
                        int at = 0, put = 0;
                        var head = r.Target.TrimEnd('0');
                        while (result.Values.ContainsKey(head + at)) at++;
                        foreach (var n in names)
                            if (targetOf(head + at) is { Selections: not null } to && Pick(to, n) is >= 0 and var i) { result.Values[head + at] = i; at++; put++; }
                        for (int i = put; i < ids.Length; i++) Drop(owner);
                        if (put == 0 && t.Rows.TryGetValue(r.Parent, out var limit) && limit.Target.EndsWith("Maximum", StringComparison.Ordinal)) { result.Values[limit.Target] = 0; OpenTeam(limit.Target); }
                        else if (put > 0) OpenTeam(r.Target);
                        break;
                    case "group":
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
            if (want > 0 && i == 0 && to.Min == 0 && to.Count > 1) i = 1;
            result.Values[r.Target] = i;
            double got = to.Min + to.Step * i;
            if (Math.Abs(got - want) > 0.001 && (!r.IsRole || want > 0) && (RoleOf(r) is not { } o || Chance(o) > 0)) result.Rounded.Add((r.Target, want, got));
        }

        double Chance(Row r)
        {
            int v = Value(r);
            if (r.Kind == 'S')
            {
                double p = v >= 0 && v < r.Selections.Length ? Percent(r.Selections[v]) ?? 0 : 0;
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

        bool GateOpen(Row r, bool all = false)
        {
            var key = r.Target;
            for (int n = 0; n < 16 && t.Rows.TryGetValue(r.Parent, out var p); n++, r = p)
            {
                if (p.IsRole) break;
                if (p.Kind != 'B') continue;
                bool parentHere = p.Target.Length > 0 && key.StartsWith(p.Target + "/", StringComparison.Ordinal);
                if ((all || !parentHere) && Value(p) == 0) return false;
            }
            return true;
        }
    }

    private static double Number(Row r, int index)
    {
        int count = (int)((decimal)(r.Max - r.Min) / (decimal)r.Step) + 1;
        index = index < 0 ? count - 1 : index % count;
        return r.Min + r.Step * index;
    }

    private static double? Percent(string s)
    {
        if (s == "RoleOff") return 0;
        if (s == "RoleRate") return 100;
        var m = Regex.Match(s, @"^[A-Za-z]+(\d+)\z");
        return m.Success ? double.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture) : null;
    }
}
