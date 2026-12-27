// Based on https://github.com/waffle-ful/Aeterna-End-K-not (Modules/PackageSync.cs, GPL-3.0)
using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using BepInEx;
using BepInEx.Configuration;

namespace TownOfHostL.Modules;

public static class PackageSync
{
    private const string ManifestPath = "BepInEx/TownOfHost_L.package.txt";
    private const string NewSuffix = ".tohl-new";
    private const string OldSuffix = ".tohl-old";
    private const string ReleaseApi = "https://api.github.com/repos/haru03741-glitch/TownOfHost_L/releases/tags/v";
    private const int MaxAttempts = 3;

    private static readonly BepInEx.Logging.ManualLogSource Log = BepInEx.Logging.Logger.CreateLogSource("TOH_L.PackageSync");
    private static readonly object ApplyLock = new();

    private static string Root => Paths.GameRootPath;
    private static string CacheDir => Path.Combine(Paths.BepInExRootPath, "cache");
    private static string CleanupPath => Path.Combine(CacheDir, "TownOfHost_L.package-cleanup.txt");
    private static string AttemptsPath => Path.Combine(CacheDir, "TownOfHost_L.package-attempts.txt");

    private static bool started;
    private static Task<Result> task;
    private static bool noticePending;

    public sealed class Result
    {
        public int Changed;
        internal string ManifestText;
        internal Manifest Next, Prev;
    }

    public static void OnMenuStart()
    {
        if (started) return;
        started = true;
        try
        {
            var enabled = Main.Instance.Config.Bind("Client Options", "Package Sync", true,
                "When only TownOfHost_L.dll was installed or updated, download the release package of the same version and replace the BepInEx files with the ones TownOfHost_L ships (Windows 64bit only). Takes effect from the next launch.");
            if (!Supported(out string why))
            {
                Log.LogInfo($"not available: {why}");
                return;
            }
            Cleanup();
            if (!enabled.Value) return;
            if (Main.IsPrivateBuild)
            {
                Log.LogInfo("private build, not syncing");
                return;
            }

            string source = null;
#if DEBUG
            source = Environment.GetEnvironmentVariable("TOHL_PACKAGE_ZIP");
            if (string.IsNullOrEmpty(source)) return;
#endif
            var local = ReadLocalManifest();
            if (local?.Version == Main.PluginVersion)
            {
                TryDelete(AttemptsPath);
                return;
            }
            if (ReadAttempts(Main.PluginVersion) >= MaxAttempts)
            {
                Log.LogWarning($"gave up syncing the package for {Main.PluginVersion}; install the release zip manually");
                return;
            }
            Log.LogInfo($"package {local?.Version ?? "none"} does not match {Main.PluginVersion}, syncing");
            task = Task.Run(() => SyncAsync(Main.PluginVersion, source));
        }
        catch (Exception ex)
        {
            Log.LogWarning($"startup check failed ({ex.GetType().Name}: {ex.Message})");
        }
    }

    public static void OnMenuUpdate()
    {
        if (task is { IsCompleted: true })
        {
            var done = task;
            task = null;
            try
            {
                noticePending = Finish(done.GetAwaiter().GetResult());
            }
            catch (Exception ex)
            {
                Log.LogWarning($"sync failed ({ex.GetType().Name}: {ex.Message}); will retry on the next launch");
            }
        }
        if (noticePending && ModUpdater.CanShowNotice)
        {
            noticePending = false;
            ModUpdater.ShowNotice(Translator.GetString("packageSyncRestart"));
        }
    }

    public static bool Supported(out string why)
    {
        why = null;
        if (!OperatingSystem.IsWindows()) why = "not Windows";
        else if (!Environment.Is64BitProcess) why = "32bit process";
        else if (!string.Equals(Path.GetFullPath(Paths.BepInExRootPath), Path.GetFullPath(Path.Combine(Root, "BepInEx")), StringComparison.OrdinalIgnoreCase)
                 || !File.Exists(Path.Combine(Root, "winhttp.dll")))
            why = "BepInEx is not installed in the game folder";
        return why == null;
    }

    public static async Task<Result> SyncAsync(string version, string source)
    {
        string download = null;
        try
        {
            string zip = source;
            if (string.IsNullOrEmpty(zip))
            {
                string url = await FindZipAsync(version).ConfigureAwait(false);
                if (url == null) return new Result();
                Directory.CreateDirectory(CacheDir);
                zip = download = Path.Combine(CacheDir, $"TownOfHost_L.package-{version}.zip");
                await DownloadAsync(url, zip).ConfigureAwait(false);
            }
            Directory.CreateDirectory(CacheDir);
            WriteAttempts(ReadAttempts(version) + 1, version);
            var result = Apply(zip, version);
            if (result.ManifestText == null) WriteAttempts(MaxAttempts, version);
            return result;
        }
        finally { if (download != null) TryDelete(download); }
    }

    public static bool Finish(Result result)
    {
        if (result?.ManifestText == null) return false;
        int configs = ApplyConfig(result.Prev, result.Next);
        string path = FullPath(ManifestPath);
        File.WriteAllText(path + NewSuffix, result.ManifestText);
        File.Move(path + NewSuffix, path, true);
        Log.LogInfo($"applied package {result.Next.Version}: {result.Changed} files, {configs} settings (takes effect from the next launch)");
        return result.Changed + configs > 0;
    }

    private static async Task<string> FindZipAsync(string version)
    {
        using HttpClient client = new() { Timeout = TimeSpan.FromSeconds(15) };
        client.DefaultRequestHeaders.Add("User-Agent", "TownOfHost Updater");
        using var response = await client.GetAsync(ReleaseApi + version).ConfigureAwait(false);
        if (response.StatusCode == HttpStatusCode.NotFound)
        {
            Log.LogInfo($"release v{version} is not published");
            return null;
        }
        response.EnsureSuccessStatusCode();
        string body = await response.Content.ReadAsStringAsync().ConfigureAwait(false);
        var match = Regex.Match(body, "\"browser_download_url\"\\s*:\\s*\"(https://github\\.com/[^\"]+/TownOfHost_L[^\"/]*\\.zip)\"");
        if (!match.Success) Log.LogInfo($"release v{version} has no package zip");
        return match.Success ? match.Groups[1].Value : null;
    }

    private static async Task DownloadAsync(string url, string path)
    {
        using HttpClient client = new() { Timeout = TimeSpan.FromMinutes(10) };
        using var response = await client.GetAsync(url, HttpCompletionOption.ResponseHeadersRead).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        using var src = await response.Content.ReadAsStreamAsync().ConfigureAwait(false);
        using var dst = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.None);
        await src.CopyToAsync(dst).ConfigureAwait(false);
    }

    private static Result Apply(string zipPath, string version)
    {
        lock (ApplyLock)
        {
            using var zip = ZipFile.OpenRead(zipPath);
            var entries = new Dictionary<string, ZipArchiveEntry>(StringComparer.OrdinalIgnoreCase);
            foreach (var e in zip.Entries)
                if (e.Name.Length > 0) entries[e.FullName.Replace('\\', '/')] = e;

            if (!entries.TryGetValue(ManifestPath, out var manifestEntry))
            {
                Log.LogInfo("the package has no manifest, nothing to do");
                return new Result();
            }
            string text;
            using (var reader = new StreamReader(manifestEntry.Open())) text = reader.ReadToEnd();
            var next = Manifest.Parse(text);
            if (next.Version != version)
            {
                Log.LogWarning($"the package is for {next.Version}, not {version}; nothing to do");
                return new Result();
            }
            var prev = ReadLocalManifest();

            var plan = new List<string>();
            foreach (var (rel, hash) in next.Files)
            {
                if (!IsSafe(rel) || !entries.ContainsKey(rel)) throw new InvalidDataException($"bad manifest entry: {rel}");
                if (!File.Exists(FullPath(rel)) || HashFile(FullPath(rel)) != hash) plan.Add(rel);
            }
            var stale = prev == null
                ? new List<string>()
                : prev.Files.Keys.Where(k => IsSafe(k) && !next.Files.ContainsKey(k) && File.Exists(FullPath(k))).ToList();

            try
            {
                foreach (string rel in plan)
                {
                    string staged = FullPath(rel) + NewSuffix;
                    Directory.CreateDirectory(Path.GetDirectoryName(staged)!);
                    entries[rel].ExtractToFile(staged, true);
                    if (HashFile(staged) != next.Files[rel]) throw new InvalidDataException($"staged file does not match: {rel}");
                }
            }
            catch
            {
                foreach (string rel in plan) TryDelete(FullPath(rel) + NewSuffix);
                throw;
            }

            string tag = $"{OldSuffix}-{DateTime.UtcNow.Ticks}";
            File.AppendAllLines(CleanupPath, plan.Concat(stale).Select(rel => rel + tag));
            var moved = new List<(string Full, bool HadOld)>();
            try
            {
                foreach (string rel in plan)
                {
                    string full = FullPath(rel);
                    bool had = File.Exists(full);
                    if (had) File.Move(full, full + tag);
                    moved.Add((full, had));
                    File.Move(full + NewSuffix, full);
                }
                foreach (string rel in stale)
                {
                    File.Move(FullPath(rel), FullPath(rel) + tag);
                    moved.Add((FullPath(rel), true));
                }
            }
            catch
            {
                for (int i = moved.Count - 1; i >= 0; i--)
                {
                    var (full, had) = moved[i];
                    try
                    {
                        if (File.Exists(full)) File.Move(full, full + NewSuffix, true);
                        if (had) File.Move(full + tag, full);
                    }
                    catch (Exception ex) { Log.LogError($"could not restore {full} ({ex.Message})"); }
                }
                foreach (string rel in plan) TryDelete(FullPath(rel) + NewSuffix);
                throw;
            }
            return new Result { Changed = plan.Count + stale.Count, ManifestText = text, Next = next, Prev = prev };
        }
    }

    private static int ApplyConfig(Manifest prev, Manifest next)
    {
        int changed = 0;
        foreach (var (key, value) in next.Config)
        {
            try
            {
                string prevValue = null;
                prev?.Config.TryGetValue(key, out prevValue);
                var entry = Entry(key);
                if (prevValue == value || entry == null) continue;
                string current = entry.GetSerializedValue();
                if (prevValue != null && !Same(entry, current, prevValue)) continue;
                entry.SetSerializedValue(value);
                if (entry.GetSerializedValue() == current) continue;
                changed++;
                Log.LogInfo($"BepInEx.cfg {key}: {current} -> {value}");
            }
            catch (Exception ex) { Log.LogWarning($"setting {key} failed ({ex.Message})"); }
        }
        return changed;
    }

    private static bool Same(ConfigEntryBase entry, string a, string b)
        => Equals(TomlTypeConverter.ConvertToValue(a, entry.SettingType), TomlTypeConverter.ConvertToValue(b, entry.SettingType));

    private static ConfigEntryBase Entry(string key)
    {
        string[] parts = key.Split('|', 2);
        var definition = new ConfigDefinition(parts[0], parts[1]);
        return ConfigFile.CoreConfig.ContainsKey(definition) ? ConfigFile.CoreConfig[definition] : null;
    }

    private static void Cleanup()
    {
        try
        {
            if (!File.Exists(CleanupPath)) return;
            var local = ReadLocalManifest();
            var remaining = new List<string>();
            foreach (string aside in File.ReadAllLines(CleanupPath).Distinct())
            {
                int cut = aside.LastIndexOf(OldSuffix, StringComparison.Ordinal);
                if (cut <= 0 || !IsSafe(aside)) continue;
                string rel = aside[..cut], full = FullPath(rel);
                try
                {
                    TryDelete(full + NewSuffix);
                    if (!File.Exists(FullPath(aside))) continue;
                    if (!File.Exists(full) && (local == null || local.Files.ContainsKey(rel))) File.Move(FullPath(aside), full);
                    else File.Delete(FullPath(aside));
                }
                catch { remaining.Add(aside); }
            }
            if (remaining.Count > 0) File.WriteAllLines(CleanupPath, remaining);
            else File.Delete(CleanupPath);
        }
        catch (Exception ex) { Log.LogWarning($"cleanup failed ({ex.Message})"); }
    }

    private static int ReadAttempts(string version)
    {
        try
        {
            if (!File.Exists(AttemptsPath)) return 0;
            string[] parts = File.ReadAllText(AttemptsPath).Trim().Split(' ');
            return parts.Length == 2 && parts[0] == version && int.TryParse(parts[1], out int n) ? n : 0;
        }
        catch { return 0; }
    }

    private static void WriteAttempts(int n, string version) => File.WriteAllText(AttemptsPath, $"{version} {n}");

    private static Manifest ReadLocalManifest()
    {
        string path = FullPath(ManifestPath);
        return File.Exists(path) ? Manifest.Parse(File.ReadAllText(path)) : null;
    }

    private static string HashFile(string path)
    {
        using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var sha = SHA256.Create();
        return Convert.ToHexString(sha.ComputeHash(fs)).ToLowerInvariant();
    }

    private static bool IsSafe(string rel)
        => rel.Length > 0 && !Path.IsPathRooted(rel) && !rel.Contains(':') && !rel.Contains('\\')
           && rel.Split('/').All(s => s.Length > 0 && s != "." && s != "..")
           && !rel.StartsWith("BepInEx/plugins/", StringComparison.OrdinalIgnoreCase)
           && !rel.StartsWith("BepInEx/config/", StringComparison.OrdinalIgnoreCase);

    private static string FullPath(string rel) => Path.Combine(Root, rel.Replace('/', Path.DirectorySeparatorChar));

    private static void TryDelete(string path)
    {
        try { File.Delete(path); } catch { }
    }

    internal sealed class Manifest
    {
        public string Version;
        public readonly Dictionary<string, string> Files = new(StringComparer.OrdinalIgnoreCase);
        public readonly Dictionary<string, string> Config = new();

        public static Manifest Parse(string text)
        {
            var m = new Manifest();
            foreach (string raw in text.Split('\n'))
            {
                string line = raw.Trim();
                int space = line.IndexOf(' '), eq = line.IndexOf('=');
                if (line.StartsWith("version=", StringComparison.Ordinal)) m.Version = line[8..];
                else if (line.StartsWith("config ", StringComparison.Ordinal) && eq > 0 && line[..eq].Contains('|')) m.Config[line[7..eq]] = line[(eq + 1)..];
                else if (space == 64) m.Files[line[65..]] = line[..64].ToLowerInvariant();
            }
            return m;
        }
    }
}
