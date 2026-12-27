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
/// その時の今の設定 (_current.txt) をまとめて入れる。新しい 10 個だけ残す。★ を付けた物 (名前の終わりが _star) は数に入れず、消さない。
/// ・自動: 1 日 1 回 (プリセットの頁を開いた時)・プリセットを上書きする前・消す前・設定を丸ごと替える前・戻す前。
///   いちばん新しい物と中身が同じなら作らない (同じ物で 10 個が埋まらないように)
/// ・手で: プリセットの頁の「今すぐバックアップ」
/// ・戻す: 一覧から選ぶ。設定だけ (RestoreSettings) か、プリセットも全部 (Restore)
/// </summary>
public static class PresetBackup
{
    private const string Tag = "PresetBackup";
    public const int Keep = 10;
    private const string StarMark = "_star";
    private const string CurrentEntry = "_current.txt";
    public const string RestoredCurrentName = "バックアップ時の設定";
    public static string Dir => Path.GetFullPath("./TOHL_DATA/PresetBackups/");

    static DateTime lastAuto = DateTime.MinValue;
    static string lastAutoReason = "";

    /// <summary>自動のバックアップ。同じわけで 5 秒以内に続いた物はまとめる</summary>
    /// <param name="protect">これから戻すバックアップ (数の上限で消さない)</param>
    public static void Auto(string reason, string protect = null)
    {
        try
        {
            var now = DateTime.Now;
            if (reason == lastAutoReason && (now - lastAuto).TotalSeconds < 5) return;
            lastAuto = now;
            lastAutoReason = reason;
            if (!SameAsNewest()) Make(reason, protect);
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
            if (!SameAsNewest()) Make("daily");
        }
        catch (Exception e) { Logger.Warn($"1 日 1 回のバックアップを作れません: {e.Message}", Tag); }
    }

    public static string Make(string reason, string protect = null)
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
        Trim(protect);
        return file;
    }

    /// <summary>いちばん新しいバックアップと、今のプリセット・設定が全部同じか</summary>
    static bool SameAsNewest()
    {
        try
        {
            var newest = List().FirstOrDefault();
            if (newest == null) return false;
            var names = PresetStore.Names();
            using var zip = new ZipArchive(File.OpenRead(newest), ZipArchiveMode.Read);
            if (zip.Entries.Count != names.Count + 1) return false;
            string In(string entry)
            {
                if (zip.GetEntry(entry) is not { } e) return null;
                using var r = new StreamReader(e.Open(), Encoding.UTF8);
                return r.ReadToEnd();
            }
            return In(CurrentEntry) == PresetStore.MakeText() && names.All(n => PresetStore.ReadText(n) is { } text && In(n + ".txt") == text);
        }
        catch (Exception) { return false; }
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

    static void Trim(string protect)
    {
        foreach (var old in List().Where(f => !IsStarred(f)).Skip(Keep))
            if (old != protect)
                try { File.Delete(old); } catch (Exception) { }
    }

    // ---- 一覧に出す物 ----

    /// <summary>★ が付いているか (付いている物は消さない)</summary>
    public static bool IsStarred(string file) => Path.GetFileNameWithoutExtension(file).EndsWith(StarMark, StringComparison.Ordinal);

    /// <summary>★ を付ける・外す (ファイルの名前を変える)。今 ★ が付いているかを返す</summary>
    public static bool ToggleStar(string file)
    {
        bool on = !IsStarred(file);
        var name = Path.GetFileNameWithoutExtension(file);
        name = on ? name + StarMark : name[..^StarMark.Length];
        File.Move(file, Path.Combine(Path.GetDirectoryName(file)!, name + ".zip"));
        return on;
    }

    /// <summary>作った日時</summary>
    public static string When(string file)
    {
        var name = Path.GetFileNameWithoutExtension(file);
        return name.Length >= 15 && DateTime.TryParseExact(name[..15], "yyyyMMdd_HHmmss", null, System.Globalization.DateTimeStyles.None, out var t)
            ? t.ToString("M/d HH:mm") : name;
    }

    // 作ったわけと入っているプリセットの数 (★ の付け外しで名前が変わっても、日時の部分は同じ)
    static readonly Dictionary<string, int> counts = new();

    /// <summary>何の時に作ったか・プリセットがいくつ入っているか</summary>
    public static string About(string file)
    {
        // <日時 19 字>_<わけ>[_番号][_star]
        var name = Path.GetFileNameWithoutExtension(file);
        var reason = name.Length > 20 ? name[20..].Split('_')[0] : "";
        var key = "PresetBackup.Reason." + reason;
        var id = name.Length >= 19 ? name[..19] : name;
        if (!counts.TryGetValue(id, out int n))
        {
            try
            {
                using var zip = new ZipArchive(File.OpenRead(file), ZipArchiveMode.Read);
                n = zip.Entries.Count(e => e.Name != CurrentEntry && e.Name.EndsWith(".txt", StringComparison.OrdinalIgnoreCase));
            }
            catch (Exception) { n = 0; }
            counts[id] = n;
        }
        return string.Format(Translator.GetString("PresetBackup.About"), Translator.HasString(key) ? Translator.GetString(key) : reason, n);
    }

    // ---- 戻す ----

    /// <summary>その時の設定だけを今の設定に当てる (プリセットはそのまま)。やめる時は SettingRewind.Undo</summary>
    public static string RestoreSettings(string file)
    {
        if (!SettingsPages.HostCanEdit()) return Translator.GetString("PresetPage.OnlyHost");
        try
        {
            string text;
            using (var zip = new ZipArchive(File.OpenRead(file), ZipArchiveMode.Read))
            {
                if (zip.GetEntry(CurrentEntry) is not { Length: <= 512 * 1024 } e) return Translator.GetString("PresetBackup.CouldntRestore");
                using var r = new StreamReader(e.Open(), Encoding.UTF8);
                text = r.ReadToEnd();
            }
            if (!PresetStore.IsPresetText(text)) return Translator.GetString("PresetBackup.CouldntRestore");
            Auto("before-restore", file);
            SettingRewind.KeepBefore();
            PresetStore.ApplyExact(text);
            SettingsPages.RefreshAllSafe();
            Logger.Info($"バックアップの設定に戻しました: {Path.GetFileName(file)}", Tag);
            return string.Format(Translator.GetString("PresetBackup.SettingsRestored"), When(file));
        }
        catch (Exception e)
        {
            Logger.Warn($"バックアップの設定を戻せません: {e.Message}", Tag);
            return Translator.GetString("PresetBackup.CouldntRestore");
        }
    }

    /// <summary>バックアップのプリセットを書き戻す。書き戻した数 (読めなければ -1)</summary>
    public static int Restore(string file)
    {
        try
        {
            Auto("before-restore", file);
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
