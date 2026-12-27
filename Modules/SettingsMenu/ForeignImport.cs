using System;
using TownOfHostL.Roles.Core;
using TownOfHostL.Modules;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace TownOfHostL.SettingsUI;

internal static class ForeignImport
{
    private const string Tag = "ForeignImport";
    private const int MaxJson = 16 * 1024 * 1024;
    private const double MinScore = 0.3;

    private static readonly (string dir, string files, string[] labels, string[] configs)[] Sources =
    {
        ("TOHK_DATA/SaveData", "Options_TOHkv4.json", new[] { "TOHK" }, new[] { "com.kymario.townofhost-k.cfg" }),
        ("TOHP_DATA/SaveData", "Options_TOH*v4.json", new[] { "TOHP" }, new[] { "com.satokazoku.TownOfHost-Pko.cfg" }),
        ("TOHhm_DATA/SaveData", "Options_TOHhmv4.json", new[] { "TOHhm", "TOHShell" }, new[] { "com.rar006.TownOfHost-hamo.cfg", "com.rar006.TownOfHost-Shell.cfg" }),
        ("TOHY_DATA/SaveData/Presets", "Preset_*.json", new[] { "TOHY" }, new[] { "com.yumenopai.townofhosty.cfg" }),
        ("TOHY_DATA/SaveData", "Options_TOHY.json", new[] { "TOHY" }, new[] { "com.yumenopai.townofhosty.cfg" }),
        ("TOHZ_DATA/SaveData/Presets", "Preset_*.json", new[] { "TOHZ" }, new[] { "com.botsu221211.townofhostzero.cfg" }),
        ("EndKnot_DATA/SaveData", "Options.json", new[] { "EndKnot" }, new[] { "EndKnot.cfg", "cf13a94a-1671-41f1-85a8-3e32770cf09e.cfg" }),
    };

    private static readonly string[] AllLabels = { "TOHK", "TOHP", "TOHhm", "TOHShell", "TOHY", "TOHZ", "EndKnot" };
    private static readonly Dictionary<string, ForeignPreset.Table> Tables = new();

    private static ForeignPreset.Table TableOf(string label)
    {
        if (Tables.TryGetValue(label, out var t)) return t;
        var rows = TownOfHostL.Modules.EmbeddedText.Table(label);
        return Tables[label] = rows == null ? null : ForeignPreset.ParseTable(rows);
    }

    private sealed class Target : ForeignPreset.ITarget
    {
        public bool IsSwitch { get; init; }
        public string[] Selections { get; init; }
        public double Min { get; init; }
        public double Step { get; init; }
        public int Count { get; init; }
        public FilterOptionItem Roles { get; init; }
        public bool CanSelect(int index) => Roles == null || (index < Roles.Sele.Count && Roles.IsSelectable(Roles.Sele[index]));
    }

    private static ForeignPreset.ITarget TargetOf(string key)
    {
        if (!OptionItem.TryGetByKey(key, out var o) || o.IsSingleValue) return null;
        var opt = MenuOpt.Of(o);
        return o switch
        {
            IntegerOptionItem i => new Target { Min = i.Rule.MinValue, Step = i.Rule.Step, Count = opt.Count },
            FloatOptionItem f => new Target { Min = (double)(decimal)f.Rule.MinValue, Step = (double)(decimal)f.Rule.Step, Count = opt.Count },
            FilterOptionItem f => new Target { Selections = f.Selections, Count = f.Sele.Count, Roles = f },
            StringOptionItem s => new Target { Selections = s.Selections, IsSwitch = opt.IsToggle, Count = opt.Count },
            BooleanOptionItem => new Target { IsSwitch = true, Count = 2 },
            _ => null,
        };
    }

    public static string ImportAll()
    {
        int added = 0, same = 0, failed = 0;
        var from = new List<string>();
        string lastReport = null;
        var seen = new HashSet<string>();
        foreach (var root in Roots())
            foreach (var (dir, pattern, labels, configs) in Sources)
                foreach (var file in Find(Path.Combine(root, dir), pattern))
                    One(file, labels, Names(root, configs));
        foreach (var pattern in new[] { "Options*.json", "Preset_*.json" })
            foreach (var file in Find(PresetStore.ShareDir, pattern)) One(file, AllLabels, null);

        if (from.Count == 0 && failed == 0) return string.Format(Tr("ForeignPreset.NotFound"), PresetStore.ShareDir);
        if (added == 0) return Tr(failed > 0 ? "ForeignPreset.Failed" : same > 0 ? "ForeignPreset.NothingNew" : "ForeignPreset.Empty");
        var text = string.Format(Tr("ForeignPreset.Imported"), string.Join(", ", from.Distinct()), added);
        return added == 1 && lastReport != null ? text + " " + lastReport : text;

        void One(string file, string[] labels, Dictionary<int, string> names)
        {
            try
            {
                if (!seen.Add(Path.GetFullPath(file))) return;
                if (new FileInfo(file).Length > MaxJson) { failed++; return; }
                var slots = ForeignPreset.ParseJson(File.ReadAllText(file));
                if (slots.Count == 0) return;
                var table = labels.Select(TableOf).Where(t => t != null).MaxBy(t => ForeignPreset.Score(t, slots[0]));
                if (table == null || slots[0].Count == 0) return;
                if (ForeignPreset.Score(table, slots[0]) < MinScore) { Logger.Info($"どの MOD の設定か分からないので読まない: {file}", Tag); failed++; return; }
                from.Add(DisplayName(table));
                AddShared(file, table, slots);
                int first = Regex.Match(Path.GetFileNameWithoutExtension(file), @"^Preset_(\d{1,2})\z") is { Success: true } m ? int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture) : 0;
                var contents = new HashSet<string>();
                var spawns = CustomSpawns(file);
                for (int i = 0; i < slots.Count; i++)
                {
                    var result = ForeignPreset.Convert(table, slots[i], TargetOf, spawns);
                    if (!result.Changed || result.Roles == 0) continue;
                    var body = Body(result, null);
                    if (!contents.Add(body)) continue;
                    var slotName = names != null && names.TryGetValue(first + i, out var n) ? n : (first + i + 1).ToString(CultureInfo.InvariantCulture);
                    var saved = Save($"{table.Label}_{slotName}", table, result, body, out bool exists);
                    if (exists) { same++; continue; }
                    if (saved == null) { failed++; continue; }
                    added++;
                    lastReport = Summary(result);
                }
            }
            catch (Exception e) { failed++; Logger.Warn($"{file} を読めません: {e.Message}", Tag); }
        }
    }

    private static void AddShared(string file, ForeignPreset.Table table, List<ForeignPreset.Slot> slots)
    {
        if (!Path.GetFileName(file).StartsWith("Preset_", StringComparison.OrdinalIgnoreCase)) return;
        try
        {
            var dir = Path.GetDirectoryName(Path.GetFullPath(file));
            bool own = string.Equals(Path.GetFileName(dir), "Presets", StringComparison.OrdinalIgnoreCase);
            foreach (var f in Find(own ? Path.GetDirectoryName(dir) : dir, own ? "Options*.json" : $"Options_{table.Label}.json"))
                if (new FileInfo(f).Length <= MaxJson) { ForeignPreset.AddShared(slots, File.ReadAllText(f)); return; }
        }
        catch (Exception e) { Logger.Info($"共通の値を読めません: {e.Message}", Tag); }
    }

    private static Dictionary<int, List<ForeignPreset.Pin>> CustomSpawns(string file)
    {
        try
        {
            var dir = Path.GetDirectoryName(Path.GetFullPath(file));
            foreach (var d in new[] { dir, Path.GetDirectoryName(dir) })
            {
                var path = d == null ? null : Path.Combine(d, "CustomSpawns.txt");
                if (path != null && File.Exists(path) && new FileInfo(path).Length <= MaxJson) return ForeignPreset.ParseCustomSpawns(File.ReadAllText(path));
            }
        }
        catch (Exception e) { Logger.Info($"スポーンの場所を読めません: {e.Message}", Tag); }
        return null;
    }

    private static IEnumerable<string> Roots()
    {
        var here = Path.GetFullPath(".");
        yield return here;
        string[] siblings = Array.Empty<string>();
        try
        {
            var parent = Path.GetDirectoryName(here.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
            if (!OperatingSystem.IsAndroid() && parent != null) siblings = Directory.GetDirectories(parent);
        }
        catch (Exception e) { Logger.Info($"隣のフォルダを見られません: {e.Message}", Tag); }
        foreach (var d in siblings)
            if (!string.Equals(d, here, StringComparison.OrdinalIgnoreCase)) yield return d;
    }

    private static string[] Find(string dir, string pattern)
    {
        try { return Directory.Exists(dir) ? Directory.GetFiles(dir, pattern).OrderBy(f => f, StringComparer.OrdinalIgnoreCase).ToArray() : Array.Empty<string>(); }
        catch (Exception) { return Array.Empty<string>(); }
    }

    private static Dictionary<int, string> Names(string root, string[] configs)
    {
        var names = new Dictionary<int, string>();
        foreach (var c in configs)
            try
            {
                var path = Path.Combine(root, "BepInEx", "config", c);
                if (!File.Exists(path)) continue;
                foreach (var line in File.ReadLines(path))
                    if (Regex.Match(line, @"^Preset(\d{1,2})\s*=\s*(.+?)\s*\z") is { Success: true } m && !Regex.IsMatch(m.Groups[2].Value, @"^Preset_\d+\z"))
                        names[int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture) - 1] = m.Groups[2].Value;
            }
            catch (Exception) { }
        return names;
    }

    public static string FromString(string source, out string summary, out string label)
    {
        summary = label = null;
        if (string.IsNullOrEmpty(source) || source.Length > 512 * 1024) return null;
        if (!ForeignPreset.ParseString(source, TableOf, out var table, out var values, out var vanilla)) return null;
        var result = ForeignPreset.Convert(table, values, TargetOf);
        Log(table, result);
        summary = Summary(result);
        label = table.Label;
        return PresetStore.ForeignText(Body(result, vanilla), Note(table, result));
    }

    private static string Body(ForeignPreset.Result result, string vanilla)
    {
        var sb = new StringBuilder();
        foreach (var (key, value) in result.Values.OrderBy(v => v.Key, StringComparer.Ordinal))
            if (OptionItem.TryGetByKey(key, out var o) && value != o.DefaultValue) PresetStore.AppendValue(sb, key, value);
        var on = result.Values.Where(v => v.Value > 0 && Enum.TryParse<CustomRoles>(v.Key, out _)).Select(v => Enum.Parse<CustomRoles>(v.Key)).ToArray();
        var need = on.Where(RoleSet.IsHamoOnly).ToArray();
        if (need.Length > 0 && RoleSet.PackFor(need) is { } pack) PresetStore.AppendValue(sb, RoleSet.OptionOf(pack).Key, 1);
        PresetStore.AppendVanilla(sb, string.IsNullOrEmpty(vanilla) ? VanillaPatch.Write(result.Vanilla) : vanilla);
        PresetStore.AppendSpawns(sb, result.Spawns.ToDictionary(m => m.Key, m => m.Value.Select((p, i) => new SpawnEditorKit.SpawnPoint
        {
            Name = SpawnName(p.Name), Color = i, X = (float)p.X, Y = (float)p.Y,
        }).ToList()));
        return sb.ToString();
    }

    private static string SpawnName(string name) =>
        Enum.TryParse<StringNames>(name, out var s) && Enum.IsDefined(s) && TranslationController.InstanceExists ? TranslationController.Instance.GetString(s) : (name ?? "").RemoveHtmlTags();

    private static string Save(string name, ForeignPreset.Table table, ForeignPreset.Result result, string body, out bool exists)
    {
        name = Regex.Replace(name.RemoveHtmlTags(), @"[^\w\-]+", "_").Trim('_');
        if (name.Length > 26) name = name[..26];
        var saved = PresetStore.SaveForeign(name, PresetStore.ForeignText(body, Note(table, result)), out exists);
        if (saved != null) { Logger.Info($"プリセット「{saved}」を作った", Tag); Log(table, result); }
        return saved;
    }

    private static string DisplayName(ForeignPreset.Table t) => Tr("ForeignPreset.Mod." + t.Label);

    private static string Note(ForeignPreset.Table table, ForeignPreset.Result r) => string.Format(Tr("ForeignPreset.From"), DisplayName(table)) + " " + Summary(r);

    private static string Summary(ForeignPreset.Result r)
    {
        var sb = new StringBuilder(string.Format(Tr("ForeignPreset.Roles"), r.Roles));
        if (r.MissingRoles.Count > 0) sb.Append(' ').Append(string.Format(Tr("ForeignPreset.Missing"), r.MissingRoles.Count, Some(r.MissingRoles)));
        if (r.DifferentRoles.Count > 0) sb.Append(' ').Append(string.Format(Tr("ForeignPreset.Different"), r.DifferentRoles.Count, Some(r.DifferentRoles)));
        if (r.Renamed.Count > 0) sb.Append(' ').Append(string.Format(Tr("ForeignPreset.Renamed"), r.Renamed.Count, string.Join(", ", r.Renamed.Select(x => $"{x.from.RemoveHtmlTags()} → {Tr(x.to)}"))));
        int dropped = r.Dropped.Values.Sum();
        if (dropped > 0) sb.Append(' ').Append(string.Format(Tr("ForeignPreset.Dropped"), dropped));
        if (r.DroppedRoom.Count > 0) sb.Append(' ').Append(string.Format(Tr("ForeignPreset.DroppedRoom"), r.DroppedRoom.Count, Some(r.DroppedRoom, 4)));
        if (r.Rounded.Count > 0) sb.Append(' ').Append(string.Format(Tr("ForeignPreset.Rounded"), r.Rounded.Count));
        return sb.ToString();
    }

    private static string Some(List<string> names, int max = 6) =>
        string.Join(", ", names.Take(max).Select(n => n.RemoveHtmlTags())) + (names.Count > max ? "…" : "");

    private static void Log(ForeignPreset.Table t, ForeignPreset.Result r)
    {
        Logger.Info($"{t.Label} (表は {t.Version}): 役職 {r.Roles}・無い役職 [{string.Join(", ", r.MissingRoles)}]・名前は同じで別の役職 [{string.Join(", ", r.DifferentRoles)}]", Tag);
        if (r.Dropped.Count > 0) Logger.Info($"無い設定: {string.Join(", ", r.Dropped.Select(d => $"{d.Key} {d.Value}"))}", Tag);
        if (r.DroppedRoom.Count > 0) Logger.Info($"無い部屋の設定: {string.Join(", ", r.DroppedRoom)}", Tag);
        if (r.Rounded.Count > 0) Logger.Info($"近い値にした設定: {string.Join(", ", r.Rounded.Select(x => string.Create(CultureInfo.InvariantCulture, $"{x.key} {x.from:0.###}→{x.to:0.###}")))}", Tag);
    }

#if DEBUG
    public static void Verify()
    {
        if (Packs.Officials.Any(o => o.Kind == Packs.Kind.Role && !Packs.IsLoaded(o.Id))) return;
        foreach (var label in AllLabels)
        {
            var t = TableOf(label);
            if (t == null) { Logger.Error($"{label} の表がありません", Tag); continue; }
            var gone = t.All.Where(r => ForeignPreset.IsOption(r) && TargetOf(r.Target) == null).Select(r => r.Target).ToList();
            if (gone.Count > 0) Logger.Error($"{label} の表の行き先が今の設定にありません ({gone.Count}): {string.Join(", ", gone.Take(20))}", Tag);
            else Logger.Info($"{label} の表 {t.Rows.Count} 行を確かめた", Tag);
        }
        Tables.Clear();
    }
#endif

    private static string Tr(string key) => Translator.GetString(key);
}
