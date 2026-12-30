using System;
using System.IO;
using HarmonyLib;
using TownOfHostL.SettingsUI;
using static TownOfHostL.Translator;

namespace TownOfHostL.Modules;

public static class SettingRewind
{
    private const string Tag = "SettingRewind";
    private static string FilePath => Path.GetFullPath("./TOHL_DATA/LastMatchSettings.txt");

    private static string taken;
    private static string last;
    private static bool loaded;
    private static string before;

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
    public static bool CanRestore => Last != null && Last != PresetStore.MakeText();
    public static bool CanUndo => before != null;

    public static void Take()
    {
        try { taken = PresetStore.MakeText(); }
        catch (Exception e) { Logger.Warn($"設定を控えられません: {e.Message}", Tag); }
    }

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

    public static void Command(ChatCommandContext c)
        => HostNote.Post(c.Arg(1).ToLowerInvariant() is "undo" or "u" ? Undo() : Restore());

    [HarmonyPatch(typeof(AmongUsClient), nameof(AmongUsClient.CoStartGame))]
    [TownOfHostL.Core.Modes.PatchBundle(TownOfHostL.Core.Modes.PatchBundles.Core)]
    static class StartPatch
    {
        public static void Prefix()
        {
            if (!AmongUsClient.Instance || !AmongUsClient.Instance.AmHost) return;
            if (taken == null) Take();
            if (taken == null) return;
            last = taken;
            loaded = true;
            taken = null;
            before = null;
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
                PresetStore.WriteFile(FilePath, last);
            }
            catch (Exception e) { Logger.Warn($"前の試合の設定を書けません: {e.Message}", Tag); }
        }
    }
}
