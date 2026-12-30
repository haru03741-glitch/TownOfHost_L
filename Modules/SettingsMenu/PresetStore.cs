// Based on https://github.com/haru03741-glitch/More-Roles-Plus src/Options/PresetStore.cs and src/Options/SettingCode.cs (GPL-3.0)
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using AmongUs.GameOptions;
using SpawnEditorKit;
using UnityEngine;

namespace TownOfHostL.SettingsUI;

internal static class PresetStore
{
    internal const string Header = "#TOHL-preset 3";
    private const string HeaderV1 = "#TOHL-preset 1", HeaderV2 = "#TOHL-preset 2";
    private static bool IsHeader(string line) => line.Trim() is Header or HeaderV2 or HeaderV1;
    private static int VersionOf(string line) => line.Trim() switch { HeaderV1 => 1, HeaderV2 => 2, _ => 3 };
    private const string VanillaKey = "vanilla.options";
    private const string SpawnKey = "spawn.";
    private const string DescKey = "#desc=";
    // 他の MOD から取り込んだ時の結果: 「#import=<URL の形で包んだ文>」。# の行なので古い版は読み飛ばす (ForeignImport)
    private const string ImportKey = "#import=";
    private const int MaxPins = 40;
    private const string CodePrefix = "TOHL1.";
    private const int MaxCodeChars = 64 * 1024;
    private const int MaxText = 512 * 1024;

    public static string Dir => Path.GetFullPath("./TOHL_DATA/Presets/");
    public static string ShareDir => OperatingSystem.IsAndroid() ? Path.GetFullPath("TOHL_Presets") : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), "TOHL_Presets");

    private static string PathOf(string name) => Path.Combine(Dir, name + ".txt");

    public static bool ValidName(string s) => s != null && s.Length is > 0 and <= 30 && Regex.IsMatch(s, @"^[\w\-]+\z") && !Reserved.IsMatch(s);

    private static readonly Regex Reserved = new(@"^(CON|PRN|AUX|NUL|COM[0-9]|LPT[0-9])\z", RegexOptions.IgnoreCase);

    public static bool Exists(string name) => ValidName(name) && File.Exists(PathOf(name));

    private static bool CanLoad => SettingsPages.HostCanEdit();

    public static DateTime? SavedAt(string name)
    {
        try { return Exists(name) ? File.GetLastWriteTime(PathOf(name)) : null; }
        catch (Exception) { return null; }
    }

    public static List<string> Names()
    {
        var list = new List<string>();
        try
        {
            if (Directory.Exists(Dir))
                foreach (var f in Directory.GetFiles(Dir, "*.txt"))
                {
                    var name = Path.GetFileNameWithoutExtension(f);
                    if (ValidName(name)) list.Add(name);
                }
        }
        catch (Exception e) { Logger.Warn($"プリセットの一覧を読めません: {e.Message}", "PresetStore"); }
        list.Sort(StringComparer.OrdinalIgnoreCase);
        return list;
    }

    private static IEnumerable<OptionItem> Stored()
    {
        foreach (var o in OptionItem.AllOptions)
            if (!o.IsSingleValue && o is not PresetOptionItem) yield return o;
    }

    private static bool LacksAddons(OptionItem o, Dictionary<string, int> values, Dictionary<OptionItem, bool> seen)
    {
        if (o.Parent is not { } parent || !(parent.Name.StartsWith("AddOnBuffAssign", StringComparison.Ordinal) || parent.Name.StartsWith("AddOnDebuffAssign", StringComparison.Ordinal))) return false;
        if (seen.TryGetValue(parent, out bool lacks)) return lacks;
        lacks = values.TryGetValue(parent.Key, out int on) && on != 0;
        if (lacks)
            foreach (var c in parent.Children)
                if (values.ContainsKey(c.Key)) { lacks = false; break; }
        return seen[parent] = lacks;
    }

    private const string RoleKey = "#role.";

    internal static void AppendValue(StringBuilder sb, string key, int value)
    {
        sb.Append(key).Append('=').Append(value.ToString(CultureInfo.InvariantCulture)).Append('\n');
        if (value != 0 && OptionItem.TryGetByKey(key, out var o) && o is FilterOptionItem f) sb.Append(RoleKey).Append(key).Append('=').Append(f.NameAt(value)).Append('\n');
    }

    internal static string MakeText(string description = null)
    {
        var sb = new StringBuilder();
        sb.Append(Header).Append('\n');
        AppendDescription(sb, description);
        sb.Append(TownOfHostL.Modules.PackNeeds.Line());
        foreach (var o in Stored())
            if (o.CurrentValue != o.DefaultValue) AppendValue(sb, o.Key, o.CurrentValue);
        var vanilla = VanillaLine();
        if (vanilla != null) sb.Append(VanillaKey).Append('=').Append(vanilla).Append('\n');
        try
        {
            var maps = SpawnStore.Library.Current.Maps;
            var pins = new Dictionary<int, List<SpawnPoint>>();
            foreach (var (id, m) in maps) if (m?.Points is { Count: > 0 }) pins[id] = m.Points;
            AppendSpawns(sb, pins);
        }
        catch (Exception e) { Logger.Warn($"スポーンのピンを入れられません: {e.Message}", "PresetStore"); }
        return sb.ToString();
    }

    private static readonly int[] SpawnMaps = [0, 1, 2, 4, 5];

    internal static void AppendSpawns(StringBuilder sb, Dictionary<int, List<SpawnPoint>> pins)
    {
        if (pins == null) return;
        foreach (var id in SpawnMaps)
        {
            if (!pins.TryGetValue(id, out var list) || list == null) continue;
            sb.Append(SpawnKey).Append(id.ToString(CultureInfo.InvariantCulture)).Append('=');
            for (int i = 0; i < list.Count && i < MaxPins; i++)
            {
                var p = list[i];
                if (i > 0) sb.Append(';');
                sb.Append(p.X.ToString("0.###", CultureInfo.InvariantCulture)).Append(',')
                  .Append(p.Y.ToString("0.###", CultureInfo.InvariantCulture)).Append(',')
                  .Append(p.Weight.ToString(CultureInfo.InvariantCulture)).Append(',')
                  .Append(p.Enabled ? '1' : '0').Append(',')
                  .Append(p.Color.ToString(CultureInfo.InvariantCulture)).Append(',')
                  .Append(Uri.EscapeDataString(p.Name ?? ""));
            }
            sb.Append('\n');
        }
    }

    private static bool ParseSpawn(string key, string value, out int mapId, out List<SpawnPoint> list)
    {
        list = null;
        if (!int.TryParse(key[SpawnKey.Length..], NumberStyles.Integer, CultureInfo.InvariantCulture, out mapId) || Array.IndexOf(SpawnMaps, mapId) < 0) return false;
        list = new List<SpawnPoint>();
        foreach (var part in value.Split(';', StringSplitOptions.RemoveEmptyEntries))
        {
            if (list.Count >= MaxPins) break;
            var f = part.Split(',');
            if (f.Length < 6) continue;
            if (!float.TryParse(f[0], NumberStyles.Float, CultureInfo.InvariantCulture, out float x) || !float.TryParse(f[1], NumberStyles.Float, CultureInfo.InvariantCulture, out float y)) continue;
            if (float.IsNaN(x) || float.IsNaN(y) || Math.Abs(x) > 200 || Math.Abs(y) > 200) continue;
            int.TryParse(f[2], NumberStyles.Integer, CultureInfo.InvariantCulture, out int w);
            int.TryParse(f[4], NumberStyles.Integer, CultureInfo.InvariantCulture, out int c);
            string name;
            try { name = Uri.UnescapeDataString(f[5]); } catch (Exception) { name = ""; }
            if (name.Length > 24) name = name[..24];
            list.Add(new SpawnPoint
            {
                Name = name,
                Color = SpawnPalette.Wrap(c),
                X = x,
                Y = y,
                Weight = Math.Clamp(w == 0 ? SpawnPoint.DefaultRoomWeight : w, SpawnPoint.MinWeight, SpawnPoint.MaxWeight),
                Enabled = f[3] != "0"
            });
        }
        return true;
    }

    private static void ApplySpawns(Dictionary<int, List<SpawnPoint>> spawns)
    {
        if (spawns == null || spawns.Count == 0) return;
        try
        {
            var cur = SpawnStore.Library.Current;
            foreach (var (id, list) in spawns)
            {
                var pts = cur.GetPoints(id, true);
                pts.Clear();
                pts.AddRange(list);
            }
            SpawnStore.Save();
        }
        catch (Exception e) { Logger.Warn($"スポーンのピンを当てられません: {e.Message}", "PresetStore"); }
    }

    private static void AppendDescription(StringBuilder sb, string description)
    {
        if (string.IsNullOrWhiteSpace(description)) return;
        var d = description.Trim();
        if (d.Length > TownOfHostL.Modules.PresetDescription.MaxLength) d = d[..TownOfHostL.Modules.PresetDescription.MaxLength];
        sb.Append(DescKey).Append(Uri.EscapeDataString(d)).Append('\n');
    }

    private static string DescriptionOf(string text) => NoteOf(text, DescKey);

    private static string NoteOf(string text, string key)
    {
        if (string.IsNullOrEmpty(text)) return "";
        foreach (var raw in text.Split('\n'))
        {
            var line = raw.Trim();
            if (!line.StartsWith(key, StringComparison.Ordinal)) continue;
            try { return Uri.UnescapeDataString(line[key.Length..]); }
            catch (Exception) { return ""; }
        }
        return "";
    }

    public static string Description(string name)
    {
        try { return Exists(name) ? DescriptionOf(File.ReadAllText(PathOf(name))) : ""; }
        catch (Exception) { return ""; }
    }

    /// <summary>他の MOD から取り込んだプリセットの、取り込んだ時の結果 (ほかのプリセットは "")</summary>
    public static string ImportNote(string name)
    {
        try { return Exists(name) ? NoteOf(File.ReadAllText(PathOf(name)), ImportKey) : ""; }
        catch (Exception) { return ""; }
    }

    // ---- 他の MOD から取り込む物 (ForeignImport) ----

    internal static string ForeignText(string body, string note) => $"{Header}\n{ImportKey}{Uri.EscapeDataString(note)}\n{body}";

    internal static void AppendVanilla(StringBuilder sb, string vanilla)
    {
        if (!string.IsNullOrEmpty(vanilla) && (Regex.IsMatch(vanilla, @"^[A-Za-z0-9+/]+={0,2}\z") || VanillaPatch.Read(vanilla) != null)) sb.Append(VanillaKey).Append('=').Append(vanilla).Append('\n');
    }

    internal static string SaveForeign(string name, string text, out bool exists)
    {
        exists = false;
        if (!ValidName(name)) name = "Import";
        var free = name;
        for (int n = 2; File.Exists(PathOf(free)); n++)
        {
            if (Settings(File.ReadAllText(PathOf(free))) == Settings(text)) { exists = true; return null; }
            if (n > 99) return null;
            free = $"{name}_{n}";
        }
        Directory.CreateDirectory(Dir);
        WriteFile(PathOf(free), text);
        return free;

        static string Settings(string s) => string.Join('\n', s.Replace("\r", "").Split('\n').Where(l => l.Length > 0 && l[0] != '#'));
    }

    public static bool SetDescription(string name, string description)
    {
        try
        {
            if (!Exists(name)) return false;
            var lines = File.ReadAllText(PathOf(name)).Split('\n');
            if (lines.Length == 0 || !IsHeader(lines[0])) return false;
            var sb = new StringBuilder();
            sb.Append(lines[0].Trim()).Append('\n');
            AppendDescription(sb, description);
            for (int i = 1; i < lines.Length; i++)
            {
                var line = lines[i].TrimEnd('\r');
                if (line.Length == 0 || line.TrimStart().StartsWith(DescKey, StringComparison.Ordinal)) continue;
                sb.Append(line).Append('\n');
            }
            WriteFile(PathOf(name), sb.ToString());
            TownOfHostL.Modules.Net.RemoteSettings.ForgetNames();
            return true;
        }
        catch (Exception e) { Logger.Warn($"説明文を書けません: {e.Message}", "PresetStore"); return false; }
    }

    private static bool Parse(string text, out Dictionary<string, int> values, out string vanilla) => Parse(text, out values, out vanilla, out _);

    private static bool Parse(string text, out Dictionary<string, int> values, out string vanilla, out Dictionary<int, List<SpawnPoint>> spawns)
    {
        values = new Dictionary<string, int>();
        vanilla = null;
        var roles = new Dictionary<string, string>();
        spawns = new Dictionary<int, List<SpawnPoint>>();
        if (string.IsNullOrEmpty(text)) return false;
        var lines = text.Split('\n');
        if (!IsHeader(lines[0])) return false;
        int version = VersionOf(lines[0]);
        for (int i = 1; i < lines.Length; i++)
        {
            var line = lines[i].Trim();
            if (line.StartsWith(RoleKey, StringComparison.Ordinal) && line.LastIndexOf('=') is var at && at > RoleKey.Length) roles[line[RoleKey.Length..at]] = line[(at + 1)..];
            if (line.Length == 0 || line[0] == '#') continue;
            if (line.StartsWith(VanillaKey + "=", StringComparison.Ordinal)) { vanilla = line[(VanillaKey.Length + 1)..]; continue; }
            if (line.StartsWith(SpawnKey, StringComparison.Ordinal))
            {
                int se = line.IndexOf('=');
                if (se > 0 && ParseSpawn(line[..se], line[(se + 1)..], out int mapId, out var pins)) spawns[mapId] = pins;
                continue;
            }
            int eq = line.LastIndexOf('=');
            if (eq <= 0) continue;
            if (int.TryParse(line[(eq + 1)..], NumberStyles.Integer, CultureInfo.InvariantCulture, out int v))
                if (SettingCode.Unknown(line[..eq]) is { } hash && KeyOfHash(hash) is { } found) values[found] = OptionItem.UpgradeLegacy(found, v, version);
                else values[line[..eq]] = OptionItem.UpgradeLegacy(line[..eq], v, version);
        }
        OptionItem.MoveOldKeys(values);
        foreach (var key in values.Keys.ToList())
            if (OptionItem.TryGetByKey(key, out var o) && o is FilterOptionItem f)
            {
                var name = roles.GetValueOrDefault(key);
                values[key] = f.Restore(values[key], name != null && SettingCode.UnknownRole(name) is { } hash ? f.NameByHash(hash) ?? name : name);
            }
        return true;
    }

    private static int Apply(Dictionary<string, int> values, string vanilla, Dictionary<int, List<SpawnPoint>> spawns = null, bool exact = false)
    {
        int changed = 0;
        if (vanilla != null) LoadVanilla(vanilla);
        ApplySpawns(spawns);
        SettingsPages.Batch(() =>
        {
            OptHistory.BeginGroup();
            try
            {
                var seen = new Dictionary<OptionItem, bool>();
                foreach (var o in Stored())
                {
                    if (!exact && LacksAddons(o, values, seen)) continue;
                    int target = values.TryGetValue(o.Key, out int v) ? v : o.DefaultValue;
                    int count = MenuOpt.Of(o).Count;
                    if (count > 0) target = Math.Clamp(target, 0, count - 1);
                    int before = o.CurrentValue;
                    if (target == before) continue;
                    if (!exact && TownOfHostL.Modules.SettingCommand.KeptOnLoad(o.Key)) continue;
                    o.SetValue(target);
                    OptHistory.Push(MenuOpt.Of(o), before);
                    changed++;
                }
            }
            finally { OptHistory.EndGroup(); }
        });
        return changed;
    }

    internal static Dictionary<string, int> CurrentValues()
    {
        var d = new Dictionary<string, int>();
        foreach (var o in Stored()) d[o.Key] = o.CurrentValue;
        return d;
    }

    internal static int ApplyValues(Dictionary<string, int> values) => Apply(values, null, null);

    internal static string ReadText(string name)
    {
        try { return Exists(name) ? File.ReadAllText(PathOf(name)) : null; }
        catch (Exception) { return null; }
    }

    internal static int ApplyText(string text) => Parse(text, out var values, out var vanilla, out var spawns) ? Apply(values, vanilla, spawns) : -1;

    internal static void ApplyExact(string text)
    {
        if (!Parse(text, out var values, out var vanilla, out var spawns)) return;
        var maps = SpawnStore.Library.Current.Maps;
        foreach (var id in SpawnMaps)
            if (!spawns.ContainsKey(id) && maps.TryGetValue(id, out var m) && m?.Points is { Count: > 0 }) spawns[id] = new List<SpawnPoint>();
        Apply(values, vanilla, spawns, true);
    }

    internal static string CodeOf(string text) => Encode(text);
    internal static string ValuesOfCode(string code, out Dictionary<string, int> values)
    {
        values = null;
        try { return Decode(code) is { } text && Parse(text, out values, out _, out _) ? text : null; }
        catch (Exception) { return null; }
    }
    internal static void ApplyOnly(IEnumerable<OptionItem> options, Dictionary<string, int> values) => SettingsPages.Batch(() =>
    {
        foreach (var o in options)
        {
            int target = values.TryGetValue(o.Key, out int v) ? v : o.DefaultValue;
            int count = MenuOpt.Of(o).Count;
            if (count > 0) target = Math.Clamp(target, 0, count - 1);
            if (target != o.CurrentValue) o.SetValue(target);
        }
    });

    internal static string MakeCode() => Encode(MakeText());

    internal static string TextOfCode(string code)
    {
        try { return Decode(code); }
        catch (Exception) { return null; }
    }

    internal static Dictionary<string, int> ValuesOf(string text) => Parse(text, out var values, out _) ? values : new();

    internal static bool IsPresetText(string text) => Parse(text, out _, out _);

    public static int State()
    {
        var h = new HashCode();
        foreach (var o in OptionItem.AllOptions)
            if (!o.IsSingleValue) h.Add(o.CurrentValue);
        try { h.Add(Directory.Exists(Dir) ? Directory.GetLastWriteTimeUtc(Dir).Ticks : 0L); }
        catch (Exception) { }
        return h.ToHashCode();
    }

    public static bool Matches(string name)
    {
        try
        {
            if (!Exists(name) || !Parse(File.ReadAllText(PathOf(name)), out var values, out _)) return false;
            var seen = new Dictionary<OptionItem, bool>();
            foreach (var o in Stored())
            {
                if (LacksAddons(o, values, seen)) continue;
                int want = values.TryGetValue(o.Key, out int v) ? v : o.DefaultValue;
                if (o.CurrentValue != want && !TownOfHostL.Modules.SettingCommand.KeptOnLoad(o.Key)) return false;
            }
            return true;
        }
        catch (Exception) { return false; }
    }

    private static string VanillaLine()
    {
        try
        {
            var gm = GameOptionsManager.Instance;
            // 試合中の CurrentGameOptions はホスト自身の人ごとの設定 (暗転中は視界 0 など) に置き換わっているので、部屋の設定を書く
            var opts = gm?.GameHostOptions ?? gm?.CurrentGameOptions;
            if (opts == null) return null;
            if (DleksMap.Pending && opts.MapId == 0)
            {
                opts = gm.gameOptionsFactory.FromBytes(gm.gameOptionsFactory.ToBytes(opts, false));
                opts.SetByte(ByteOptionNames.MapId, DleksMap.MapId);
            }
            return Convert.ToBase64String(gm.gameOptionsFactory.ToBytes(opts, false));
        }
        catch (Exception e) { Logger.Warn($"本編の設定を書けません: {e.Message}", "PresetStore"); return null; }
    }

    private static void LoadVanilla(string b64)
    {
        try
        {
            var gm = GameOptionsManager.Instance;
            if (gm == null || string.IsNullOrEmpty(b64)) return;
            if (TownOfHostL.Modules.RoomOptions.Entered) { Logger.Warn("試合の間は本編の設定を読み込みません", "PresetStore"); return; }
            var some = VanillaPatch.Read(b64);
            var opts = gm.gameOptionsFactory.FromBytes(some == null ? Convert.FromBase64String(b64) : gm.gameOptionsFactory.ToBytes(gm.GameHostOptions ?? gm.CurrentGameOptions, false));
            if (opts == null || gm.CurrentGameOptions == null || opts.GameMode != gm.CurrentGameOptions.GameMode) return;
            if (some != null && !VanillaPatch.Apply(opts, some)) return;
            if (some == null || some.TryGetValue("MapId", out double map) && map != DleksMap.MapId) DleksMap.SetLobbyMap(opts, opts.MapId);
            VanillaGame.MarkCustom(opts);
            VanillaGame.KeepRoomLanguage(opts, gm.CurrentGameOptions);
            gm.GameHostOptions = opts; // ロビーで部屋の設定を置き換える
            gm.CurrentGameOptions = opts; // ロビーで部屋の設定を置き換える
            if (GameManager.Instance) GameManager.Instance.LogicOptions.SetGameOptions(opts); // ロビーで部屋の設定を置き換える
            VanillaGame.Dirty = true;
            VanillaGame.OnMenuClosed();
        }
        catch (Exception e) { Logger.Warn($"本編の設定を読めません: {e.Message}", "PresetStore"); }
    }

    internal static string WriteMigrated(string name, string fallback, Dictionary<string, int> values)
    {
        try
        {
            if (!ValidName(name) || File.Exists(PathOf(name))) name = fallback;
            for (int n = 2; ValidName(name) && File.Exists(PathOf(name)) && n < 100; n++) name = $"{fallback}_{n}";
            if (!ValidName(name) || File.Exists(PathOf(name))) return null;
            var sb = new StringBuilder();
            sb.Append(Header).Append('\n');
            int lines = 0;
            foreach (var (key, value) in values)
            {
                if (!OptionItem.TryGetByKey(key, out var o) || o.IsSingleValue || o is PresetOptionItem || value == o.DefaultValue) continue;
                AppendValue(sb, key, o is FilterOptionItem f ? f.Restore(value, null) : value);
                lines++;
            }
            if (lines == 0) return null;
            Directory.CreateDirectory(Dir);
            WriteFile(PathOf(name), sb.ToString());
            return name;
        }
        catch (Exception e)
        {
            Logger.Warn($"枠の設定をプリセットに書き出せません: {e.Message}", "PresetStore");
            return null;
        }
    }

    /// 書き込みの途中で落ちても、元のファイルが欠けないように、別の名前で書いてから置き換える
    internal static void WriteFile(string path, string text)
    {
        var temp = path + ".tmp";
        File.WriteAllText(temp, text);
        File.Move(temp, path, true);
    }

    public static string Save(string name, string description = null)
    {
        if (!ValidName(name)) return Tr("PresetStore.BadName");
        try
        {
            if (string.IsNullOrWhiteSpace(description)) description = Description(name);
            if (File.Exists(PathOf(name))) TownOfHostL.Modules.PresetBackup.Auto("save");
            Directory.CreateDirectory(Dir);
            WriteFile(PathOf(name), MakeText(description));
            return string.Format(Tr("PresetStore.Saved"), name);
        }
        catch (Exception e) { return string.Format(Tr("PresetStore.CouldntSave"), e.Message); }
    }

    /// 設定を丸ごと差し替える前に、バックアップと「元に戻す」の分を残す
    private static void KeepCurrent()
    {
        TownOfHostL.Modules.PresetBackup.Auto("load");
        TownOfHostL.Modules.SettingRewind.KeepBefore();
    }

    public static string Load(string name)
    {
        if (!CanLoad) return Tr("PresetPage.OnlyHost");
        if (!Exists(name)) return string.Format(Tr("PresetStore.NoPreset"), name);
        string text;
        try { text = File.ReadAllText(PathOf(name)); }
        catch (Exception) { text = null; }
        if (!Parse(text, out var values, out var vanilla, out var spawns)) return string.Format(Tr("PresetStore.CouldntRead"), name);
        if (TownOfHostL.Modules.PackNeeds.Refusal(text) is { } refused) return refused;
        KeepCurrent();
        int changed = Apply(values, vanilla, spawns);
        TownOfHostL.Modules.Net.PackNotice.PresetChanged();
        TownOfHostL.Modules.PresetDescription.OnLoaded(name);
        var note = NoteOf(text, ImportKey);
        return string.Format(Tr("PresetStore.Loaded"), name, changed) + (note.Length > 0 ? " " + note : "") + TownOfHostL.Modules.PackNeeds.MissingNote(text);
    }

    public static string LoadAsking(string name, Action<string> later, bool ask = false)
    {
        string text = null;
        try { if (Exists(name)) text = File.ReadAllText(PathOf(name)); }
        catch (Exception) { }
        return text == null ? Load(name) : TownOfHostL.Modules.PackNeeds.Run(text, () => Load(name), later, true, ask);
    }

    public static string Delete(string name)
    {
        if (!Exists(name)) return string.Format(Tr("PresetStore.NoPreset"), name);
        try
        {
            TownOfHostL.Modules.PresetBackup.Auto("delete");
            File.Delete(PathOf(name));
            return string.Format(Tr("PresetStore.Deleted"), name);
        }
        catch (Exception e) { return string.Format(Tr("PresetStore.CouldntDelete"), e.Message); }
    }

    public static string Export(string name)
    {
        if (!Exists(name)) return string.Format(Tr("PresetStore.NoPreset"), name);
        try
        {
            Directory.CreateDirectory(ShareDir);
            File.Copy(PathOf(name), Path.Combine(ShareDir, name + ".txt"), true);
            return string.Format(Tr("PresetStore.Exported"), name, ShareDir);
        }
        catch (Exception e) { return string.Format(Tr("PresetStore.CouldntExport"), e.Message); }
    }

    public static string Import()
    {
        try
        {
            Directory.CreateDirectory(ShareDir);
            Directory.CreateDirectory(Dir);
            int added = 0, skipped = 0;
            foreach (var f in Directory.GetFiles(ShareDir, "*.txt"))
            {
                var name = Path.GetFileNameWithoutExtension(f);
                if (!ValidName(name) || File.Exists(PathOf(name)) || new FileInfo(f).Length > MaxText) { skipped++; continue; }
                if (!Parse(File.ReadAllText(f), out _, out _)) { skipped++; continue; }
                File.Copy(f, PathOf(name), false);
                added++;
            }
            return string.Format(Tr("PresetStore.Imported"), added, skipped, ShareDir);
        }
        catch (Exception e) { return string.Format(Tr("PresetStore.CouldntImport"), e.Message); }
    }

    public static string OpenShare()
    {
        try
        {
            Directory.CreateDirectory(ShareDir);
            System.Diagnostics.Process.Start("explorer.exe", "\"" + ShareDir + "\"");
            return string.Format(Tr("PresetPage.ShareFolder"), ShareDir);
        }
        catch (Exception e) { return e.Message; }
    }

    public static string CopyCode(Action<string> later)
    {
        try { return TownOfHostL.Modules.SettingShare.Copy(Encode(MakeText()), null, later); }
        catch (Exception e) { return string.Format(Tr("SettingCode.CouldntMake"), e.Message); }
    }

    public static string CopyCode(string name, Action<string> later)
    {
        if (!Exists(name)) return string.Format(Tr("PresetStore.NoPreset"), name);
        try
        {
            var text = File.ReadAllText(PathOf(name));
            if (!Parse(text, out _, out _)) return string.Format(Tr("PresetStore.CouldntRead"), name);
            return TownOfHostL.Modules.SettingShare.Copy(Encode(text), name, later);
        }
        catch (Exception e) { return string.Format(Tr("SettingCode.CouldntMake"), e.Message); }
    }

    public static string SaveCode(string name, Action<string> later)
        => TownOfHostL.Modules.SettingShare.Resolve(TownOfHostL.Modules.SettingShare.Clipboard, code => SaveCodeNow(name, code), later);

    private static string SaveCodeNow(string name, string copied)
    {
        string text = Pasted(copied, out var foreign, out var label);
        if (!Parse(text, out var values, out var vanilla, out var spawns)) return Tr("SettingCode.NotACode");
        if (string.IsNullOrEmpty(name))
        {
            var auto = name = label ?? "Code";
            for (int n = 2; File.Exists(PathOf(name)) && n < 1000; n++) name = $"{auto}_{n}";
        }
        if (!ValidName(name)) return Tr("PresetStore.BadName");
        if (File.Exists(PathOf(name))) return string.Format(Tr("PresetStore.AlreadyExists"), name);
        var sb = new StringBuilder();
        sb.Append(Header).Append('\n');
        AppendDescription(sb, DescriptionOf(text));
        sb.Append(TownOfHostL.Modules.PackNeeds.LineOf(text));
        if (foreign != null) sb.Append(ImportKey).Append(Uri.EscapeDataString(NoteOf(text, ImportKey))).Append('\n');
        foreach (var (key, value) in values)
            AppendValue(sb, key, value);
        if (vanilla != null) sb.Append(VanillaKey).Append('=').Append(vanilla).Append('\n');
        AppendSpawns(sb, spawns);
        try
        {
            Directory.CreateDirectory(Dir);
            WriteFile(PathOf(name), sb.ToString());
            return string.Format(Tr("SettingCode.Saved"), name) + (foreign != null ? " " + foreign : "");
        }
        catch (Exception e) { return string.Format(Tr("PresetStore.CouldntSave"), e.Message); }
    }

    private static string Encode(string text)
    {
        try
        {
            var code = SettingCode.Pack(text, CodeTable, KeyOfHash);
            if (SameSettings(text, SettingCode.Unpack(code, CodeTable, KeyOfHash, RoleOfHash))) return code;
            Logger.Warn("短いコードにすると変わる設定があるので、長いコードにします", "SettingCode");
        }
        catch (Exception e) { Logger.Warn($"短いコードを作れません: {e.Message}", "SettingCode"); }
        return EncodeLong(text);
    }

    private static bool SameSettings(string a, string b)
        => Parse(a, out var va, out var la, out var sa) && Parse(b, out var vb, out var lb, out var sb)
            && la == lb && va.Count == vb.Count && sa.Count == sb.Count && va.All(v => vb.TryGetValue(v.Key, out int x) && x == v.Value);

    private static uint[] _codeTable;
    private static uint[] CodeTable
    {
        get
        {
            if (_codeTable != null) return _codeTable;
            using var s = TownOfHostL.Modules.EmbeddedText.Open("TownOfHost_L.Resources.CodeKeys.bin");
            using var ms = new MemoryStream();
            s.CopyTo(ms);
            return _codeTable = SettingCode.ReadTable(ms.ToArray());
        }
    }

    private static Dictionary<uint, string> _keyOfHash;
    internal static void ForgetKeys() => _keyOfHash = null;
    private static string KeyOfHash(uint hash)
    {
        if (_keyOfHash == null)
        {
            _keyOfHash = new Dictionary<uint, string>();
            foreach (var o in Stored())
                if (!_keyOfHash.TryAdd(SettingCode.Hash(o.Key), o.Key)) Logger.Warn($"コードの印が重なっています: {o.Key} と {_keyOfHash[SettingCode.Hash(o.Key)]}", "SettingCode");
            foreach (var old in OptionItem.OldKeys) _keyOfHash.TryAdd(SettingCode.Hash(old), old);
        }
        return _keyOfHash.GetValueOrDefault(hash);
    }
    private static string RoleOfHash(string key, uint hash) => OptionItem.TryGetByKey(key, out var o) && o is FilterOptionItem f ? f.NameByHash(hash) : null;

    private static string EncodeLong(string text)
    {
        using var ms = new MemoryStream();
        using (var z = new DeflateStream(ms, System.IO.Compression.CompressionLevel.Optimal, true))
        {
            var raw = Encoding.UTF8.GetBytes(text);
            z.Write(raw, 0, raw.Length);
        }
        return CodePrefix + Convert.ToBase64String(ms.ToArray()).TrimEnd('=').Replace('+', '-').Replace('/', '_');
    }

    public static string PasteCode(Action<string> later)
    {
        if (!CanLoad) return Tr("PresetPage.OnlyHost");
        return TownOfHostL.Modules.SettingShare.Resolve(TownOfHostL.Modules.SettingShare.Clipboard, code => TownOfHostL.Modules.PackNeeds.Run(Pasted(code, out _, out _), () => PasteCodeNow(code), later, true), later);
    }

    private static string PasteCodeNow(string code)
    {
        if (!CanLoad) return Tr("PresetPage.OnlyHost");
        string text = Pasted(code, out var foreign, out _);
        if (!Parse(text, out var values, out var vanilla, out var spawns)) return Tr("SettingCode.NotACode");
        KeepCurrent();
        int changed = Apply(values, vanilla, spawns);
        return string.Format(Tr("SettingCode.Loaded"), changed) + (foreign != null ? " " + foreign : "");
    }

    private static string Pasted(string copied, out string foreign, out string label)
    {
        foreign = label = null;
        try
        {
            return Decode(copied) ?? ForeignImport.FromString(copied, out foreign, out label);
        }
        catch (Exception) { return null; }
    }

    private static string Decode(string code)
    {
        if (string.IsNullOrEmpty(code)) return null;
        code = code.Trim();
        if (code.Length <= MaxCodeChars && code.StartsWith(SettingCode.Prefix, StringComparison.Ordinal)) return SettingCode.Unpack(code, CodeTable, KeyOfHash, RoleOfHash);
        if (code.Length > MaxCodeChars || !code.StartsWith(CodePrefix, StringComparison.Ordinal)) return null;
        var b64 = code[CodePrefix.Length..].Replace('-', '+').Replace('_', '/');
        b64 = b64.PadRight(b64.Length + (4 - b64.Length % 4) % 4, '=');
        using var z = new DeflateStream(new MemoryStream(Convert.FromBase64String(b64)), CompressionMode.Decompress);
        using var outMs = new MemoryStream();
        var buf = new byte[4096];
        int n;
        while ((n = z.Read(buf, 0, buf.Length)) > 0)
        {
            outMs.Write(buf, 0, n);
            if (outMs.Length > MaxText) return null;
        }
        return Encoding.UTF8.GetString(outMs.ToArray());
    }

    private static string Tr(string key) => Translator.GetString(key);
}
