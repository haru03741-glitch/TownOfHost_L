// Based on https://github.com/waffle-ful/Aeterna-End-K-not (Modules/UnityAllocatorSetup.cs, GPL-3.0)
using System;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using BepInEx;
using TownOfHostL.Attributes;

namespace TownOfHostL.Modules;

public static class UnityAllocatorSetup
{
    public const string OverrideFileName = "TownOfHost_L.boot.config";
    private const string IniValue = @"BepInEx\config\" + OverrideFileName;

    private static readonly (string Key, string Value)[] Settings =
    [
        ("memorysetup-bucket-allocator-block-count", "8"),
        ("memorysetup-main-allocator-block-size", "4194304"),
        ("memorysetup-thread-allocator-block-size", "4194304"),
        ("job-worker-count", "2"),
        ("background-job-worker-count", "1"),
        ("memorysetup-gfx-main-allocator-block-size", "4194304"),
        ("memorysetup-gfx-thread-allocator-block-size", "4194304"),
        ("memorysetup-cache-allocator-block-size", "1048576"),
        ("memorysetup-typetree-allocator-block-size", "1048576")
    ];

    private static readonly BepInEx.Logging.ManualLogSource Log = BepInEx.Logging.Logger.CreateLogSource("TOH_L.UnityAllocator");

    private static readonly Regex OverrideLine = new(@"^[ \t]*boot_config_override[ \t]*=([^\r\n]*)", RegexOptions.Multiline);

    static bool Enabled() => Main.Instance?.Config.Bind("Client Options", "Unity Allocator Tuning", true,
        "Give Unity a boot.config with smaller allocator blocks and fewer job worker threads (BepInEx/config/TownOfHost_L.boot.config) so CPU and memory use stay low. Takes effect from the next launch.").Value ?? true;

    [PluginModuleInitializer]
    public static void Run()
    {
        try
        {
            string overridePath = Path.Combine(Paths.ConfigPath, OverrideFileName);
            string gameBootConfig = Path.Combine(Paths.GameRootPath, $"{Paths.ProcessName}_Data", "boot.config");

            if (!Enabled() || !File.Exists(gameBootConfig))
            {
                if (File.Exists(overridePath))
                {
                    File.Delete(overridePath);
                    Log.LogInfo("UNITYALLOC: override removed (takes effect from the next launch)");
                }

                return;
            }

            string content = BuildOverride(File.ReadAllText(gameBootConfig));
            string current = File.Exists(overridePath) ? File.ReadAllText(overridePath) : null;

            if (current != content)
            {
                string tmpPath = overridePath + ".tmp";
                File.WriteAllText(tmpPath, content);
                File.Move(tmpPath, overridePath, true);
                Log.LogInfo($"UNITYALLOC: override {(current == null ? "created" : "updated")} (takes effect from the next launch)");
            }

            EnsureDoorstopPointsHere();
            EnsureGcConserve();
        }
        catch (Exception e)
        {
            Log.LogWarning($"UNITYALLOC: failed ({e.GetType().Name}: {e.Message})");
        }
    }

    private static void EnsureGcConserve()
    {
        string ini = Path.Combine(Paths.GameRootPath, "doorstop_config.ini");
        if (!File.Exists(ini)) return;

        string text = File.ReadAllText(ini);
        if (text.Contains("DOTNET_GCConserveMemory")) return;
        Match m = Regex.Match(text, @"^DOTNET_GCgen0MaxBudget=[^\r\n]*", RegexOptions.Multiline);
        if (!m.Success) return;

        string tmpPath = ini + ".tmp";
        File.WriteAllText(tmpPath, text.Insert(m.Index + m.Length, (text.Contains("\r\n") ? "\r\n" : "\n") + "DOTNET_GCConserveMemory=5"));
        File.Move(tmpPath, ini, true);
        Log.LogInfo("UNITYALLOC: doorstop_config.ini now compacts the .NET heap (takes effect from the next launch)");
    }

    private static string BuildOverride(string gameBootConfig)
    {
        var lines = gameBootConfig.Replace("\r\n", "\n").Split('\n')
            .Select(l => l.TrimEnd())
            .Where(l => l.Length > 0 && !Settings.Any(s => l.StartsWith(s.Key + "=", StringComparison.Ordinal)))
            .ToList();

        lines.AddRange(Settings.Select(s => $"{s.Key}={s.Value}"));
        return string.Join("\n", lines) + "\n";
    }

    private static void EnsureDoorstopPointsHere()
    {
        string ini = Path.Combine(Paths.GameRootPath, "doorstop_config.ini");
        if (!File.Exists(ini)) return;

        string text = File.ReadAllText(ini);
        Match m = OverrideLine.Match(text);
        if (!m.Success)
        {
            Log.LogWarning("UNITYALLOC: doorstop_config.ini has no boot_config_override line, so the allocator settings are not applied");
            return;
        }

        Group valueGroup = m.Groups[1];
        string value = valueGroup.Value.Trim();
        if (value.Length > 0)
        {
            string target = Path.GetFullPath(Path.Combine(Paths.GameRootPath, value));
            if (!string.Equals(target, Path.GetFullPath(Path.Combine(Paths.ConfigPath, OverrideFileName)), StringComparison.OrdinalIgnoreCase))
                Log.LogWarning($"UNITYALLOC: doorstop_config.ini points boot_config_override at {value}, so the allocator settings are not applied");
            return;
        }

        string tmpPath = ini + ".tmp";
        File.WriteAllText(tmpPath, text[..valueGroup.Index] + IniValue + text[(valueGroup.Index + valueGroup.Length)..]);
        File.Move(tmpPath, ini, true);
        Log.LogInfo("UNITYALLOC: doorstop_config.ini now hands the override to Unity (takes effect from the next launch)");
    }
}
