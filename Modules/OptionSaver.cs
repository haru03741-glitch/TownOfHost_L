using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;

namespace TownOfHostL.Modules;

/// <summary>
/// 設定の保存。シングルオプションと全プリセットを 1 つの JSON にまとめ、設定のキー (OptionItem.Key) で値を引く。
/// 数値 ID を振り直しても保存した値はずれない。
/// </summary>
public static class OptionSaver
{
    private static readonly DirectoryInfo SaveDataDirectoryInfo = new("./TOHL_DATA/SaveData/");
    private static readonly FileInfo SaveFileInfo = new($"{SaveDataDirectoryInfo.FullName}/Options.json");
    private static readonly LogHandler logger = Logger.Handler(nameof(OptionSaver));
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

    /// <summary>形式に互換性のない変更 (キーの付け方・プリセット数など) を加える時に上げる</summary>
    // 2: 秒の設定を 0.5 秒刻み・∞ の目盛りにした (1 の値は読む時に読み替える)
    public const int Version = 2;

    /// <summary>初期値を変えた回数。上げて <see cref="AdoptNewDefaults"/> に組を足すと、前の初期値のままの人にも届く</summary>
    private const int DefaultsRevision = 2;

    public static void Initialize()
    {
        SaveDataDirectoryInfo.Refresh();
        if (!SaveDataDirectoryInfo.Exists)
        {
            SaveDataDirectoryInfo.Create();
            SaveDataDirectoryInfo.Attributes |= FileAttributes.Hidden;
        }
    }

    /// <summary>すべての設定を読み込む。全部の設定が作られた後に 1 回呼ぶ。</summary>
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

        // 1 の形 (秒の目盛りを替える前): 値を今の目盛りへ読み替えて読む (5 つの枠の書き出しより先に)
        bool upgraded = false;
        if (data != null && data.Version == 1)
        {
            Backup();
            Upgrade(data.Single, 1);
            if (data.Presets != null) foreach (var p in data.Presets) Upgrade(p, 1);
            data.Version = Version;
            upgraded = true;
            logger.Info("前の版の設定 (秒の目盛りが違う) を今の目盛りに読み替えました");
        }

        // 5 つの枠で保存していた頃のファイル: 枠ごとにプリセットのファイルへ書き出し、選んでいた枠を今の値にする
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
                // 前は全部のプリセットで 1 つの値だった設定 (役職に付ける属性)。その値から始める
                else Array.Fill(option.AllValues, value);
            }
        }
        if (data.Presets != null)
        {
            for (int i = 0; i < data.Presets.Length && i < OptionItem.NumPresets; i++)
            {
                if (data.Presets[i] == null) continue;
                foreach (var (key, value) in data.Presets[i])
                    if (OptionItem.TryGetByKey(key, out var option) && !option.IsSingleValue)
                        option.AllValues[i] = option is FilterOptionItem f ? f.Restore(value, i < data.Roles?.Length ? data.Roles[i]?.GetValueOrDefault(key) : null) : value;
            }
        }
        if (data.DefaultsRevision < DefaultsRevision)
        {
            AdoptNewDefaults(data.DefaultsRevision);
            migrated = true;
        }
        if (migrated || upgraded) WriteNow();
    }

    // 前の版の値を今の目盛りへ (その場で書き換える)
    private static void Upgrade(Dictionary<string, int> values, int version)
    {
        if (values == null || version >= 2) return;
        foreach (var key in new List<string>(values.Keys)) values[key] = OptionItem.UpgradeLegacy(key, values[key]);
    }

    /// <summary>
    /// 初期値を変えた設定を、前の初期値のまま保存していた人にも 1 回だけ届ける。保存には全部の値が入るので、初期値を変えただけでは届かない。
    /// 組の値がどれか 1 つでも前の初期値と違う時は、ホストが決めた値なので触らない。
    /// </summary>
    private static void AdoptNewDefaults(int from)
    {
        if (from < 1)
            AdoptGroup("ワーカホリックのタスク", ("Workaholic/doOverride", 0), ("Workaholic/doOverride/assignCommonTasks", 0),
                ("Workaholic/doOverride/roleLongTasksNum", 3), ("Workaholic/doOverride/roleShortTasksNum", 3));
        if (from < 2)
        {
            // 殺害までの時間と同じ 10 秒だと、遅くなる前に倒れて何も起きない
            AdoptGroup("ヴァンパイアの遅くなり始める時間", ("Vampire/VampireKillDelay", 9), ("Vampire/VampireSpeedDown/VampireSpeedDownCount", 10));
            // 1 倍だと、標準の部屋では視界が広がらない
            AdoptGroup("ライターの最大視界", ("Lighter/LighterMaxVision", 10));
            // 0% だと、普通のシェリフと同じ動きになる
            AdoptGroup("バカシェリフの誤認の確率", ("SillySheriff/SillySheriffProbability", 0));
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

    // 5 つの枠を選んでいた設定の鍵 (枠を 1 つにする前の保存を読む時だけ使う)
    private const string OldPresetKey = "Preset";

    // 保存にあって今は無い設定 (入れていない役職パックの物など)。消さずに、そのまま書き戻す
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

    /// <summary>読めなかったファイルを上書きする前に残しておく</summary>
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

    /// <summary>今すぐ書く。書きかけで落ちても前のファイルが残るよう、別のファイルに書いてから置き換える。書けたら true。</summary>
    private static bool WriteNow()
    {
        // 接続済みで、ホストでなければ保存しない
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

    // ---- まとめて保存 ----
    // 値を 1 つ変えるたびに書くと、プリセットの切り替えのような一括の変更で何千回も書くことになる。
    // 変わった印だけ付けて、最後の変更から少し待ってから 1 回だけ書く。
    private const float SaveDelaySeconds = 1f;
    // 書けなかった時 (他のアプリがファイルを掴んでいるなど) は、印を残して少し後にもう一度書く
    private const float RetryDelaySeconds = 5f;
    private static bool dirty;
    private static float saveAt = -1f;

    public static void RequestSave()
    {
        // 接続済みで、ホストでなければ保存しない
        if (AmongUsClient.Instance != null && !AmongUsClient.Instance.AmHost) return;
        dirty = true;
        saveAt = UnityEngine.Time.realtimeSinceStartup + SaveDelaySeconds;
    }

    /// <summary>毎フレーム呼ぶ。予約から時間が経っていれば書く。</summary>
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
        /// <summary>保存した時の <see cref="OptionSaver.DefaultsRevision"/> (無い保存は 0)</summary>
        public int DefaultsRevision { get; set; }
        /// <summary>シングルオプションの値 (キー → 値)</summary>
        public Dictionary<string, int> Single { get; set; }
        /// <summary>プリセットごとの値 (キー → 値)</summary>
        public Dictionary<string, int>[] Presets { get; set; }
        /// <summary>プリセットごとの、役職を選ぶ設定の役職の名前 (キー → 名前)。番号は役職が増えるとずれるので、読む時はこちらを使う</summary>
        public Dictionary<string, string>[] Roles { get; set; }
    }
}
