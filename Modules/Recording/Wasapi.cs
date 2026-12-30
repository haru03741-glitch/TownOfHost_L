using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Threading;

namespace TownOfHostL.Modules.Recording;

internal readonly record struct AudioDevice(string Id, string Name);

internal static unsafe class Wasapi
{
    public const int Loopback = 0x20000, AutoConvert = unchecked((int)0x80000000), GoodConvert = 0x08000000;
    public const int NoData = 0x08890001;

    static readonly Guid EnumeratorClass = new("BCDE0395-E52F-467C-8E3D-C4579291692E");
    static readonly Guid EnumeratorId = new("A95664D2-9614-4F35-A746-DE8DB63617E6");
    static readonly Guid ClientId = new("1CB9AD4C-DBFA-4c32-B178-C2F568A703B2");
    static readonly Guid CaptureId = new("C8ADBD64-E71E-48a0-A4DE-185C395CD317");
    static readonly Guid UnknownId = new("00000000-0000-0000-C000-000000000046");
    static readonly Guid AgileId = new("94ea2b94-e9cc-49e0-c0ff-ee64ca8f5b90");
    static readonly Guid HandlerId = new("41D949AB-9862-444A-80F6-C261334DA5EB");
    static readonly Guid NameKey = new("a45c254e-df1c-4efd-8020-67d146a850e0");

    [DllImport("ole32.dll")] static extern int CoCreateInstance(in Guid cls, IntPtr outer, uint ctx, in Guid iid, out IntPtr obj);
    [DllImport("ole32.dll")] static extern int PropVariantClear(PropVariant* v);
    [DllImport("mmdevapi.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    static extern int ActivateAudioInterfaceAsync(string path, in Guid iid, PropVariant* args, IntPtr handler, out IntPtr operation);

    [StructLayout(LayoutKind.Sequential)]
    struct PropVariant
    {
        public ushort Type, R1, R2, R3;
        public IntPtr A, B;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct PropKey
    {
        public Guid Id;
        public uint Pid;
    }

    [StructLayout(LayoutKind.Sequential, Pack = 1)]
    struct WaveFormat
    {
        public ushort Tag, Channels;
        public uint Rate, BytesPerSecond;
        public ushort Block, Bits, Extra;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct ProcessLoopback
    {
        public int Kind, Pid, Mode;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct Handler
    {
        public IntPtr* Table;
        public int Refs;
        public IntPtr Done;
    }

    public static bool CanSplitApps => Environment.OSVersion.Version.Build >= 19041;

    static int Enumerator(out IntPtr e) => CoCreateInstance(EnumeratorClass, IntPtr.Zero, 1, EnumeratorId, out e);

    static string IdOf(IntPtr device)
    {
        IntPtr s = IntPtr.Zero;
        if (((delegate* unmanaged<IntPtr, IntPtr*, int>)Com.V(device)[5])(device, &s) < 0 || s == IntPtr.Zero) return "";
        string id = Marshal.PtrToStringUni(s) ?? "";
        Marshal.FreeCoTaskMem(s);
        return id;
    }

    static string NameOf(IntPtr device)
    {
        IntPtr store = IntPtr.Zero;
        if (((delegate* unmanaged<IntPtr, uint, IntPtr*, int>)Com.V(device)[4])(device, 0, &store) < 0) return "";
        try
        {
            var key = new PropKey { Id = NameKey, Pid = 14 };
            PropVariant v = default;
            if (((delegate* unmanaged<IntPtr, PropKey*, PropVariant*, int>)Com.V(store)[5])(store, &key, &v) < 0) return "";
            string name = v.Type == 31 ? Marshal.PtrToStringUni(v.A) ?? "" : "";
            PropVariantClear(&v);
            return name;
        }
        finally { Com.Release(store); }
    }

    public static List<AudioDevice> Devices(bool mic)
    {
        var list = new List<AudioDevice>();
        if (Enumerator(out var e) < 0) return list;
        IntPtr all = IntPtr.Zero;
        try
        {
            if (((delegate* unmanaged<IntPtr, int, uint, IntPtr*, int>)Com.V(e)[3])(e, mic ? 1 : 0, 1, &all) < 0) return list;
            uint n = 0;
            ((delegate* unmanaged<IntPtr, uint*, int>)Com.V(all)[3])(all, &n);
            for (uint i = 0; i < n; i++)
            {
                IntPtr d = IntPtr.Zero;
                if (((delegate* unmanaged<IntPtr, uint, IntPtr*, int>)Com.V(all)[4])(all, i, &d) < 0) continue;
                list.Add(new AudioDevice(IdOf(d), NameOf(d)));
                Com.Release(d);
            }
        }
        finally
        {
            Com.Release(all);
            Com.Release(e);
        }
        return list;
    }

    static int Device(bool mic, string id, out IntPtr device)
    {
        device = IntPtr.Zero;
        int hr = Enumerator(out var e);
        if (hr < 0) return hr;
        IntPtr d = IntPtr.Zero;
        try
        {
            if (!string.IsNullOrEmpty(id))
                fixed (char* p = id) hr = ((delegate* unmanaged<IntPtr, char*, IntPtr*, int>)Com.V(e)[5])(e, p, &d);
            else hr = ((delegate* unmanaged<IntPtr, int, int, IntPtr*, int>)Com.V(e)[4])(e, mic ? 1 : 0, 0, &d);
        }
        finally { Com.Release(e); }
        device = d;
        return hr;
    }

    public static string DefaultId(bool mic)
    {
        if (Device(mic, "", out var d) < 0) return "";
        string id = IdOf(d);
        Com.Release(d);
        return id;
    }

    public static int OpenDevice(bool mic, string id, int rate, out Capture capture)
    {
        capture = null;
        int hr = Device(mic, id, out var d);
        if (hr < 0) return hr;
        IntPtr client = IntPtr.Zero;
        Guid iid = ClientId;
        hr = ((delegate* unmanaged<IntPtr, Guid*, uint, IntPtr, IntPtr*, int>)Com.V(d)[3])(d, &iid, 23, IntPtr.Zero, &client);
        Com.Release(d);
        return hr < 0 ? hr : Begin(client, (mic ? 0 : Loopback) | AutoConvert | GoodConvert, rate, out capture);
    }

    public static int OpenApp(int pid, bool only, int rate, out Capture capture)
    {
        capture = null;
        if (!CanSplitApps) return unchecked((int)0x80004001);
        var done = new ManualResetEvent(false);
        var h = (Handler*)NativeMemory.AllocZeroed((nuint)sizeof(Handler));
        h->Table = HandlerTable();
        h->Refs = 1;
        h->Done = GCHandle.ToIntPtr(GCHandle.Alloc(done));
        IntPtr op = IntPtr.Zero;
        try
        {
            var args = new ProcessLoopback { Kind = 1, Pid = pid, Mode = only ? 0 : 1 };
            var v = new PropVariant { Type = 65, A = (IntPtr)sizeof(ProcessLoopback), B = (IntPtr)(&args) };
            int hr = ActivateAudioInterfaceAsync("VAD\\Process_Loopback", ClientId, &v, (IntPtr)h, out op);
            if (hr < 0) return hr;
            if (!done.WaitOne(3000)) return unchecked((int)0x800705B4);
            int res = 0;
            IntPtr client = IntPtr.Zero;
            hr = ((delegate* unmanaged<IntPtr, int*, IntPtr*, int>)Com.V(op)[3])(op, &res, &client);
            if (hr < 0 || res < 0 || client == IntPtr.Zero) return hr < 0 ? hr : res < 0 ? res : unchecked((int)0x80004005);
            return Begin(client, Loopback | AutoConvert | GoodConvert, rate, out capture);
        }
        finally
        {
            Com.Release(op);
            HandlerRelease((IntPtr)h);
        }
    }

    static int Begin(IntPtr client, int flags, int rate, out Capture capture)
    {
        capture = null;
        var f = new WaveFormat { Tag = 3, Channels = 2, Rate = (uint)rate, BytesPerSecond = (uint)rate * 8, Block = 8, Bits = 32 };
        int hr = ((delegate* unmanaged<IntPtr, int, uint, long, long, WaveFormat*, IntPtr, int>)Com.V(client)[3])(client, 0, (uint)flags, 5000000, 0, &f, IntPtr.Zero);
        IntPtr reader = IntPtr.Zero;
        if (hr >= 0)
        {
            Guid iid = CaptureId;
            hr = ((delegate* unmanaged<IntPtr, Guid*, IntPtr*, int>)Com.V(client)[14])(client, &iid, &reader);
        }
        if (hr >= 0) hr = ((delegate* unmanaged<IntPtr, int>)Com.V(client)[10])(client);
        if (hr < 0)
        {
            Com.Release(reader);
            Com.Release(client);
            return hr;
        }
        capture = new Capture(client, reader);
        return 0;
    }

    static IntPtr* table;

    static IntPtr* HandlerTable()
    {
        if (table != null) return table;
        var t = (IntPtr*)NativeMemory.Alloc((nuint)(sizeof(IntPtr) * 4));
        t[0] = (IntPtr)(delegate* unmanaged<IntPtr, Guid*, IntPtr*, int>)&HandlerQuery;
        t[1] = (IntPtr)(delegate* unmanaged<IntPtr, uint>)&HandlerAddRef;
        t[2] = (IntPtr)(delegate* unmanaged<IntPtr, uint>)&HandlerReleaseNative;
        t[3] = (IntPtr)(delegate* unmanaged<IntPtr, IntPtr, int>)&HandlerDone;
        return table = t;
    }

    [UnmanagedCallersOnly]
    static int HandlerQuery(IntPtr self, Guid* iid, IntPtr* result)
    {
        if (*iid != UnknownId && *iid != AgileId && *iid != HandlerId)
        {
            *result = IntPtr.Zero;
            return unchecked((int)0x80004002);
        }
        *result = self;
        Interlocked.Increment(ref ((Handler*)self)->Refs);
        return 0;
    }

    [UnmanagedCallersOnly]
    static uint HandlerAddRef(IntPtr self) => (uint)Interlocked.Increment(ref ((Handler*)self)->Refs);

    [UnmanagedCallersOnly]
    static uint HandlerReleaseNative(IntPtr self) => HandlerRelease(self);

    static uint HandlerRelease(IntPtr self)
    {
        var h = (Handler*)self;
        int left = Interlocked.Decrement(ref h->Refs);
        if (left > 0) return (uint)left;
        GCHandle.FromIntPtr(h->Done).Free();
        NativeMemory.Free(h);
        return 0;
    }

    [UnmanagedCallersOnly]
    static int HandlerDone(IntPtr self, IntPtr operation)
    {
        try { (GCHandle.FromIntPtr(((Handler*)self)->Done).Target as ManualResetEvent)?.Set(); }
        catch { }
        return 0;
    }

    public sealed class Capture : IDisposable
    {
        IntPtr client, reader;

        public Capture(IntPtr client, IntPtr reader)
        {
            this.client = client;
            this.reader = reader;
        }

        public int Read(ref float[] data, out int frames)
        {
            frames = 0;
            while (true)
            {
                byte* p = null;
                uint n = 0, flags = 0;
                int hr = ((delegate* unmanaged<IntPtr, byte**, uint*, uint*, ulong*, ulong*, int>)Com.V(reader)[3])(reader, &p, &n, &flags, null, null);
                if (hr < 0) return hr;
                if (hr == NoData || n == 0) return 0;
                int need = (frames + (int)n) * 2;
                if (data.Length < need) Array.Resize(ref data, need * 2);
                if ((flags & 2) != 0 || p == null) Array.Clear(data, frames * 2, (int)n * 2);
                else Marshal.Copy((IntPtr)p, data, frames * 2, (int)n * 2);
                frames += (int)n;
                ((delegate* unmanaged<IntPtr, uint, int>)Com.V(reader)[4])(reader, n);
            }
        }

        public void Dispose()
        {
            if (client == IntPtr.Zero) return;
            ((delegate* unmanaged<IntPtr, int>)Com.V(client)[11])(client);
            Com.Release(reader);
            Com.Release(client);
            client = reader = IntPtr.Zero;
        }
    }
}
