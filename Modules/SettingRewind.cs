using System;
using System.IO;
using HarmonyLib;
using TownOfHostL.SettingsUI;
using static TownOfHostL.Translator;

namespace TownOfHostL.Modules;

/// <summary>
/// 「前の試合と同じ設定に戻す」。ホストが試合を始めた時の設定 (TOHL の設定・本編の設定・スポーンのピン) を覚えておき、1 回で戻す。
/// 覚えるのは開始ボタンを押した時 (ランダムマップなどで書き換わる前) で、本当に始まった時に「前の試合」にする。
/// ゲームを閉じても残るように TOHL_DATA/LastMatchSettings.txt へ書く。
/// 戻す前・友達の番号 (SettingShare) を読み込む前の設定も 1 つ覚えていて、やめて元に戻せる
/// </summary>
public static class SettingRewind
{
    private const string Tag = "SettingRewind";
    private static string FilePath => Path.GetFullPath("./TOHL_DATA/LastMatchSettings.txt");

    private static string taken;    // 秒読みを始めた時の設定
    private static string last;     // 前の試合の設定
    private static bool loaded;
    private static string before;   // 戻す・読み込む前の設定

    private static string Last
    {
        get
        {
            if (loaded) return last;
            loaded = true;
            try { if (File.Exists(FilePath) && File.ReadAllText(FilePath) is { } text && PresetStore.IsPresetText(text)) last = text; }
            catch (Exception e) { Logger.Warn($"前の試合の設定を読めません: {e.Message}", Tag); }
            return last;
        }
    }

    public static bool HasLast => Last != null;
    /// <summary>今の設定が前の試合と違うか (戻す物があるか)</summary>
    public static bool CanRestore => Last != null && Last != PresetStore.MakeText();
    public static bool CanUndo => before != null;

    /// <summary>秒読みを始める時 (設定が試合のために書き換わる前)</summary>
    public static void Take()
    {
        try { taken = PresetStore.MakeText(); }
        catch (Exception e) { Logger.Warn($"設定を控えられません: {e.Message}", Tag); }
    }

    /// <summary>設定を丸ごと替える前に、今の設定を覚える (やめて元に戻す時に使う)</summary>
    internal static void KeepBefore() => before = PresetStore.MakeText();

    public static string Restore()
    {
        if (!SettingsPages.HostCanEdit()) return GetString("PresetPage.OnlyHost");
        if (Last == null) return GetString("SettingRewind.None");
        if (!CanRestore) return GetString("SettingRewind.Same");
        PresetBackup.Auto("rewind");
        KeepBefore();
        PresetStore.ApplyExact(Last);
        SettingsPages.RefreshAllSafe();
        return GetString("SettingRewind.Done");
    }

    public static string Undo()
    {
        if (!SettingsPages.HostCanEdit()) return GetString("PresetPage.OnlyHost");
        if (before == null) return GetString("AutoPreset.NothingToUndo");
        var text = before;
        before = null;
        PresetStore.ApplyExact(text);
        SettingsPages.RefreshAllSafe();
        return GetString("SettingRewind.Undone");
    }

    /// <summary>/again: 前の試合と同じ設定に戻す。/again undo: やめて元に戻す</summary>
    public static void Command(ChatCommandContext c)
        => HostNote.Post(c.Arg(1).ToLowerInvariant() is "undo" or "u" ? Undo() : Restore());

    [HarmonyPatch(typeof(AmongUsClient), nameof(AmongUsClient.CoStartGame))]
    [TownOfHostL.Core.Modes.PatchBundle(TownOfHostL.Core.Modes.PatchBundles.Core)]
    static class StartPatch
    {
        public static void Prefix()
        {
            if (!AmongUsClient.Instance || !AmongUsClient.Instance.AmHost) return;
            // 秒読みの頭を通らずに始まった時 (本編のかくれんぼなど) は、ここで控える
            if (taken == null) Take();
            if (taken == null) return;
            last = taken;
            loaded = true;
            taken = null;
            before = null;
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
                File.WriteAllText(FilePath, last);
            }
            catch (Exception e) { Logger.Warn($"前の試合の設定を書けません: {e.Message}", Tag); }
        }
    }
}
