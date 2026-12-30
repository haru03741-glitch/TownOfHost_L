using System;
using System.Diagnostics;
using System.Threading;

namespace TownOfHostL.Modules.Recording;

internal enum SoundKind { Game, Mic, Pc }

internal sealed class SoundChoice
{
    public bool On;
    public float Volume = 1f;
    public string Device = "";
}

internal sealed unsafe class AudioMix
{
    const double LatencySec = 0.12, ResyncSec = 0.06;
    const int RingSec = 2;

    sealed class Source
    {
        public SoundKind Kind;
        public Wasapi.Capture Capture;
        public string Opened = "", Default = "";
        public long Write = -1, RetryAt, CheckAt;
        public float Peak;
        public int Error;
        public bool Tap, Whole;
    }

    readonly MediaWriter writer;
    readonly Func<SoundKind, SoundChoice> choice;
    readonly int rate;
    readonly float[] ring;
    readonly object m = new();
    readonly Source[] sources = { new() { Kind = SoundKind.Game }, new() { Kind = SoundKind.Mic }, new() { Kind = SoundKind.Pc } };
    readonly long t0 = Stopwatch.GetTimestamp();
    readonly Thread th;
    volatile bool stop;
    long read;
    float[] buf = new float[9600];
    readonly short[] pcm = new short[4096];

    public AudioMix(MediaWriter writer, int rate, Func<SoundKind, SoundChoice> choice)
    {
        this.writer = writer;
        this.rate = rate;
        this.choice = choice;
        ring = new float[rate * RingSec * 2];
        read = Now();
        th = new Thread(Run) { IsBackground = true, Name = "TOHL Sound" };
        th.Start();
    }

    public int Rate => rate;
    public bool GameInPc => sources[2] is { Whole: true, Capture: not null };
    public bool UsesTap => sources[0].Tap;
    public int ErrorOf(SoundKind k) => sources[(int)k].Error;
    public bool IsOpen(SoundKind k) => sources[(int)k].Capture != null || k == SoundKind.Game && sources[0].Tap;

    public float TakePeak(SoundKind k)
    {
        var s = sources[(int)k];
        float p = s.Peak;
        s.Peak = 0f;
        return p;
    }

    long Now() => writer != null ? writer.Now100ns() * rate / 10000000L : (Stopwatch.GetTimestamp() - t0) * rate / Stopwatch.Frequency;

    public void Stop()
    {
        stop = true;
        th.Join(2000);
    }

    void Run()
    {
        bool com = Mf.CoInitializeEx(IntPtr.Zero, 0) >= 0;
        try
        {
            while (!stop)
            {
                foreach (var s in sources) Step(s);
                Emit(Now() - (long)(rate * LatencySec));
                Thread.Sleep(10);
            }
            foreach (var s in sources) Step(s);
            Emit(Now());
        }
        catch (Exception e) { Logger.Error($"sound: {e}", "Recorder"); }
        finally
        {
            foreach (var s in sources) Close(s);
            if (com) Mf.CoUninitialize();
        }
    }

    static void Close(Source s)
    {
        s.Capture?.Dispose();
        s.Capture = null;
        s.Write = -1;
    }

    void Step(Source s)
    {
        var c = choice(s.Kind);
        long now = Environment.TickCount64;
        bool covered = s.Kind == SoundKind.Game && sources[(int)SoundKind.Pc] is { Whole: true, Capture: not null };
        if (!c.On || covered)
        {
            Close(s);
            s.Tap = false;
            s.Error = 0;
            s.RetryAt = 0;
            return;
        }
        string want = s.Kind == SoundKind.Mic ? c.Device ?? "" : "";
        if (s.Capture != null && s.Opened != want) Close(s);
        if (s.Capture == null)
        {
            if (now < s.RetryAt && s.Opened == want) return;
            s.Opened = want;
            s.RetryAt = now + 3000;
            s.CheckAt = now + 3000;
            s.Error = Open(s, want, out s.Capture);
            if (s.Kind == SoundKind.Game) s.Tap = s.Error < 0;
            if (s.Capture == null) return;
        }
        if (s.Kind == SoundKind.Mic && want.Length == 0 && now >= s.CheckAt)
        {
            s.CheckAt = now + 3000;
            string id = Wasapi.DefaultId(true);
            if (id != s.Default)
            {
                Close(s);
                s.RetryAt = 0;
                return;
            }
        }
        int hr = s.Capture.Read(ref buf, out int frames);
        if (frames > 0) fixed (float* p = buf) Feed(s, p, frames, 2, c.Volume);
        if (hr < 0)
        {
            s.Error = hr;
            Close(s);
        }
    }

    int Open(Source s, string device, out Wasapi.Capture capture)
    {
        if (s.Kind == SoundKind.Mic) s.Default = Wasapi.DefaultId(true);
        int hr = s.Kind == SoundKind.Mic ? Wasapi.OpenDevice(true, device, rate, out capture)
            : Wasapi.OpenApp(Environment.ProcessId, s.Kind == SoundKind.Game, rate, out capture);
        s.Whole = hr < 0 && s.Kind == SoundKind.Pc;
        if (s.Whole) hr = Wasapi.OpenDevice(false, "", rate, out capture);
        Logger.Info($"{s.Kind} hr=0x{hr:X8}", "Recorder");
        return hr;
    }

    public void Tap(float* data, int frames, int channels)
    {
        var s = sources[0];
        if (!s.Tap || stop) return;
        var c = choice(SoundKind.Game);
        if (c.On) Feed(s, data, frames, channels, c.Volume);
    }

    void Feed(Source s, float* data, int frames, int channels, float gain)
    {
        float peak = 0f;
        lock (m)
        {
            long expect = Now() - frames;
            if (s.Write < 0 || Math.Abs(s.Write - expect) > rate * ResyncSec) s.Write = expect;
            int size = ring.Length / 2;
            for (int i = 0; i < frames; i++)
            {
                float l = data[i * channels] * gain, r = (channels > 1 ? data[i * channels + 1] : data[i * channels]) * gain;
                float a = Math.Max(Math.Abs(l), Math.Abs(r));
                if (a > peak) peak = a;
                long at = s.Write + i;
                if (at < read || at >= read + size) continue;
                int k = (int)(at % size) * 2;
                ring[k] += l;
                ring[k + 1] += r;
            }
            s.Write += frames;
        }
        if (peak > s.Peak) s.Peak = peak;
    }

    static float Soft(float v)
    {
        float a = Math.Abs(v);
        if (a <= 0.8f) return v;
        return Math.Sign(v) * (0.8f + 0.2f * MathF.Tanh((a - 0.8f) / 0.2f));
    }

    void Emit(long until)
    {
        int size = ring.Length / 2;
        while (read < until)
        {
            int n = (int)Math.Min(until - read, pcm.Length / 2);
            long from = read;
            lock (m)
            {
                for (int i = 0; i < n; i++)
                {
                    int k = (int)((read + i) % size) * 2;
                    pcm[i * 2] = (short)(Soft(ring[k]) * 32767f);
                    pcm[i * 2 + 1] = (short)(Soft(ring[k + 1]) * 32767f);
                    ring[k] = ring[k + 1] = 0f;
                }
                read += n;
            }
            if (writer != null) fixed (short* p = pcm) writer.Audio(p, n, from);
        }
    }
}
