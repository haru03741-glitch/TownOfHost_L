using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using TownOfHostL.SettingsUI;

namespace TownOfHostL.Modules;

/// <summary>
/// プリセットのバックアップ。TOHL_DATA/PresetBackups/<日時>_<わけ>.zip に、保存したプリセット (TOHL_DATA/Presets/*.txt) を全部と、
/// その時の今の設定 (_current.txt) をまとめて入れる。新しい 30 個だけ残す。
/// ・自動: 1 日 1 回 (プリセットの頁を開いた時)・プリセットを上書きする前・消す前・おまかせで設定を変える前・復元する前
/// ・手で: プリセットの頁の「バックアップ」
/// ・復元: いちばん新しいバックアップ (「復元する前」の物は飛ばす) のプリセットを全部書き戻す。同じ名前は上書きする。
///   その時の今の設定は「バックアップ時の設定」という名前のプリセットにする (読み込むかは人が選ぶ)
/// </summary>
public static class PresetBackup
{
    private const string Tag = "PresetBackup";
    private const int Keep = 30;
    private const string CurrentEntry = "_current.txt";
    public const string RestoredCurrentName = "バックアップ時の設定";
    public static string Dir => Path.GetFullPath("./TOHL_DATA/PresetBackups/");

    static DateTime lastAuto = DateTime.MinValue;
    static string lastAutoReason = "";

    /// <summary>自動のバックアップ。同じわけで 5 秒以内に続いた物はまとめる</summary>
    public static void Auto(string reason)
    {
        try
        {
            var now = DateTime.Now;
            if (reason == lastAutoReason && (now - lastAuto).TotalSeconds < 5) return;
            lastAuto = now;
            lastAutoReason = reason;
            Make(reason);
        }
        catch (Exception e) { Logger.Warn($"自動のバックアップを作れません: {e.Message}", Tag); }
    }

    /// <summary>今日まだ作っていなければ作る (プリセットの頁を開いた時)</summary>
    public static void Daily()
    {
        try
        {
            var today = DateTime.Now.ToString("yyyyMMdd");
            if (List().Any(f => Path.GetFileName(f).StartsWith(today, StringComparison.Ordinal))) return;
            Make("daily");
        }
        catch (Exception e) { Logger.Warn($"1 日 1 回のバックアップを作れません: {e.Message}", Tag); }
    }

    /// <summary>バックアップを作る。作ったファイルの道を返す</summary>
    public static string Make(string reason)
    {
        Directory.CreateDirectory(Dir);
        var file = Path.Combine(Dir, $"{DateTime.Now:yyyyMMdd_HHmmss_fff}_{reason}.zip");
        for (int n = 2; File.Exists(file) && n < 100; n++) file = Path.Combine(Dir, $"{DateTime.Now:yyyyMMdd_HHmmss_fff}_{reason}_{n}.zip");
        int count = 0;
        using (var fs = new FileStream(file, FileMode.CreateNew))
        using (var zip = new ZipArchive(fs, ZipArchiveMode.Create))
        {
            foreach (var name in PresetStore.Names())
            {
                var text = PresetStore.ReadText(name);
                if (text == null) continue;
                Write(zip, name + ".txt", text);
                count++;
            }
            try { Write(zip, CurrentEntry, PresetStore.MakeText()); }
            catch (Exception e) { Logger.Warn($"今の設定を入れられません: {e.Message}", Tag); }
        }
        Logger.Info($"プリセットのバックアップを作りました ({count} 件・{reason}): {Path.GetFileName(file)}", Tag);
        Trim();
        return file;
    }

    static void Write(ZipArchive zip, string entry, string text)
    {
        var e = zip.CreateEntry(entry, CompressionLevel.Optimal);
        using var s = e.Open();
        var b = Encoding.UTF8.GetBytes(text);
        s.Write(b, 0, b.Length);
    }

    /// <summary>バックアップのファイル (新しい順)</summary>
    public static List<string> List()
    {
        try
        {
            if (!Directory.Exists(Dir)) return new();
            return Directory.GetFiles(Dir, "*.zip").OrderByDescending(f => Path.GetFileName(f), StringComparer.Ordinal).ToList();
        }
        catch (Exception) { return new(); }
    }

    static void Trim()
    {
        foreach (var old in List().Skip(Keep))
            try { File.Delete(old); } catch (Exception) { }
    }

    /// <summary>復元に使うバックアップ (「復元する前」の物は飛ばす)。無ければ null</summary>
    public static string LatestForRestore() => List().FirstOrDefault(f => !Path.GetFileNameWithoutExtension(f).Contains("_before-restore"));

    /// <summary>バックアップの日時と件数の短い文 (知らせに出す)</summary>
    public static string Describe(string file)
    {
        var name = Path.GetFileNameWithoutExtension(file);
        var when = name.Length >= 15 && DateTime.TryParseExact(name[..15], "yyyyMMdd_HHmmss", null, System.Globalization.DateTimeStyles.None, out var t)
            ? t.ToString("M/d HH:mm") : name;
        int n = 0;
        try
        {
            using var zip = new ZipArchive(File.OpenRead(file), ZipArchiveMode.Read);
            n = zip.Entries.Count(e => e.Name != CurrentEntry && e.Name.EndsWith(".txt", StringComparison.OrdinalIgnoreCase));
        }
        catch (Exception) { }
        return string.Format(Translator.GetString("PresetBackup.Describe"), when, n);
    }

    /// <summary>バックアップのプリセットを書き戻す。書き戻した数 (読めなければ -1)</summary>
    public static int Restore(string file)
    {
        try
        {
            Make("before-restore");
            Directory.CreateDirectory(PresetStore.Dir);
            int n = 0;
            using var zip = new ZipArchive(File.OpenRead(file), ZipArchiveMode.Read);
            foreach (var e in zip.Entries)
            {
                if (e.Length > 512 * 1024 || !e.Name.EndsWith(".txt", StringComparison.OrdinalIgnoreCase)) continue;
                string text;
                using (var r = new StreamReader(e.Open(), Encoding.UTF8)) text = r.ReadToEnd();
                if (!PresetStore.IsPresetText(text)) continue;
                var name = e.Name == CurrentEntry ? RestoredCurrentName : Path.GetFileNameWithoutExtension(e.Name);
                if (!PresetStore.ValidName(name)) continue;
                File.WriteAllText(Path.Combine(PresetStore.Dir, name + ".txt"), text);
                if (e.Name != CurrentEntry) n++;
            }
            Logger.Info($"プリセットのバックアップを書き戻しました ({n} 件): {Path.GetFileName(file)}", Tag);
            return n;
        }
        catch (Exception e)
        {
            Logger.Warn($"バックアップを書き戻せません: {e.Message}", Tag);
            return -1;
        }
    }

    /// <summary>バックアップのフォルダをエクスプローラーで開く</summary>
    public static void OpenFolder()
    {
        try
        {
            Directory.CreateDirectory(Dir);
            System.Diagnostics.Process.Start("explorer.exe", "\"" + Dir + "\"");
        }
        catch (Exception e) { Logger.Warn(e.Message, Tag); }
    }
}
