using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;

namespace TownOfHostL.Modules.Recording;

internal sealed unsafe class MediaWriter
{
    const long MaxQueued = 400L * 1024 * 1024;
    const int Ring = 3;

    struct Item
    {
        public int Kind;
        public byte[] Data;
        public int Length;
        public long Time, Dur;
    }

    sealed class Seg
    {
        public string Path;
        public long Start, End;
        public int Use;
    }

    readonly string path, dir;
    readonly int w, h, fps, videoBitrate, rate, channels;
    readonly long segLen, keep;
    readonly object m = new();
    readonly Queue<Item> q = new();
    long bytes;
    bool stop;
    volatile int state;
    public int Frames, Dropped;
    public int Error;
    readonly Thread th;
    readonly long t0 = Stopwatch.GetTimestamp();
    long audioBase = -1, audioFrames;

    IntPtr src;
    readonly IntPtr[] stage = new IntPtr[Ring];
    readonly bool[] pending = new bool[Ring];
    readonly long[] stageTime = new long[Ring];
    int head;
    bool swap, flip;
    long nextFrame, lastStage = -1;
    readonly long frameDur;

    readonly object segM = new();
    readonly List<Seg> segs = new();
    static int writerCount;
    readonly int writerNo = Interlocked.Increment(ref writerCount);
    int segNo;
    bool clipWant, markWant;
    string clipPath;
    long clipLen;
    long mark = -1;
    volatile int clipState;
    Thread clipTh;

    public bool Segmented => segLen > 0;
    public int State => state;
    public bool Finished => !th.IsAlive;
    public int CloseResult { get; private set; } = unchecked((int)0x80004005);
    public long QueuedBytes { get { lock (m) return bytes; } }

    MediaWriter(string path, string dir, int segSec, int keepSec, int w, int h, int fps, int videoBitrate, int rate, int channels)
    {
        this.path = path;
        this.dir = dir;
        this.w = w;
        this.h = h;
        this.fps = fps;
        this.videoBitrate = videoBitrate;
        this.rate = rate;
        this.channels = channels;
        frameDur = 10000000L / fps;
        if (dir != null)
        {
            segLen = (segSec > 0 ? segSec : 8) * 10000000L;
            keep = (keepSec > 0 ? keepSec : 60) * 10000000L;
        }
        th = new Thread(Worker) { IsBackground = true, Name = "TOHL Recorder" };
        th.Start();
    }

    public static MediaWriter Start(string path, int w, int h, int fps, int bitrate, int rate, int channels)
        => Valid(w, h, fps, rate, channels) ? new MediaWriter(path, null, 0, 0, w, h, fps, bitrate, rate, channels) : null;

    public static MediaWriter StartBuffer(string dir, int segSec, int keepSec, int w, int h, int fps, int bitrate, int rate, int channels)
        => Valid(w, h, fps, rate, channels) ? new MediaWriter(null, dir, segSec, keepSec, w, h, fps, bitrate, rate, channels) : null;

    static bool Valid(int w, int h, int fps, int rate, int channels)
        => w > 0 && h > 0 && fps > 0 && (rate == 44100 || rate == 48000) && channels is 1 or 2;

    long Now100ns() => (long)((Stopwatch.GetTimestamp() - t0) * 1e7 / Stopwatch.Frequency);

    void Push(Item it, bool video)
    {
        lock (m)
        {
            if (stop) return;
            if (video && bytes + it.Length > MaxQueued)
            {
                Dropped++;
                return;
            }
            bytes += it.Length;
            q.Enqueue(it);
            Monitor.Pulse(m);
        }
    }

    static readonly object RenderLock = new();
    static MediaWriter active;

    public void SetTexture(IntPtr tex, bool flipRows)
    {
        lock (RenderLock)
        {
            if (src != tex) ReleaseStages();
            src = tex;
            flip = flipRows;
            active = this;
        }
    }

    public static IntPtr RenderEventPtr => (IntPtr)(delegate* unmanaged<int, void>)&RenderEvent;

    [UnmanagedCallersOnly]
    static void RenderEvent(int id)
    {
        try
        {
            lock (RenderLock)
            {
                var r = active;
                if (r == null || r.src == IntPtr.Zero || r.state < 0) return;
                r.Capture();
            }
        }
        catch { }
    }

    void ReleaseStages()
    {
        for (int i = 0; i < Ring; i++)
        {
            Com.Release(stage[i]);
            stage[i] = IntPtr.Zero;
            pending[i] = false;
        }
    }

    void Capture()
    {
        IntPtr dev = D3D.GetDevice(src);
        if (dev == IntPtr.Zero) return;
        IntPtr ctx = D3D.GetImmediateContext(dev);
        try
        {
            if (ctx == IntPtr.Zero) return;
            if (stage[0] == IntPtr.Zero)
            {
                var d = D3D.GetDesc(src);
                if ((int)d.Width != w || (int)d.Height != h) return;
                swap = d.Format is 27 or 28 or 29;
                d.Usage = 3;
                d.BindFlags = 0;
                d.CPUAccessFlags = 0x20000;
                d.MiscFlags = 0;
                d.MipLevels = 1;
                d.ArraySize = 1;
                d.SampleCount = 1;
                d.SampleQuality = 0;
                for (int i = 0; i < Ring; i++)
                {
                    if (D3D.CreateTexture2D(dev, ref d, out stage[i]) < 0)
                    {
                        ReleaseStages();
                        state = -1;
                        return;
                    }
                }
            }
            Drain(ctx, false);
            long now = Now100ns();
            if (now >= nextFrame)
            {
                nextFrame += frameDur;
                if (nextFrame < now) nextFrame = now + frameDur;
                int i = head;
                if (pending[i]) Drain(ctx, true);
                if (!pending[i])
                {
                    D3D.CopyResource(ctx, stage[i], src);
                    pending[i] = true;
                    long t = now / frameDur * frameDur;
                    if (t <= lastStage) t = lastStage + frameDur;
                    stageTime[i] = lastStage = t;
                    head = (head + 1) % Ring;
                }
                else Dropped++;
            }
        }
        finally
        {
            Com.Release(ctx);
            Com.Release(dev);
        }
    }

    void Drain(IntPtr ctx, bool wait)
    {
        for (int k = 0; k < Ring; k++)
        {
            int i = (head + k) % Ring;
            if (!pending[i]) continue;
            int hr = D3D.Map(ctx, stage[i], wait, out var mapped);
            if (hr == unchecked((int)0x887A000A)) return;
            pending[i] = false;
            if (hr < 0) continue;
            int row = w * 4;
            var data = System.Buffers.ArrayPool<byte>.Shared.Rent(row * h);
            byte* s0 = (byte*)mapped.pData;
            fixed (byte* d0 = data)
            {
                for (int y = 0; y < h; y++)
                {
                    byte* s = s0 + (long)mapped.RowPitch * (flip ? h - 1 - y : y);
                    byte* d = d0 + (long)row * y;
                    if (!swap) Buffer.MemoryCopy(s, d, row, row);
                    else
                        for (int x = 0; x < w; x++)
                        {
                            d[x * 4] = s[x * 4 + 2];
                            d[x * 4 + 1] = s[x * 4 + 1];
                            d[x * 4 + 2] = s[x * 4];
                            d[x * 4 + 3] = 255;
                        }
                }
            }
            D3D.Unmap(ctx, stage[i]);
            Interlocked.Increment(ref Frames);
            Push(new Item { Kind = 0, Data = data, Length = row * h, Time = stageTime[i], Dur = frameDur }, true);
        }
    }

    public void Audio(short* pcm, int frames)
    {
        if (frames <= 0 || state < 0) return;
        if (audioBase < 0) audioBase = Now100ns();
        long done = audioFrames;
        audioFrames += frames;
        int len = frames * channels * 2;
        var data = System.Buffers.ArrayPool<byte>.Shared.Rent(len);
        Marshal.Copy((IntPtr)pcm, data, 0, len);
        Push(new Item { Kind = 1, Data = data, Length = len, Time = audioBase + done * 10000000L / rate, Dur = (long)frames * 10000000L / rate }, false);
    }

    public void MarkStart()
    {
        if (!Segmented) return;
        lock (m) markWant = true;
    }

    public int Clip(string outPath, int seconds = 0)
    {
        if (!Segmented || state < 0) return -1;
        if (clipState == 1) return 1;
        lock (m)
        {
            if (clipWant) return 1;
            clipState = 1;
            clipWant = true;
            clipPath = outPath;
            clipLen = seconds > 0 ? seconds * 10000000L : 0;
        }
        return 0;
    }

    public int ClipState()
    {
        int s = clipState;
        if (s == 2 || s < 0) Interlocked.CompareExchange(ref clipState, 0, s);
        return s;
    }

    public int Stop(bool wait)
    {
        lock (RenderLock)
        {
            if (active == this) active = null;
            ReleaseStages();
            src = IntPtr.Zero;
        }
        lock (m)
        {
            stop = true;
            Monitor.Pulse(m);
        }
        if (!wait) return 0;
        th.Join();
        return state == 2 && Error >= 0 ? 0 : Error;
    }

    void Worker()
    {
        bool com = Mf.CoInitializeEx(IntPtr.Zero, 0) >= 0;
        bool mf = Mf.MFStartup(0x20070, 0) >= 0;
        IntPtr writer = IntPtr.Zero;
        int vs = 0, aus = 0;
        bool seg = Segmented;
        long segStart = 0, lastTime = 0, lastVideo = -1;
        int writeFails = 0;
        string segPath = null;

        bool Open(long start)
        {
            segPath = seg ? Path.Combine(dir, $"seg_{writerNo}_{segNo++}.mp4") : path;
            int hr = mf ? Setup(segPath, out writer, out vs, out aus) : -1;
            if (hr < 0)
            {
                writer = IntPtr.Zero;
                if (Error >= 0) Error = hr;
                state = -1;
                return false;
            }
            segStart = start;
            return true;
        }
        void Close(long end)
        {
            if (writer == IntPtr.Zero) return;
            int fhr = SinkWriter.Finalize(writer);
            if (fhr < 0 && Error >= 0) Error = fhr;
            CloseResult = fhr;
            Com.Release(writer);
            writer = IntPtr.Zero;
            if (!seg) return;
            if (fhr >= 0)
                lock (segM) segs.Add(new Seg { Path = segPath, Start = segStart, End = end });
            else TryDelete(segPath);
            Prune();
        }

        try
        {
            if (!seg) Open(0);
            if (state == 0) state = mf ? 1 : -1;
            while (true)
            {
                Item it;
                bool cut = false, newMark = false;
                string cp = null;
                long cl = 0;
                lock (m)
                {
                    while (!stop && q.Count == 0) Monitor.Wait(m);
                    if (q.Count == 0) break;
                    it = q.Dequeue();
                    bytes -= it.Length;
                    if (it.Kind == 0 && clipWant)
                    {
                        clipWant = false;
                        cut = true;
                        cp = clipPath;
                        cl = clipLen;
                    }
                    if (it.Kind == 0 && markWant)
                    {
                        markWant = false;
                        newMark = true;
                    }
                }
                try
                {
                    if (state < 0) continue;
                    if (seg && it.Kind == 0 && (cut || newMark || writer == IntPtr.Zero || it.Time - segStart >= segLen))
                    {
                        Close(it.Time);
                        if (cut) StartClip(it.Time, cl, cp);
                        if (newMark)
                        {
                            mark = it.Time;
                            Prune();
                        }
                        if (!Open(it.Time)) continue;
                        lastVideo = -1;
                    }
                    if (writer == IntPtr.Zero) continue;
                    long t = it.Time - segStart;
                    if (t < 0) continue;
                    if (it.Kind == 0)
                    {
                        if (t <= lastVideo) continue;
                        lastVideo = t;
                    }
                    int whr = Write(writer, it.Kind == 0 ? vs : aus, it.Data, it.Length, t, it.Dur);
                    if (whr < 0 && Error >= 0) Error = whr;
                    writeFails = whr < 0 ? writeFails + 1 : 0;
                    if (writeFails >= 60) state = -1;
                    lastTime = it.Time + it.Dur;
                }
                finally
                {
                    System.Buffers.ArrayPool<byte>.Shared.Return(it.Data);
                }
            }
            Close(lastTime);
            bool lateClip;
            lock (m)
            {
                lateClip = clipWant;
                clipWant = false;
            }
            if (lateClip) StartClip(lastTime, clipLen, clipPath);
            if (state == 1) state = 2;
            clipTh?.Join();
            if (seg)
            {
                lock (segM)
                {
                    foreach (var s in segs) TryDelete(s.Path);
                    segs.Clear();
                }
            }
        }
        catch (Exception ex)
        {
            Logger.Error($"worker: {ex}", "Recorder");
            state = -1;
        }
        finally
        {
            if (mf) Mf.MFShutdown();
            if (com) Mf.CoUninitialize();
        }
    }

    void StartClip(long now, long len, string outPath)
    {
        var list = new List<(string, long)>();
        long from = len > 0 ? now - len : mark >= 0 ? mark : long.MinValue;
        lock (segM)
        {
            foreach (var s in segs)
                if (s.End > from)
                {
                    s.Use++;
                    list.Add((s.Path, s.Start));
                }
        }
        clipTh?.Join();
        if (list.Count == 0)
        {
            clipState = unchecked((int)0x80004005);
            return;
        }
        clipTh = new Thread(() => ClipWorker(list, outPath)) { IsBackground = true, Name = "TOHL Replay" };
        clipTh.Start();
    }

    void ClipWorker(List<(string Path, long Start)> list, string outPath)
    {
        bool com = Mf.CoInitializeEx(IntPtr.Zero, 0) >= 0;
        bool mf = Mf.MFStartup(0x20070, 0) >= 0;
        int hr;
        try { hr = mf ? Remux(list, outPath) : -1; }
        catch (Exception ex) { Logger.Error($"remux: {ex}", "Recorder"); hr = -1; }
        if (hr < 0) TryDelete(outPath);
        if (mf) Mf.MFShutdown();
        if (com) Mf.CoUninitialize();
        lock (segM)
        {
            foreach (var s in segs)
                foreach (var p in list)
                    if (s.Path == p.Path && s.Use > 0) s.Use--;
        }
        clipState = hr >= 0 ? 2 : (hr < 0 ? hr : -1);
    }

    void Prune()
    {
        lock (segM)
        {
            while (segs.Count > 0 && mark >= 0 && segs[0].End <= mark && segs[0].Use == 0)
            {
                TryDelete(segs[0].Path);
                segs.RemoveAt(0);
            }
            while (segs.Count > 1 && segs[^1].End - segs[1].Start >= keep && segs[0].Use == 0)
            {
                TryDelete(segs[0].Path);
                segs.RemoveAt(0);
            }
        }
    }

    static void TryDelete(string p)
    {
        try { if (p != null) File.Delete(p); } catch { }
    }

    int Setup(string file, out IntPtr writer, out int vs, out int aus)
    {
        writer = IntPtr.Zero;
        vs = aus = 0;
        int hr = Mf.MFCreateAttributes(out var attr, 2);
        if (hr < 0) return hr;
        Attr.SetUInt32(attr, Guids.ReadWriteEnableHardwareTransforms, 1);
        Attr.SetUInt32(attr, Guids.SinkWriterDisableThrottling, 1);
        hr = Mf.MFCreateSinkWriterFromURL(file, IntPtr.Zero, attr, out var wr);
        Com.Release(attr);
        if (hr < 0) return hr;
        IntPtr t = IntPtr.Zero;
        try
        {
            hr = Mf.MFCreateMediaType(out t);
            if (hr >= 0) hr = Attr.SetGuid(t, Guids.MajorType, Guids.Video);
            if (hr >= 0) hr = Attr.SetGuid(t, Guids.SubType, Guids.H264);
            if (hr >= 0) hr = Attr.SetUInt32(t, Guids.AvgBitrate, (uint)videoBitrate);
            if (hr >= 0) hr = Attr.SetUInt32(t, Guids.InterlaceMode, 2);
            if (hr >= 0) hr = Attr.SetUInt32(t, Guids.Mpeg2Profile, 100);
            if (hr >= 0) hr = Attr.SetUInt64(t, Guids.FrameSize, ((ulong)(uint)w << 32) | (uint)h);
            if (hr >= 0) hr = Attr.SetUInt64(t, Guids.FrameRate, ((ulong)(uint)fps << 32) | 1);
            if (hr >= 0) hr = Attr.SetUInt64(t, Guids.PixelAspectRatio, (1UL << 32) | 1);
            if (hr >= 0) hr = SinkWriter.AddStream(wr, t, out vs);
            Com.Release(t);
            t = IntPtr.Zero;
            if (hr >= 0) hr = Mf.MFCreateMediaType(out t);
            if (hr >= 0) hr = Attr.SetGuid(t, Guids.MajorType, Guids.Video);
            if (hr >= 0) hr = Attr.SetGuid(t, Guids.SubType, Guids.Rgb32);
            if (hr >= 0) hr = Attr.SetUInt32(t, Guids.InterlaceMode, 2);
            if (hr >= 0) hr = Attr.SetUInt32(t, Guids.DefaultStride, (uint)(w * 4));
            if (hr >= 0) hr = Attr.SetUInt64(t, Guids.FrameSize, ((ulong)(uint)w << 32) | (uint)h);
            if (hr >= 0) hr = Attr.SetUInt64(t, Guids.FrameRate, ((ulong)(uint)fps << 32) | 1);
            if (hr >= 0) hr = Attr.SetUInt64(t, Guids.PixelAspectRatio, (1UL << 32) | 1);
            if (hr >= 0) hr = SinkWriter.SetInputMediaType(wr, vs, t);
            Com.Release(t);
            t = IntPtr.Zero;

            if (hr >= 0) hr = Mf.MFCreateMediaType(out t);
            if (hr >= 0) hr = Attr.SetGuid(t, Guids.MajorType, Guids.Audio);
            if (hr >= 0) hr = Attr.SetGuid(t, Guids.SubType, Guids.Aac);
            if (hr >= 0) hr = Attr.SetUInt32(t, Guids.AudioBitsPerSample, 16);
            if (hr >= 0) hr = Attr.SetUInt32(t, Guids.AudioSamplesPerSecond, (uint)rate);
            if (hr >= 0) hr = Attr.SetUInt32(t, Guids.AudioNumChannels, (uint)channels);
            if (hr >= 0) hr = Attr.SetUInt32(t, Guids.AudioAvgBytesPerSecond, 24000);
            if (hr >= 0) hr = SinkWriter.AddStream(wr, t, out aus);
            Com.Release(t);
            t = IntPtr.Zero;
            if (hr >= 0) hr = Mf.MFCreateMediaType(out t);
            if (hr >= 0) hr = Attr.SetGuid(t, Guids.MajorType, Guids.Audio);
            if (hr >= 0) hr = Attr.SetGuid(t, Guids.SubType, Guids.Pcm);
            if (hr >= 0) hr = Attr.SetUInt32(t, Guids.AudioBitsPerSample, 16);
            if (hr >= 0) hr = Attr.SetUInt32(t, Guids.AudioSamplesPerSecond, (uint)rate);
            if (hr >= 0) hr = Attr.SetUInt32(t, Guids.AudioNumChannels, (uint)channels);
            if (hr >= 0) hr = Attr.SetUInt32(t, Guids.AudioBlockAlignment, (uint)(channels * 2));
            if (hr >= 0) hr = Attr.SetUInt32(t, Guids.AudioAvgBytesPerSecond, (uint)(rate * channels * 2));
            if (hr >= 0) hr = SinkWriter.SetInputMediaType(wr, aus, t);
            Com.Release(t);
            t = IntPtr.Zero;

            if (hr >= 0) hr = SinkWriter.BeginWriting(wr);
        }
        finally { Com.Release(t); }
        if (hr < 0)
        {
            Com.Release(wr);
            return hr;
        }
        writer = wr;
        return 0;
    }

    static int Write(IntPtr writer, int stream, byte[] data, int len, long time, long dur)
    {
        IntPtr buf = IntPtr.Zero, s = IntPtr.Zero;
        try
        {
            int hr = Mf.MFCreateMemoryBuffer((uint)len, out buf);
            if (hr < 0) return hr;
            hr = Buf.Lock(buf, out byte* p);
            if (hr < 0) return hr;
            Marshal.Copy(data, 0, (IntPtr)p, len);
            Buf.Unlock(buf);
            hr = Buf.SetCurrentLength(buf, (uint)len);
            if (hr >= 0) hr = Mf.MFCreateSample(out s);
            if (hr >= 0) hr = Sample.AddBuffer(s, buf);
            if (hr >= 0) hr = Sample.SetSampleTime(s, time);
            if (hr >= 0) hr = Sample.SetSampleDuration(s, dur);
            if (hr >= 0) hr = SinkWriter.WriteSample(writer, stream, s);
            return hr;
        }
        finally
        {
            Com.Release(s);
            Com.Release(buf);
        }
    }

    static int Remux(List<(string Path, long Start)> list, string outPath)
    {
        int hr = Mf.MFCreateAttributes(out var attr, 1);
        if (hr < 0) return hr;
        Attr.SetUInt32(attr, Guids.SinkWriterDisableThrottling, 1);
        hr = Mf.MFCreateSinkWriterFromURL(outPath, IntPtr.Zero, attr, out var w);
        Com.Release(attr);
        if (hr < 0) return hr;
        int outV = -1, outA = -1, written = 0;
        bool begun = false;
        long baseTime = list[0].Start;
        try
        {
            foreach (var (file, start) in list)
            {
                if (Mf.MFCreateSourceReaderFromURL(file, IntPtr.Zero, out var rd) < 0) continue;
                try
                {
                    var map = new int[8];
                    int streams = 0;
                    for (int i = 0; i < 8; i++)
                    {
                        map[i] = -1;
                        if (Reader.GetNativeMediaType(rd, i, out var t) < 0) break;
                        streams++;
                        Guid major = Guid.Empty;
                        MediaType.GetMajorType(t, out major);
                        Reader.SetStreamSelection(rd, i, true);
                        bool video = major == Guids.Video, audio = major == Guids.Audio;
                        if (!begun && (video && outV < 0 || audio && outA < 0) && SinkWriter.AddStream(w, t, out int o) >= 0)
                        {
                            if (video) outV = o;
                            else outA = o;
                        }
                        map[i] = video ? outV : audio ? outA : -1;
                        Com.Release(t);
                    }
                    if (!begun)
                    {
                        hr = SinkWriter.BeginWriting(w);
                        if (hr < 0) break;
                        begun = true;
                    }
                    long off = start - baseTime;
                    int ended = 0;
                    while (ended < streams)
                    {
                        if (Reader.ReadSample(rd, out int si, out int flags, out long ts, out var smp) < 0) break;
                        if (smp != IntPtr.Zero)
                        {
                            try
                            {
                                if (si >= 0 && si < 8 && map[si] >= 0 && Rewrap(smp, ts + off, off, out var n) >= 0)
                                {
                                    if (SinkWriter.WriteSample(w, map[si], n) >= 0) written++;
                                    Com.Release(n);
                                }
                            }
                            finally { Com.Release(smp); }
                        }
                        if ((flags & 2) != 0) ended++;
                        if ((flags & 1) != 0) break;
                    }
                }
                finally { Com.Release(rd); }
            }
            if (begun)
            {
                int fhr = SinkWriter.Finalize(w);
                if (hr >= 0) hr = fhr;
            }
        }
        finally { Com.Release(w); }
        if (hr >= 0 && written == 0) hr = unchecked((int)0x80004005);
        return hr;
    }

    static int Rewrap(IntPtr smp, long time, long off, out IntPtr n)
    {
        n = IntPtr.Zero;
        int hr = Mf.MFCreateSample(out var s);
        if (hr < 0) return hr;
        IntPtr b = IntPtr.Zero;
        try
        {
            hr = Sample.ConvertToContiguousBuffer(smp, out b);
            if (hr >= 0) hr = Sample.AddBuffer(s, b);
            if (hr >= 0) hr = Sample.SetSampleTime(s, time);
            if (hr >= 0 && Sample.GetSampleDuration(smp, out long d) >= 0) Sample.SetSampleDuration(s, d);
            if (hr >= 0 && Attr.GetUInt32(smp, Guids.CleanPoint, out uint c) >= 0) Attr.SetUInt32(s, Guids.CleanPoint, c);
            if (hr >= 0 && Attr.GetUInt64(smp, Guids.DecodeTimestamp, out ulong dt) >= 0) Attr.SetUInt64(s, Guids.DecodeTimestamp, (ulong)((long)dt + off));
        }
        finally { Com.Release(b); }
        if (hr < 0)
        {
            Com.Release(s);
            return hr;
        }
        n = s;
        return 0;
    }
}
