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

/// <summary>
/// DLL だけを入れた・更新した環境の BepInEx 一式 (Doorstop・core・dotnet・patcher・設定) を、配布 zip と同じ物に揃える。
///
/// 配布 zip には目録 BepInEx/TownOfHost_L.package.txt (バージョンと、各ファイルの sha256) が入っている (tools/package.ps1 が作る)。
/// 手元の目録のバージョンが自分と違えば、同じバージョンのリリースの zip を取り寄せ、中身の違うファイルだけを入れ替える。
/// 使用中の DLL は上書きできないが改名はできるので、隣に書き出して照合してから、元を改名して入れ替える。効くのは次の起動から。
/// 目録は最後に書くので、途中で止まっても次の起動でやり直す。目録に無いファイル (他のプラグイン・interop・利用者のデータ) には触らない。
/// </summary>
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

    /// <summary>入れ替えの結果。ManifestText が null なら何もしていない</summary>
    public sealed class Result
    {
        public int Changed;
        internal string ManifestText;
        internal Manifest Next, Prev;
    }

    /// <summary>メインメニューの最初に 1 回。前回の退避物を消し、目録が合わなければ揃え始める</summary>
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
                Log.LogInfo("private build, not syncing"); // 0.0.0 のリリースは無い
                return;
            }

            string source = null;
#if DEBUG
            // 開発用のビルドはネットから取らない。手元の zip を渡した時だけ動く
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

    /// <summary>メインメニューの LateUpdate。終わった処理を主スレッドで締め、再起動を知らせる (試合中に終わったら次にメニューへ戻った時)</summary>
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

    /// <summary>BepInEx がゲームのフォルダの中に普通の形で入っている、Windows の 64bit だけ (配布 zip が x64 のため)</summary>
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

    /// <summary>指定のバージョンの zip を取り寄せて入れ替える (スレッドプールで動く。管理コードだけを使う)</summary>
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
            // ネットに繋がらない・まだ公開されていない時は数えない。取れた後の失敗だけを数える
            Directory.CreateDirectory(CacheDir);
            WriteAttempts(ReadAttempts(version) + 1, version);
            var result = Apply(zip, version);
            // 目録の無い・別のバージョンの zip は、何度取っても同じなので取り直さない
            if (result.ManifestText == null) WriteAttempts(MaxAttempts, version);
            return result;
        }
        finally { if (download != null) TryDelete(download); }
    }

    /// <summary>主スレッドで呼ぶ。設定を合わせ、最後に目録を書く。再起動が要るなら true</summary>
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
        // Newtonsoft は本編の il2cpp の物で裏のスレッドでは使えないので、URL だけを抜き出す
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

            // 退避先は入れ替える前に書いておく (途中で落ちても次の起動で片付けられる)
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

    // BepInEx.cfg は利用者も BepInEx も書き換えるのでファイルごとは替えず、配布側で変わった値だけを入れる。
    // 前の配布物と同じ値の項目と、前の配布の値から利用者が変えた項目には触らない (目録が無い初回は全部入れる)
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

    // 入れ替える前の物は使用中で消せないので、次の起動で消す。
    // 本体が無いのに退避物だけがあるなら入れ替えの途中で止まっているので、配布物に載っている物は戻す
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

    // 目録に書かれていても、ゲームのフォルダの外と、plugins・config には書かない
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

        // "version=<バージョン>" / "config <節>|<キー>=<値>" / "<sha256> <パス>"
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
