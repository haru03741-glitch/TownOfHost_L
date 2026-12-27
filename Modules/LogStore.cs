using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using BepInEx.Logging;

namespace TownOfHostL.Modules;

public sealed class LogStore : ILogListener
{
    public const long KeepBytes = 300L * 1024 * 1024;
    const int FlushIntervalMs = 50;
    const string IncidentMarkExt = ".incident";

    public static string Folder { get; private set; }
    public static string CurrentPath { get; private set; }
    public static string PreviousPath
    {
        get
        {
            if (previousSearched) return previous;
            previousSearched = true;
            try
            {
                var me = Path.GetFileName(CurrentPath ?? "");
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
    readonly record struct Line(string Head, string Body);
    List<Line> queue = new(256);
    List<Line> spare = new(256);
    int urgent;
    readonly AutoResetEvent wake = new(false);
    readonly Thread thread;
    volatile bool closing;
    long written;
    long foldsCheckedAt;
    long requested, completed;
    readonly object doneLock = new();

    public LogLevel LogLevelFilter => LogLevel.All;

    LogStore(FileStream fs)
    {
        stream = fs;
        writer = new StreamWriter(fs, Utf8, 1 << 16) { AutoFlush = false, NewLine = "\n" };
        thread = new Thread(Run) { IsBackground = true, Name = "TOHL LogStore" };
    }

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
            var fs = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.Read);
            store = new LogStore(fs);
            store.WriteHeader(now);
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

    const LogLevel Urgent = LogLevel.Fatal | LogLevel.Error | LogLevel.Warning;
    const LogLevel Written = Urgent | LogLevel.Message | LogLevel.Info;

    public void LogEvent(object sender, LogEventArgs e)
    {
        if (closing) return;
        try
        {
            var source = e.Source;
            var level = e.Level;
            if ((level & Written) == 0) return;
            if ((level & Urgent) == 0 && source is not ManualLogSource && source?.GetType().Name == "IL2CPPUnityLogSource") return;
            string head = HeadOf(level, source);
            string body = e.Data?.ToString() ?? "";
            if (!ReferenceEquals(source, Main.Logger))
            {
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
            if (r.Skipped == 1 || r.Skipped % 50 == 0) r.LastAt = Stamp();
            return true;
        }
    }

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
            if (cut >= 0)
            {
                int next = body.IndexOf('\n', cut + 1);
                first += " / " + (next >= 0 ? body.Substring(cut + 1, next - cut - 1) : body.Substring(cut + 1)).TrimEnd('\r');
            }
            Enqueue(new Line($"{r.Head}[{Stamp()}] ", $"(同じ行を {r.Skipped} 回省略・{(now - r.Since) / 1000} 秒間・最後は {r.LastAt} 頃) {first}"));
        }
        if (ended != null) foreach (var body in ended) repeats.Remove(body);
    }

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

    void Run()
    {
        while (true)
        {
            wake.WaitOne(FlushIntervalMs);
            Volatile.Write(ref urgent, 0);
            long want = Interlocked.Read(ref requested);
            bool last = closing;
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
            stream.Flush(false);
            written = stream.Position;
        }
        catch { }
        batch.Clear();
        lock (queueLock) spare = batch;
    }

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

    public static long Position => instance?.written ?? 0;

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
                var order = files
                    .Where(f => !string.Equals(f.FullName, CurrentPath, StringComparison.OrdinalIgnoreCase))
                    .Select(f => (file: f, mark: Path.ChangeExtension(f.FullName, IncidentMarkExt)))
                    .OrderBy(x => File.Exists(x.mark))
                    .ThenBy(x => x.file.LastWriteTimeUtc)
                    .ToList();
                foreach (var (f, mark) in order)
                {
                    if (total <= KeepBytes) break;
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
            foreach (var m in dir.EnumerateFiles("*" + IncidentMarkExt))
                if (!File.Exists(Path.ChangeExtension(m.FullName, ".log"))) try { m.Delete(); } catch { }
        }
        catch { }
    }

    public static string ReadFrom(string path, long offset = 0, long maxBytes = long.MaxValue)
    {
        using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        if (offset < 0 || offset > fs.Length) offset = 0;
        if (fs.Length - offset > maxBytes) offset = fs.Length - maxBytes;
        fs.Seek(offset, SeekOrigin.Begin);
        using var sr = new StreamReader(fs, Encoding.UTF8);
        return sr.ReadToEnd();
    }

    [ThreadStatic] static char[] stampBuf;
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
