using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using BepInEx.Logging;

namespace TownOfHostL.Modules;

/// <summary>
/// 起動ごとのログファイル (Logs/Sessions/&lt;日時&gt;_p&lt;pid&gt;.log)。
/// BepInEx の LogOutput.log は起動のたびに上書きされ、書き出しも数秒まとめて行うので、落ちた・強制終了した・番犬が起動し直した時の記録が残らない。
/// ここでは BepInEx の listener として全部のログ (TOHL・BepInEx・Harmony・ほかのプラグイン・Unity の警告とエラー) を受け、
/// 裏のスレッドで FlushIntervalMs ごとに OS まで書き出す。Warning 以上はすぐに書き出すので、プロセスが落ちても末尾が残る。
/// 日数や本数では消さない。合計が KeepBytes を超えた時だけ、起動の後に裏で古い物から消す (出来事の無い起動を先に、出来事のあった起動は最後に)。
/// 試験で 1 日に何十回も起動しても、その日の朝のログが押し出されない。
/// Steam・Epic・ほかの置き場の Among Us が同じフォルダを使うので、別の起動が書いているファイルは消さない (開いたままのファイルは消せない)。
/// </summary>
public sealed class LogStore : ILogListener
{
    public const long KeepBytes = 300L * 1024 * 1024;
    const int FlushIntervalMs = 50;
    // 出来事のあった起動の印 (ログと同じ名前で拡張子だけ違う空のファイル)
    const string IncidentMarkExt = ".incident";

    public static string Folder { get; private set; }
    /// <summary>この起動のログファイル。作れなかった時は null。</summary>
    public static string CurrentPath { get; private set; }
    /// <summary>この起動より前の、いちばん新しいログファイル (落ちて起動し直した時の報告に付ける)。無ければ null。</summary>
    public static string PreviousPath
    {
        get
        {
            // 要る時 (報告を作る時) に 1 回だけ探す。起動の時に探すと、ファイルの多い時に起動が遅れる
            if (previousSearched) return previous;
            previousSearched = true;
            try
            {
                var me = Path.GetFileName(CurrentPath ?? "");
                // 同時に動いている別の起動が書いているファイルは「前の起動」ではないので飛ばす
                previous = new DirectoryInfo(Folder).EnumerateFiles("*.log")
                    .Where(f => !string.Equals(f.Name, me, StringComparison.OrdinalIgnoreCase) && f.CreationTimeUtc <= startedUtc)
                    .OrderByDescending(f => f.CreationTimeUtc).FirstOrDefault(f => !InUse(f.FullName))?.FullName;
            }
            catch { previous = null; }
            return previous;
        }
    }
    static string previous;
    static bool previousSearched;
    static DateTime startedUtc;

    static LogStore instance;
    static readonly UTF8Encoding Utf8 = new(false);

    readonly FileStream stream;
    readonly StreamWriter writer;
    readonly object queueLock = new();
    // 行は頭 (レベル・出どころ・時刻) と中身を分けて溜め、つなぐのは書き手のスレッドで行う (呼ぶ側の割り当てを増やさない)
    readonly record struct Line(string Head, string Body);
    List<Line> queue = new(256);
    List<Line> spare = new(256);
    // Warning 以上が来て、書き手をもう起こしてある (続けて来ても起こすのは 1 回)
    int urgent;
    readonly AutoResetEvent wake = new(false);
    readonly Thread thread;
    volatile bool closing;
    // 書き手のスレッドだけが触る
    long written;
    long foldsCheckedAt;
    // Flush(wait) の待ち合わせ
    long requested, completed;
    readonly object doneLock = new();

    public LogLevel LogLevelFilter => LogLevel.All;

    LogStore(FileStream fs)
    {
        stream = fs;
        writer = new StreamWriter(fs, Utf8, 1 << 16) { AutoFlush = false, NewLine = "\n" };
        thread = new Thread(Run) { IsBackground = true, Name = "TOHL LogStore" };
    }

    /// <summary>プラグインの読み込みの最初に呼ぶ。この起動のファイルを作り、それまでの LogOutput.log の中身を写してから受け始める。</summary>
    public static void Start(string rootFolder)
    {
        if (instance != null) return;
        var watch = System.Diagnostics.Stopwatch.StartNew();
        LogStore store = null;
        try
        {
            Folder = Directory.CreateDirectory(Path.Combine(rootFolder, "Sessions")).FullName;
            startedUtc = DateTime.UtcNow;
            var now = DateTime.Now;
            string stem = Path.Combine(Folder, $"{now:yyyy-MM-dd_HH.mm.ss}_p{Environment.ProcessId}");
            string path = stem + ".log";
            for (int n = 2; File.Exists(path); n++) path = $"{stem}-{n}.log";
            // 書いている間は他の起動から消されないよう、削除の共有は許さない (読むのは許す)
            var fs = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.Read);
            store = new LogStore(fs);
            store.WriteHeader(now);
            // 先に受け始めてから LogOutput.log を写す (写す間の行を落とさない。重なった数行は二重になる)
            BepInEx.Logging.Logger.Listeners.Add(store);
            store.CopyEarlierLines();
            CurrentPath = path;
            instance = store;
            store.thread.Start();
            store.Enqueue(new Line($"[Info   :      TOHL] [{Stamp()}] ", $"起動ごとのログ: {Path.GetFileName(path)} (準備 {watch.Elapsed.TotalMilliseconds:F1}ms)"));
            AppDomain.CurrentDomain.UnhandledException += (_, e) =>
            {
                try
                {
                    instance?.Enqueue(new Line($"[Fatal  :      TOHL] [{Stamp()}] ", $"処理されない例外{(e.IsTerminating ? " (終了する)" : "")}: {e.ExceptionObject}"));
                    Flush(true);
                }
                catch { }
            };
            ThreadPool.QueueUserWorkItem(_ => Cleanup());
        }
        catch (Exception ex)
        {
            // 繋いだまま書き手が動かないと、行が溜まり続ける
            if (store != null && instance == null)
            {
                try { BepInEx.Logging.Logger.Listeners.Remove(store); store.writer.Dispose(); } catch { }
            }
            CurrentPath = null;
            try { BepInEx.Logging.Logger.CreateLogSource("TOH_L.LogStore").LogWarning($"起動ごとのログを作れなかった: {ex.Message}"); } catch { }
        }
    }

    void WriteHeader(DateTime now)
    {
        var sb = new StringBuilder(512);
        sb.Append($"# TownOfHost_L v{Main.PluginVersion} ({ThisAssembly.Git.Branch}@{ThisAssembly.Git.Commit}{(ThisAssembly.Git.IsDirty ? "+dirty" : "")})\n");
        sb.Append($"# 起動 {now:yyyy-MM-dd HH:mm:ss zzz} / pid {Environment.ProcessId} / {Environment.OSVersion} / .NET {Environment.Version}\n");
        try { sb.Append($"# Among Us {UnityEngine.Application.version} / {BepInEx.Paths.GameRootPath}\n"); } catch { }
        writer.Write(sb.ToString());
    }

    /// <summary>この起動で、プラグインが読まれる前に BepInEx が書いた行 (前処理・読み込みの一覧など) を写す。</summary>
    void CopyEarlierLines()
    {
        try
        {
            var disk = BepInEx.Logging.Logger.Listeners.OfType<DiskLogListener>().FirstOrDefault();
            disk?.LogWriter?.Flush();
            string src = LogFile.BepInExPath;
            if (src == null || !File.Exists(src)) return;
            using var fs = new FileStream(src, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var sr = new StreamReader(fs, Encoding.UTF8);
            writer.Write("# ---- ここまでの LogOutput.log ----\n");
            writer.Write(sr.ReadToEnd());
            writer.Write("# ---- ここから受けた行 ----\n");
        }
        catch (Exception ex) { writer.Write($"# LogOutput.log を写せなかった: {ex.Message}\n"); }
    }

    // ---- 受ける (どのスレッドからも来る。Unity の物には触らない) ----

    const LogLevel Urgent = LogLevel.Fatal | LogLevel.Error | LogLevel.Warning;
    // LogOutput.log と同じレベル (Debug は Harmony の差し替えの一覧などで量が多い)
    const LogLevel Written = Urgent | LogLevel.Message | LogLevel.Info;

    public void LogEvent(object sender, LogEventArgs e)
    {
        if (closing) return;
        try
        {
            var source = e.Source;
            var level = e.Level;
            if ((level & Written) == 0) return;
            // Unity のログは量が多いので、警告とエラーだけ (LogOutput.log には元から入らない)
            if ((level & Urgent) == 0 && source is not ManualLogSource && source?.GetType().Name == "IL2CPPUnityLogSource") return;
            string head = HeadOf(level, source);
            string body = e.Data?.ToString() ?? "";
            // TOHL の Logger の行は中身に時刻とタグが付いている。それ以外の出どころの行には時刻を足す
            if (!ReferenceEquals(source, Main.Logger))
            {
                // 本編や他の部品が毎フレーム同じエラーを出し続けると、それだけでログが埋まる (TOHL の行は Logger.Exception がまとめる)
                if ((level & Urgent) != 0 && Fold(head, body)) return;
                head = $"{head}[{Stamp()}] ";
            }
            Enqueue(new Line(head, body));
            if ((level & (LogLevel.Error | LogLevel.Fatal)) != 0 && source?.GetType().Name != "IL2CPPUnityLogSource") Net.ClientErrorReport.Offer(body);
            if ((level & Urgent) != 0 && Interlocked.Exchange(ref urgent, 1) == 0) wake.Set();
        }
        catch { }
    }

    void Enqueue(Line line)
    {
        lock (queueLock) queue.Add(line);
    }

    // ---- 同じ行の繰り返しをまとめる ----
    // 同じ中身の行は、FoldWindowMs の間に FoldFree 回まではそのまま書き、それより後は数だけ覚えて、窓の終わりに 1 行で書く。
    // 2〜4 種類の行が交互に出続けることもあるので、直前の行とではなく、覚えている行の全部と比べる

    const int FoldFree = 5;
    const int FoldWindowMs = 60_000;
    const int MaxFoldKeys = 512;
    sealed class Repeat
    {
        public long Since;
        public int Seen, Skipped;
        public string Head, LastAt;
    }
    readonly Dictionary<string, Repeat> repeats = new();

    /// <summary>この行を書かずに数えるだけにするなら true</summary>
    bool Fold(string head, string body)
    {
        lock (repeats)
        {
            if (!repeats.TryGetValue(body, out var r))
            {
                if (repeats.Count >= MaxFoldKeys) WriteFoldsLocked(all: true);
                repeats[body] = new Repeat { Since = Environment.TickCount64, Seen = 1, Head = head };
                return false;
            }
            if (++r.Seen <= FoldFree) return false;
            r.Skipped++;
            // 続いているあいだの時刻は 1 行ごとには作らず、区切りの時だけ控える
            if (r.Skipped == 1 || r.Skipped % 50 == 0) r.LastAt = Stamp();
            return true;
        }
    }

    /// <summary>省いた回数を書く。all でなければ、窓の過ぎた物だけ。</summary>
    void WriteFolds(bool all)
    {
        lock (repeats) WriteFoldsLocked(all);
    }

    void WriteFoldsLocked(bool all)
    {
        if (repeats.Count == 0) return;
        long now = Environment.TickCount64;
        List<string> ended = null;
        foreach (var (body, r) in repeats)
        {
            if (!all && now - r.Since < FoldWindowMs) continue;
            (ended ??= new()).Add(body);
            if (r.Skipped == 0) continue;
            int cut = body.IndexOf('\n');
            string first = cut >= 0 ? body.Substring(0, cut).TrimEnd('\r') : body;
            // 例外は 1 行目がどれも同じ文のことがあるので、2 行目 (例外の種類) も添える
            if (cut >= 0)
            {
                int next = body.IndexOf('\n', cut + 1);
                first += " / " + (next >= 0 ? body.Substring(cut + 1, next - cut - 1) : body.Substring(cut + 1)).TrimEnd('\r');
            }
            Enqueue(new Line($"{r.Head}[{Stamp()}] ", $"(同じ行を {r.Skipped} 回省略・{(now - r.Since) / 1000} 秒間・最後は {r.LastAt} 頃) {first}"));
        }
        if (ended != null) foreach (var body in ended) repeats.Remove(body);
    }

    // 行の頭 "[Info   :     TOH_L] " は、レベルと出どころの組ごとに 1 回だけ作る
    readonly Dictionary<(LogLevel, ILogSource), string> heads = new();
    string HeadOf(LogLevel level, ILogSource source)
    {
        lock (heads)
        {
            if (!heads.TryGetValue((level, source), out var h))
                heads[(level, source)] = h = $"[{level,-7}:{source?.SourceName,10}] ";
            return h;
        }
    }

    public void Dispose() => Stop();

    // ---- 書く ----

    void Run()
    {
        while (true)
        {
            wake.WaitOne(FlushIntervalMs);
            Volatile.Write(ref urgent, 0);
            long want = Interlocked.Read(ref requested);
            bool last = closing;
            // 窓の過ぎた分だけ書く。待ち合わせのある Flush (報告やログの保存) と終了の時は、数えている途中の分も書く
            long tick = Environment.TickCount64;
            if (last || want > completed || tick - foldsCheckedAt > 5_000)
            {
                foldsCheckedAt = tick;
                try { WriteFolds(all: last || want > completed); } catch { }
            }
            WriteQueued();
            if (want > 0)
            {
                lock (doneLock)
                {
                    if (want > completed) completed = want;
                    Monitor.PulseAll(doneLock);
                }
            }
            if (last) break;
        }
    }

    void WriteQueued()
    {
        List<Line> batch;
        lock (queueLock)
        {
            if (queue.Count == 0) return;
            batch = queue;
            queue = spare;
        }
        try
        {
            foreach (var line in batch)
            {
                writer.Write(line.Head);
                writer.Write(line.Body);
                writer.Write('\n');
            }
            writer.Flush();
            // OS の手前までで足りる (プロセスが落ちても残る。電源が落ちた時までは見ない)
            stream.Flush(false);
            written = stream.Position;
        }
        catch { }
        batch.Clear();
        lock (queueLock) spare = batch;
    }

    /// <summary>溜まっている行を書き出す。wait なら書き終わるまで待つ (最大 1 秒)。</summary>
    public static void Flush(bool wait = false)
    {
        var s = instance;
        if (s == null) return;
        if (!wait || !s.thread.IsAlive || Thread.CurrentThread == s.thread) { s.wake.Set(); return; }
        long ticket = Interlocked.Increment(ref s.requested);
        s.wake.Set();
        lock (s.doneLock)
        {
            var until = DateTime.UtcNow.AddSeconds(1);
            while (s.completed < ticket)
            {
                var left = until - DateTime.UtcNow;
                if (left <= TimeSpan.Zero || !Monitor.Wait(s.doneLock, left)) break;
            }
        }
    }

    /// <summary>書き出し済みの長さ。Flush(true) の後なら、それまでの行が全部入った位置になる。</summary>
    public static long Position => instance?.written ?? 0;

    /// <summary>終了の時に呼ぶ。残りを書いて閉じる。</summary>
    public static void Stop()
    {
        var s = instance;
        if (s == null || s.closing) return;
        try
        {
            BepInEx.Logging.Logger.Listeners.Remove(s);
            s.closing = true;
            s.wake.Set();
            s.thread.Join(2000);
            s.writer.Dispose();
        }
        catch { }
    }

    // ---- 出来事の印と掃除 ----

    /// <summary>この起動に出来事があった印を付ける (掃除で長めに残す)。</summary>
    public static void MarkIncident()
    {
        try
        {
            if (CurrentPath == null) return;
            string mark = Path.ChangeExtension(CurrentPath, IncidentMarkExt);
            if (!File.Exists(mark)) File.WriteAllBytes(mark, Array.Empty<byte>());
        }
        catch { }
    }

    /// <summary>別の起動が書いている最中か (書き手は FileShare.Read で開くので、共有なしでは開けない)。</summary>
    static bool InUse(string path)
    {
        try
        {
            using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.None);
            return false;
        }
        catch (IOException) { return true; }
        catch { return false; }
    }

    static void Cleanup()
    {
        try
        {
            var dir = new DirectoryInfo(Folder);
            var files = dir.EnumerateFiles("*.log").ToList();
            long total = files.Sum(f => f.Length);
            if (total > KeepBytes)
            {
                // 古い物から。出来事の無い起動を先に消し、それでも超える時だけ出来事のあった起動を消す
                var order = files
                    .Where(f => !string.Equals(f.FullName, CurrentPath, StringComparison.OrdinalIgnoreCase))
                    .Select(f => (file: f, mark: Path.ChangeExtension(f.FullName, IncidentMarkExt)))
                    .OrderBy(x => File.Exists(x.mark))
                    .ThenBy(x => x.file.LastWriteTimeUtc)
                    .ToList();
                foreach (var (f, mark) in order)
                {
                    if (total <= KeepBytes) break;
                    // 別の起動が書いている最中のファイルは消せない。そのまま残す
                    if (InUse(f.FullName)) continue;
                    try
                    {
                        long len = f.Length;
                        f.Delete();
                        if (File.Exists(mark)) File.Delete(mark);
                        total -= len;
                    }
                    catch { }
                }
            }
            // ログの無くなった印
            foreach (var m in dir.EnumerateFiles("*" + IncidentMarkExt))
                if (!File.Exists(Path.ChangeExtension(m.FullName, ".log"))) try { m.Delete(); } catch { }
        }
        catch { }
    }

    // ---- 読む ----

    /// <summary>ファイルの offset から末尾までを読む (書いている途中のファイルも読める)。maxBytes を超える時は末尾の maxBytes だけ。</summary>
    public static string ReadFrom(string path, long offset = 0, long maxBytes = long.MaxValue)
    {
        using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        if (offset < 0 || offset > fs.Length) offset = 0;
        if (fs.Length - offset > maxBytes) offset = fs.Length - maxBytes;
        fs.Seek(offset, SeekOrigin.Begin);
        using var sr = new StreamReader(fs, Encoding.UTF8);
        return sr.ReadToEnd();
    }

    // ---- 時刻 ----

    [ThreadStatic] static char[] stampBuf;
    /// <summary>HH:mm:ss.fff (秒より細かい所まで並びを見るため)</summary>
    internal static string Stamp()
    {
        var now = DateTime.Now;
        var b = stampBuf ??= new char[12];
        Two(b, 0, now.Hour); b[2] = ':';
        Two(b, 3, now.Minute); b[5] = ':';
        Two(b, 6, now.Second); b[8] = '.';
        int ms = now.Millisecond;
        b[9] = (char)('0' + ms / 100); b[10] = (char)('0' + ms / 10 % 10); b[11] = (char)('0' + ms % 10);
        return new string(b);
        static void Two(char[] b, int i, int v) { b[i] = (char)('0' + v / 10); b[i + 1] = (char)('0' + v % 10); }
    }
}
