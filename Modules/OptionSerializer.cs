using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using UnityEngine;
using AmongUs.GameOptions;

namespace TownOfHostL.Modules;

public static class OptionSerializer
{
    private static LogHandler logger = Logger.Handler(nameof(OptionSerializer));
    private const string Header = "%TOHLOptions%", Footer = "%End%";
    private const string V2 = "v2;", V3 = "v3;";
    private static readonly DirectoryInfo exportDir = new("./TOHL_DATA/OptionOutputs");
    public static void SaveToClipboard()
    {
        GUIUtility.systemCopyBuffer = GenerateOptionsString();
        Logger.SendInGame(Utils.ColorString(Color.green, Translator.GetString("Message.CopiedOptions")));
    }
    public static void SaveToFile()
    {
        if (!exportDir.Exists)
        {
            exportDir.Create();
        }
        var output = $"{exportDir.FullName}/Preset{OptionItem.CurrentPreset}_{DateTime.Now.Ticks}.txt";
        File.WriteAllText(output, GenerateOptionsString());
        Utils.OpenDirectory(exportDir.FullName);
        Logger.SendInGame(Utils.ColorString(Color.green, Translator.GetString("Message.ExportedOptions")));
    }
    public static void LoadFromClipboard()
    {
        LoadOptionsString(Platform.GameApiCompat.ReadClipboard());
    }
    public static void ResetToDefault()
    {
        foreach (var x in OptionItem.AllOptions.ToArray())
            if (x is not PresetOptionItem && !ChatCommandTable.IsModeratorOption(x)) x.SetValue(x.DefaultValue);
    }
    public static string GenerateOptionsString()
    {
        var builder = new StringBuilder(Header, 1024);
        builder.Append(V3);
        builder.Append(GenerateModOptionsString());
        builder.Append('&');
        builder.Append(GenerateVanillaOptionsString());
        builder.Append(Footer);
        return builder.ToString();
    }
    public static string GenerateModOptionsString()
    {
        var builder = new StringBuilder(4096);
        foreach (var option in OptionItem.AllOptions)
        {
            if (option is PresetOptionItem || ChatCommandTable.IsModeratorOption(option)) continue;
            var value = option.GetValue();
            if (value == option.DefaultValue) continue;
            var key = option.Key;
            if (key.IndexOfAny(Reserved) >= 0 || key.Contains(Footer))
            {
                logger.Warn($"区切りの文字を含むキーなので書き出しません: {key}");
                continue;
            }
            builder.Append(key).Append(KeyValueSeparator).Append(value).Append(EntrySeparator);
        }
        return builder.ToString();
    }
    private const char EntrySeparator = ';', KeyValueSeparator = '=';
    private static readonly char[] Reserved = { EntrySeparator, KeyValueSeparator, '&' };
    public static string GenerateVanillaOptionsString()
    {
        byte[] bytes = GameOptionsManager.Instance.gameOptionsFactory.ToBytes(GameOptionsManager.Instance.CurrentGameOptions, false);
        return Convert.ToBase64String(bytes);
    }
    public static void LoadOptionsString(string source)
    {
        if (!AmongUsClient.Instance.AmHost)
        {
            Logger.SendInGame(Translator.GetString("Message.OnlyHostCanLoadOptions"));
            return;
        }

        if (string.IsNullOrEmpty(source))
        {
            logger.Info("文字列が空");
            goto Failed;
        }

        var headerAt = source.IndexOf(Header);
        if (headerAt < 0)
        {
            logger.Info("ヘッダがありません");
            goto Failed;
        }
        var footerAt = source.IndexOf(Footer, headerAt);
        if (footerAt < 0)
        {
            logger.Info("フッタがありません");
            goto Failed;
        }
        source = source[(headerAt + Header.Length)..footerAt];

        try
        {
            var entries = source.Split('&');
            if (entries.Length < 2) throw new FormatException("本編の設定がありません");
            // 途中まで差し替えて失敗にならないように、両方読めることを先に確かめる
            var vanilla = ReadVanillaOptions(entries[1]) ?? throw new FormatException("本編の設定が読めません");
            PresetBackup.Auto("load");
            SettingRewind.KeepBefore();
            int version = entries[0].StartsWith(V3, StringComparison.Ordinal) ? 3 : entries[0].StartsWith(V2, StringComparison.Ordinal) ? 2 : 1;
            LoadModOptionsString(version == 1 ? entries[0] : entries[0][V2.Length..], version);
            if (RoomOptions.Entered) Logger.Warn("試合の間は本編の設定を読み込みません", "OptionSerializer");
            else LoadVanillaOptions(vanilla);
            Logger.SendInGame(Utils.ColorString(Color.green, Translator.GetString("Message.LoadedOptions")));
        }
        catch (Exception ex)
        {
            logger.Exception(ex);
            goto Failed;
        }
        return;

    Failed:
        Logger.SendInGame(Translator.GetString("Message.FailedToLoadOptions"));
    }
    public static void LoadModOptionsString(string source) => LoadModOptionsString(source, 3);
    public static void LoadModOptionsString(string source, int version)
    {
        var entries = source.Split(EntrySeparator, StringSplitOptions.RemoveEmptyEntries);
        var parsed = new Dictionary<OptionItem, int>(entries.Length);
        var values = new Dictionary<string, int>(entries.Length);
        var unknown = 0;
        foreach (var entry in entries)
        {
            var at = entry.LastIndexOf(KeyValueSeparator);
            if (at <= 0 || !int.TryParse(entry[(at + 1)..], out var value))
            {
                logger.Info($"読めない項目を飛ばします: {entry}");
                continue;
            }
            values[entry[..at]] = value;
        }
        OptionItem.MoveOldKeys(values);
        foreach (var (key, value) in values)
            if (OptionItem.TryGetByKey(key, out var option)) parsed[option] = option.FromVersion(value, version);
            else unknown++;
        if (unknown > 0) logger.Info($"今の版に無い設定 {unknown} 個を読み飛ばしました");
        SettingsUI.SettingsPages.Batch(() =>
        {
            foreach (var option in OptionItem.AllOptions)
            {
                if (option is PresetOptionItem || ChatCommandTable.IsModeratorOption(option)) continue;
                option.SetValue(parsed.TryGetValue(option, out var value) ? value : option.DefaultValue, false);
            }
        });
    }
    private static IGameOptions ReadVanillaOptions(string source)
        => GameOptionsManager.Instance.gameOptionsFactory.FromBytes(Convert.FromBase64String(source));

    public static void LoadVanillaOptions(AmongUs.GameOptions.IGameOptions options)
    {
        if (options == null || options.GameMode != GameOptionsManager.Instance.CurrentGameOptions.GameMode) { Logger.Warn("今のモードと違う本編の設定なので読み込みません", "OptionSerializer"); return; }
        SettingsUI.VanillaGame.MarkCustom(options);
        SettingsUI.VanillaGame.KeepRoomLanguage(options, GameOptionsManager.Instance.CurrentGameOptions);
        GameOptionsManager.Instance.GameHostOptions = GameOptionsManager.Instance.CurrentGameOptions = options; // ロビーで部屋の設定を置き換える
        GameManager.Instance.LogicOptions.SetGameOptions(options); // ロビーで部屋の設定を置き換える
        GameManager.Instance.LogicOptions.SyncOptions();
    }
}
