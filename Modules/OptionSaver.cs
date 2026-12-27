using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;

namespace TownOfHostL.Modules;

public static class OptionSaver
{
    private static readonly DirectoryInfo SaveDataDirectoryInfo = new("./TOHL_DATA/SaveData/");
    private static readonly FileInfo SaveFileInfo = new($"{SaveDataDirectoryInfo.FullName}/Options.json");
    private static readonly LogHandler logger = Logger.Handler(nameof(OptionSaver));
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

    public const int Version = 3;

    private const int DefaultsRevision = 3;

    public static void Initialize()
    {
        SaveDataDirectoryInfo.Refresh();
        if (!SaveDataDirectoryInfo.Exists)
        {
            SaveDataDirectoryInfo.Create();
            SaveDataDirectoryInfo.Attributes |= FileAttributes.Hidden;
        }
    }

    public static void Load()
    {
        OptionItem.RetimeSeconds();
        OptionItem.FinalizeKeys();
#if DEBUG
        SettingsUI.ForeignImport.Verify();
#endif

        SaveData data = null;
        try
        {
            SaveFileInfo.Refresh();
            if (SaveFileInfo.Exists)
            {
                var json = File.ReadAllText(SaveFileInfo.FullName);
                if (json.Length > 0) data = JsonSerializer.Deserialize<SaveData>(json);
            }
        }
        catch (Exception ex)
        {
            logger.Warn($"設定の読み込みに失敗しました。前のファイルを .bak に残して既定値で始めます: {ex.Message}");
            Backup();
            data = null;
        }

        bool upgraded = false;
        if (data != null && data.Version is 1 or 2)
        {
            Backup();
            Upgrade(data.Single, data.Version);
            if (data.Presets != null) foreach (var p in data.Presets) Upgrade(p, data.Version);
            data.Version = Version;
            upgraded = true;
            logger.Info("前の版の設定 (目盛りが違う) を今の目盛りに読み替えました");
        }

        bool migrated = false;
        if (data?.Presets != null && data.Presets.Length > 1)
        {
            Backup();
            int current = data.Single != null && data.Single.TryGetValue(OldPresetKey, out var picked) ? Math.Clamp(picked, 0, data.Presets.Length - 1) : 0;
            string[] names = { Main.Preset1.Value, Main.Preset2.Value, Main.Preset3.Value, Main.Preset4.Value, Main.Preset5.Value };
            for (int i = 0; i < data.Presets.Length; i++)
            {
                if (data.Presets[i] == null) continue;
                var name = i < names.Length && names[i] != $"Preset_{i + 1}" ? names[i] : $"Preset{i + 1}";
                var written = SettingsUI.PresetStore.WriteMigrated(name, $"Preset{i + 1}", data.Presets[i]);
                if (written != null) logger.Info($"{i + 1} 番目の枠の設定をプリセット「{written}」に書き出しました");
            }
            data.Presets = new[] { data.Presets[current] };
            migrated = true;
        }

        if (data == null || data.Version != Version)
        {
            if (data != null)
            {
                logger.Info($"保存した設定の形式 ({data.Version}) が今の形式 ({Version}) と違うので、前のファイルを .bak に残して既定値で始めます");
                Backup();
            }
            WriteNow();
            return;
        }

        Keep(data);
        if (data.Single != null)
        {
            foreach (var (key, value) in data.Single)
            {
                if (!OptionItem.TryGetByKey(key, out var option)) continue;
                if (option.IsSingleValue) option.SetValue(value, doSave: false);
                else Array.Fill(option.AllValues, value);
            }
        }
        if (data.Presets != null)
        {
            for (int i = 0; i < data.Presets.Length && i < OptionItem.NumPresets; i++)
            {
                if (data.Presets[i] == null) continue;
                foreach (var (key, value) in data.Presets[i])
                {
                    if (!OptionItem.TryGetByKey(key, out var option)) continue;
                    if (!option.IsSingleValue)
                        option.AllValues[i] = option is FilterOptionItem f ? f.Restore(value, i < data.Roles?.Length ? data.Roles[i]?.GetValueOrDefault(key) : null) : value;
                    else if (i == 0 && data.Single?.ContainsKey(key) != true)
                    {
                        option.SetValue(value, doSave: false);
                        migrated = true;
                    }
                }
            }
        }
        if (data.DefaultsRevision < DefaultsRevision)
        {
            AdoptNewDefaults(data.DefaultsRevision);
            migrated = true;
        }
        if (migrated || upgraded) WriteNow();
    }

    private static void Upgrade(Dictionary<string, int> values, int version)
    {
        if (values == null) return;
        foreach (var key in new List<string>(values.Keys)) values[key] = OptionItem.UpgradeLegacy(key, values[key], version);
        OptionItem.MoveOldKeys(values);
    }

    private static void AdoptNewDefaults(int from)
    {
        if (from < 1)
            AdoptGroup("ワーカホリックのタスク", ("Workaholic/doOverride", 0), ("Workaholic/doOverride/assignCommonTasks", 0),
                ("Workaholic/doOverride/roleLongTasksNum", 3), ("Workaholic/doOverride/roleShortTasksNum", 3));
        if (from < 2)
        {
            AdoptGroup("ヴァンパイアの遅くなり始める時間", ("Vampire/VampireKillDelay", 9), ("Vampire/VampireSpeedDown/VampireSpeedDownCount", 10));
            AdoptGroup("ライターの最大視界", ("Lighter/LighterMaxVision", 10));
            AdoptGroup("バカシェリフの誤認の確率", ("SillySheriff/SillySheriffProbability", 0));
        }
        if (from < 3)
            foreach (var head in OptionItem.AllOptions)
            {
                if (head.Commands == null) continue;
                if (head.IsSingleValue)
                {
                    if (!head.IsOn) foreach (var (_, option) in head.Commands.Items) option.SetValue(option.DefaultValue, doSave: false);
                    continue;
                }
                for (int i = 0; i < OptionItem.NumPresets; i++)
                    if (head.AllValues[i] == 0)
                        foreach (var (_, option) in head.Commands.Items) option.AllValues[i] = option.DefaultValue;
            }
    }

    private static void AdoptGroup(string what, params (string key, int old)[] group)
    {
        var options = new OptionItem[group.Length];
        for (int n = 0; n < group.Length; n++)
            if (!OptionItem.TryGetByKey(group[n].key, out options[n])) { logger.Warn($"初期値の引き継ぎ先がありません: {group[n].key}"); return; }
        for (int i = 0; i < OptionItem.NumPresets; i++)
        {
            bool untouched = true;
            for (int n = 0; n < group.Length; n++) untouched &= options[n].AllValues[i] == group[n].old;
            if (!untouched) continue;
            foreach (var option in options) option.AllValues[i] = option.DefaultValue;
            logger.Info($"{what}の設定を新しい初期値にしました");
        }
    }

    private const string OldPresetKey = "Preset";

    private static Dictionary<string, int> keptSingle = new(), keptPreset = new();
    private static Dictionary<string, string> keptRoles = new();

    private static void Keep(SaveData data)
    {
        keptSingle = new(); keptPreset = new(); keptRoles = new();
        if (data.Single != null)
            foreach (var (key, value) in data.Single)
                if (key != OldPresetKey && !OptionItem.TryGetByKey(key, out _)) keptSingle[key] = value;
        if (data.Presets is not { Length: > 0 } || data.Presets[0] == null) return;
        var roles = data.Roles is { Length: > 0 } ? data.Roles[0] : null;
        foreach (var (key, value) in data.Presets[0])
        {
            if (OptionItem.TryGetByKey(key, out _)) continue;
            keptPreset[key] = value;
            if (roles != null && roles.TryGetValue(key, out var name)) keptRoles[key] = name;
        }
    }

    private static SaveData Generate()
    {
        var single = new Dictionary<string, int>();
        var presets = new Dictionary<string, int>[OptionItem.NumPresets];
        var roles = new Dictionary<string, string>[presets.Length];
        for (int i = 0; i < presets.Length; i++) { presets[i] = new(); roles[i] = new(); }

        foreach (var option in OptionItem.AllOptions)
        {
            if (option.IsSingleValue)
                single[option.Key] = option.SingleValue;
            else
                for (int i = 0; i < presets.Length && i < option.AllValues.Length; i++)
                {
                    presets[i][option.Key] = option.AllValues[i];
                    if (option is FilterOptionItem f && option.AllValues[i] != 0) roles[i][option.Key] = f.NameAt(option.AllValues[i]);
                }
        }
        foreach (var (key, value) in keptSingle) single.TryAdd(key, value);
        foreach (var (key, value) in keptPreset) presets[0].TryAdd(key, value);
        foreach (var (key, value) in keptRoles) roles[0].TryAdd(key, value);
        return new SaveData { Version = Version, DefaultsRevision = DefaultsRevision, Single = single, Presets = presets, Roles = roles };
    }

    private static void Backup()
    {
        try
        {
            SaveFileInfo.Refresh();
            if (SaveFileInfo.Exists) File.Copy(SaveFileInfo.FullName, SaveFileInfo.FullName + ".bak", true);
        }
        catch (Exception ex)
        {
            logger.Warn($"設定のファイルを .bak に残せませんでした: {ex.Message}");
        }
    }

    private static bool WriteNow()
    {
        if (AmongUsClient.Instance != null && !AmongUsClient.Instance.AmHost) return true;
        try
        {
            Initialize();
            var json = JsonSerializer.Serialize(Generate(), JsonOptions);
            var path = SaveFileInfo.FullName;
            var temp = path + ".tmp";
            File.WriteAllText(temp, json);
            if (File.Exists(path)) File.Replace(temp, path, null);
            else File.Move(temp, path);
            return true;
        }
        catch (Exception ex)
        {
            logger.Warn($"設定の保存に失敗しました: {ex.Message}");
            return false;
        }
    }

    public static void Save()
    {
        dirty = true;
        Flush();
    }

    private const float SaveDelaySeconds = 1f;
    private const float RetryDelaySeconds = 5f;
    private static bool dirty;
    private static float saveAt = -1f;

    public static void RequestSave()
    {
        if (AmongUsClient.Instance != null && !AmongUsClient.Instance.AmHost) return;
        dirty = true;
        saveAt = UnityEngine.Time.realtimeSinceStartup + SaveDelaySeconds;
    }

    public static void Tick()
    {
        if (saveAt < 0f || UnityEngine.Time.realtimeSinceStartup < saveAt) return;
        Flush();
    }

    public static void Flush()
    {
        saveAt = -1f;
        if (!dirty) return;
        dirty = false;
        if (!WriteNow())
        {
            dirty = true;
            saveAt = UnityEngine.Time.realtimeSinceStartup + RetryDelaySeconds;
        }
    }

    public class SaveData
    {
        public int Version { get; set; }
        public int DefaultsRevision { get; set; }
        public Dictionary<string, int> Single { get; set; }
        public Dictionary<string, int>[] Presets { get; set; }
        public Dictionary<string, string>[] Roles { get; set; }
    }
}
