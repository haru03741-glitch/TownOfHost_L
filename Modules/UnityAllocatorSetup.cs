// Based on https://github.com/waffle-ful/Aeterna-End-K-not (Modules/UnityAllocatorSetup.cs, GPL-3.0)
using System;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using BepInEx;
using TownOfHostL.Attributes;

namespace TownOfHostL.Modules;

// Unity プレイヤーのネイティブアロケータ設定 (boot.config の memorysetup-*) を上書きするファイルを用意する。
// 同梱の doorstop_config.ini が `boot_config_override=BepInEx\config\TownOfHost_L.boot.config` を指しており、
// Doorstop は起動時にゲームの boot.config の代わりにこのファイルを Unity へ読ませる (ファイルが無ければ素通り)。
// 読まれるのは起動の最初だけなので、ここで書いた内容が効くのは次回起動から。
//
// 上書きは「置換」なので、ゲームの boot.config を毎回写してから鍵を足す (ゲーム更新で本編の行が変わっても追従する)。
//
// 足す鍵 (Unity 2022.3 プレイヤーの既定値と比べて):
//   - bucket allocator (16〜128B の小物用) は既定 4MB×1 ブロックで足りず、溢れた小物が汎用ヒープへ落ちて断片化する。
//     上限を 8 ブロックにすると実使用は 3 ブロック程度で収まる。
//   - 汎用ヒープ (main / thread) のブロックを 16MB → 4MB にして、空いたブロックを手放しやすくする。
// 同じロビーで試合を重ねた時のメモリの積み上がりが小さくなる (1 試合目は変わらない)。
public static class UnityAllocatorSetup
{
    public const string OverrideFileName = "TownOfHost_L.boot.config";
    private const string IniValue = @"BepInEx\config\" + OverrideFileName;

    private static readonly (string Key, string Value)[] Settings =
    [
        ("memorysetup-bucket-allocator-block-count", "8"),
        ("memorysetup-main-allocator-block-size", "4194304"),
        ("memorysetup-thread-allocator-block-size", "4194304"),
        // Unity は CPU のコアの数だけ作業用スレッドを立てて待たせ続ける (16 コアなら 15 本)。
        // Among Us は作業用スレッドをほとんど使わないので減らす (試合中の CPU が 4 割ほど減り、スレッドとメモリも減る)
        ("job-worker-count", "2"),
        // 裏の作業用スレッド (既定はコアの数だけ) も 1 本で足りる
        ("background-job-worker-count", "1"),
        // 描画と小物置き場のブロックも小さくする
        ("memorysetup-gfx-main-allocator-block-size", "4194304"),
        ("memorysetup-gfx-thread-allocator-block-size", "4194304"),
        ("memorysetup-cache-allocator-block-size", "1048576"),
        ("memorysetup-typetree-allocator-block-size", "1048576")
    ];

    private static readonly BepInEx.Logging.ManualLogSource Log = BepInEx.Logging.Logger.CreateLogSource("TOH_L.UnityAllocator");

    private static readonly Regex OverrideLine = new(@"^[ \t]*boot_config_override[ \t]*=([^\r\n]*)", RegexOptions.Multiline);

    // 切ると次の起動から上書きのファイルを消し、ゲームの boot.config のままになる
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
                // 書き込み途中で終了しても半端な内容を Unity へ渡さないよう、別名で書いてから置き換える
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

    // MOD 側 (.NET) のヒープの隙間を詰めさせる行。配布 zip の doorstop_config.ini には入っているが、DLL だけ更新された環境には無いので足す。
    // 同じ所に TOHL が置いた行 (GCgen0MaxBudget) がある時だけ、そのすぐ後ろに書く。効くのは次の起動から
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

    // ゲームの行を写し、こちらで設定する鍵の行だけ差し替える (既に写し済みの物を読んでも結果は同じ)。
    private static string BuildOverride(string gameBootConfig)
    {
        var lines = gameBootConfig.Replace("\r\n", "\n").Split('\n')
            .Select(l => l.TrimEnd())
            .Where(l => l.Length > 0 && !Settings.Any(s => l.StartsWith(s.Key + "=", StringComparison.Ordinal)))
            .ToList();

        lines.AddRange(Settings.Select(s => $"{s.Key}={s.Value}"));
        return string.Join("\n", lines) + "\n";
    }

    // doorstop_config.ini は配布 zip の物なので、DLL だけ更新された環境では行が空のまま残る。
    // 空の時だけこのファイルを指すように書き足す (利用者が別の値を入れていれば触らない)。効くのは次回起動から。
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
