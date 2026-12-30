using System;
using System.Runtime.InteropServices;

namespace TownOfHostL.Modules.Recording;


internal static unsafe class Com
{
    public static void** V(IntPtr p) => *(void***)p;

    public static void Release(IntPtr p)
    {
        if (p != IntPtr.Zero) ((delegate* unmanaged<IntPtr, uint>)V(p)[2])(p);
    }
}

[StructLayout(LayoutKind.Sequential)]
internal struct Texture2DDesc
{
    public uint Width, Height, MipLevels, ArraySize, Format, SampleCount, SampleQuality, Usage, BindFlags, CPUAccessFlags, MiscFlags;
}

[StructLayout(LayoutKind.Sequential)]
internal unsafe struct MappedSubresource
{
    public void* pData;
    public uint RowPitch, DepthPitch;
}

internal static unsafe class D3D
{
    public static IntPtr GetDevice(IntPtr child)
    {
        IntPtr d = IntPtr.Zero;
        ((delegate* unmanaged<IntPtr, IntPtr*, void>)Com.V(child)[3])(child, &d);
        return d;
    }

    public static Texture2DDesc GetDesc(IntPtr tex)
    {
        Texture2DDesc d;
        ((delegate* unmanaged<IntPtr, Texture2DDesc*, void>)Com.V(tex)[10])(tex, &d);
        return d;
    }

    public static int CreateTexture2D(IntPtr dev, ref Texture2DDesc desc, out IntPtr tex)
    {
        IntPtr t = IntPtr.Zero;
        int hr;
        fixed (Texture2DDesc* p = &desc)
            hr = ((delegate* unmanaged<IntPtr, Texture2DDesc*, void*, IntPtr*, int>)Com.V(dev)[5])(dev, p, null, &t);
        tex = t;
        return hr;
    }

    public static IntPtr GetImmediateContext(IntPtr dev)
    {
        IntPtr c = IntPtr.Zero;
        ((delegate* unmanaged<IntPtr, IntPtr*, void>)Com.V(dev)[40])(dev, &c);
        return c;
    }

    public static int Map(IntPtr ctx, IntPtr res, bool wait, out MappedSubresource m)
    {
        MappedSubresource r;
        int hr = ((delegate* unmanaged<IntPtr, IntPtr, uint, int, uint, MappedSubresource*, int>)Com.V(ctx)[14])(ctx, res, 0, 1, wait ? 0u : 0x100000u, &r);
        m = r;
        return hr;
    }

    public static void Unmap(IntPtr ctx, IntPtr res) => ((delegate* unmanaged<IntPtr, IntPtr, uint, void>)Com.V(ctx)[15])(ctx, res, 0);

    public static void CopyResource(IntPtr ctx, IntPtr dst, IntPtr src) => ((delegate* unmanaged<IntPtr, IntPtr, IntPtr, void>)Com.V(ctx)[47])(ctx, dst, src);
}

internal static class Mf
{
    [DllImport("ole32.dll")] public static extern int CoInitializeEx(IntPtr reserved, uint coInit);
    [DllImport("ole32.dll")] public static extern void CoUninitialize();
    [DllImport("mfplat.dll")] public static extern int MFStartup(uint version, uint flags);
    [DllImport("mfplat.dll")] public static extern int MFShutdown();
    [DllImport("mfplat.dll")] public static extern int MFCreateAttributes(out IntPtr attr, uint size);
    [DllImport("mfplat.dll")] public static extern int MFCreateMediaType(out IntPtr type);
    [DllImport("mfplat.dll")] public static extern int MFCreateSample(out IntPtr sample);
    [DllImport("mfplat.dll")] public static extern int MFCreateMemoryBuffer(uint max, out IntPtr buffer);
    [DllImport("mfreadwrite.dll", CharSet = CharSet.Unicode)] public static extern int MFCreateSinkWriterFromURL(string url, IntPtr byteStream, IntPtr attr, out IntPtr writer);
    [DllImport("mfreadwrite.dll", CharSet = CharSet.Unicode)] public static extern int MFCreateSourceReaderFromURL(string url, IntPtr attr, out IntPtr reader);
}

internal static unsafe class Attr
{
    public static int GetUInt32(IntPtr a, Guid key, out uint v)
    {
        uint r = 0;
        int hr = ((delegate* unmanaged<IntPtr, Guid*, uint*, int>)Com.V(a)[7])(a, &key, &r);
        v = r;
        return hr;
    }

    public static int GetUInt64(IntPtr a, Guid key, out ulong v)
    {
        ulong r = 0;
        int hr = ((delegate* unmanaged<IntPtr, Guid*, ulong*, int>)Com.V(a)[8])(a, &key, &r);
        v = r;
        return hr;
    }

    public static int SetUInt32(IntPtr a, Guid key, uint v) => ((delegate* unmanaged<IntPtr, Guid*, uint, int>)Com.V(a)[21])(a, &key, v);
    public static int SetUInt64(IntPtr a, Guid key, ulong v) => ((delegate* unmanaged<IntPtr, Guid*, ulong, int>)Com.V(a)[22])(a, &key, v);
    public static int SetGuid(IntPtr a, Guid key, Guid v) => ((delegate* unmanaged<IntPtr, Guid*, Guid*, int>)Com.V(a)[24])(a, &key, &v);
}

internal static unsafe class MediaType
{
    public static int GetMajorType(IntPtr t, out Guid g)
    {
        Guid r;
        int hr = ((delegate* unmanaged<IntPtr, Guid*, int>)Com.V(t)[33])(t, &r);
        g = r;
        return hr;
    }
}

internal static unsafe class Sample
{
    public static int SetSampleTime(IntPtr s, long t) => ((delegate* unmanaged<IntPtr, long, int>)Com.V(s)[36])(s, t);

    public static int GetSampleDuration(IntPtr s, out long d)
    {
        long r = 0;
        int hr = ((delegate* unmanaged<IntPtr, long*, int>)Com.V(s)[37])(s, &r);
        d = r;
        return hr;
    }

    public static int SetSampleDuration(IntPtr s, long d) => ((delegate* unmanaged<IntPtr, long, int>)Com.V(s)[38])(s, d);

    public static int ConvertToContiguousBuffer(IntPtr s, out IntPtr b)
    {
        IntPtr r = IntPtr.Zero;
        int hr = ((delegate* unmanaged<IntPtr, IntPtr*, int>)Com.V(s)[41])(s, &r);
        b = r;
        return hr;
    }

    public static int AddBuffer(IntPtr s, IntPtr b) => ((delegate* unmanaged<IntPtr, IntPtr, int>)Com.V(s)[42])(s, b);
}

internal static unsafe class Buf
{
    public static int Lock(IntPtr b, out byte* p)
    {
        byte* r = null;
        int hr = ((delegate* unmanaged<IntPtr, byte**, uint*, uint*, int>)Com.V(b)[3])(b, &r, null, null);
        p = r;
        return hr;
    }

    public static int Unlock(IntPtr b) => ((delegate* unmanaged<IntPtr, int>)Com.V(b)[4])(b);
    public static int SetCurrentLength(IntPtr b, uint n) => ((delegate* unmanaged<IntPtr, uint, int>)Com.V(b)[6])(b, n);
}

internal static unsafe class SinkWriter
{
    public static int AddStream(IntPtr w, IntPtr type, out int index)
    {
        uint i = 0;
        int hr = ((delegate* unmanaged<IntPtr, IntPtr, uint*, int>)Com.V(w)[3])(w, type, &i);
        index = (int)i;
        return hr;
    }

    public static int SetInputMediaType(IntPtr w, int stream, IntPtr type, IntPtr options = default) => ((delegate* unmanaged<IntPtr, uint, IntPtr, IntPtr, int>)Com.V(w)[4])(w, (uint)stream, type, options);
    public static int BeginWriting(IntPtr w) => ((delegate* unmanaged<IntPtr, int>)Com.V(w)[5])(w);
    public static int WriteSample(IntPtr w, int stream, IntPtr s) => ((delegate* unmanaged<IntPtr, uint, IntPtr, int>)Com.V(w)[6])(w, (uint)stream, s);
    public static int Finalize(IntPtr w) => ((delegate* unmanaged<IntPtr, int>)Com.V(w)[11])(w);
}

internal static unsafe class Reader
{
    public static int SetStreamSelection(IntPtr r, int stream, bool on) => ((delegate* unmanaged<IntPtr, uint, int, int>)Com.V(r)[4])(r, (uint)stream, on ? 1 : 0);

    public static int GetNativeMediaType(IntPtr r, int stream, out IntPtr type)
    {
        IntPtr t = IntPtr.Zero;
        int hr = ((delegate* unmanaged<IntPtr, uint, uint, IntPtr*, int>)Com.V(r)[5])(r, (uint)stream, 0, &t);
        type = t;
        return hr;
    }

    public static int ReadSample(IntPtr r, out int stream, out int flags, out long time, out IntPtr sample)
    {
        uint si = 0, fl = 0;
        long ts = 0;
        IntPtr s = IntPtr.Zero;
        int hr = ((delegate* unmanaged<IntPtr, uint, uint, uint*, uint*, long*, IntPtr*, int>)Com.V(r)[9])(r, 0xFFFFFFFE, 0, &si, &fl, &ts, &s);
        stream = (int)si;
        flags = (int)fl;
        time = ts;
        sample = s;
        return hr;
    }
}

internal static class Guids
{
    public static readonly Guid MajorType = new(0x48eba18e, 0xf8c9, 0x4687, 0xbf, 0x11, 0x0a, 0x74, 0xc9, 0xf9, 0x6a, 0x8f);
    public static readonly Guid SubType = new(0xf7e34c9a, 0x42e8, 0x4714, 0xb7, 0x4b, 0xcb, 0x29, 0xd7, 0x2c, 0x35, 0xe5);
    public static readonly Guid AvgBitrate = new(0x20332624, 0xfb0d, 0x4d9e, 0xbd, 0x0d, 0xcb, 0xf6, 0x78, 0x6c, 0x10, 0x2e);
    public static readonly Guid InterlaceMode = new(0xe2724bb8, 0xe676, 0x4806, 0xb4, 0xb2, 0xa8, 0xd6, 0xef, 0xb4, 0x4c, 0xcd);
    public static readonly Guid Mpeg2Profile = new(0xad76a80b, 0x2d5c, 0x4e0b, 0xb3, 0x75, 0x64, 0xe5, 0x20, 0x13, 0x70, 0x36);
    public static readonly Guid FrameSize = new(0x1652c33d, 0xd6b2, 0x4012, 0xb8, 0x34, 0x72, 0x03, 0x08, 0x49, 0xa3, 0x7d);
    public static readonly Guid FrameRate = new(0xc459a2e8, 0x3d2c, 0x4e44, 0xb1, 0x32, 0xfe, 0xe5, 0x15, 0x6c, 0x7b, 0xb0);
    public static readonly Guid PixelAspectRatio = new(0xc6376a1e, 0x8d0a, 0x4027, 0xbe, 0x45, 0x6d, 0x9a, 0x0a, 0xd3, 0x9b, 0xb6);
    public static readonly Guid DefaultStride = new(0x644b4e48, 0x1e02, 0x4516, 0xb0, 0xeb, 0xc0, 0x1c, 0xa9, 0xd4, 0x9a, 0xc6);
    public static readonly Guid AudioBitsPerSample = new(0xf2deb57f, 0x40fa, 0x4764, 0xaa, 0x33, 0xed, 0x4f, 0x2d, 0x1f, 0xf6, 0x69);
    public static readonly Guid AudioSamplesPerSecond = new(0x5faeeae7, 0x0290, 0x4c31, 0x9e, 0x8a, 0xc5, 0x34, 0xf6, 0x8d, 0x9d, 0xba);
    public static readonly Guid AudioNumChannels = new(0x37e48bf5, 0x645e, 0x4c5b, 0x89, 0xde, 0xad, 0xa9, 0xe2, 0x9b, 0x69, 0x6a);
    public static readonly Guid AudioAvgBytesPerSecond = new(0x1aab75c8, 0xcfef, 0x451c, 0xab, 0x95, 0xac, 0x03, 0x4b, 0x8e, 0x17, 0x31);
    public static readonly Guid AudioBlockAlignment = new(0x322de230, 0x9eeb, 0x43bd, 0xab, 0x7a, 0xff, 0x41, 0x22, 0x51, 0x54, 0x1d);
    public static readonly Guid CleanPoint = new(0x9cdf01d8, 0xa0f0, 0x43ba, 0xb0, 0x77, 0xea, 0xa0, 0x6c, 0xbd, 0x72, 0x8a);
    public static readonly Guid DecodeTimestamp = new(0x73a954d4, 0x09e2, 0x4861, 0xbe, 0xfc, 0x94, 0xbd, 0x97, 0xc0, 0x8e, 0x6e);
    public static readonly Guid Video = new(0x73646976, 0x0000, 0x0010, 0x80, 0x00, 0x00, 0xAA, 0x00, 0x38, 0x9B, 0x71);
    public static readonly Guid Audio = new(0x73647561, 0x0000, 0x0010, 0x80, 0x00, 0x00, 0xAA, 0x00, 0x38, 0x9B, 0x71);
    public static readonly Guid H264 = new(0x34363248, 0x0000, 0x0010, 0x80, 0x00, 0x00, 0xAA, 0x00, 0x38, 0x9B, 0x71);
    public static readonly Guid Rgb32 = new(22, 0x0000, 0x0010, 0x80, 0x00, 0x00, 0xAA, 0x00, 0x38, 0x9B, 0x71);
    public static readonly Guid Aac = new(0x1610, 0x0000, 0x0010, 0x80, 0x00, 0x00, 0xAA, 0x00, 0x38, 0x9B, 0x71);
    public static readonly Guid Pcm = new(1, 0x0000, 0x0010, 0x80, 0x00, 0x00, 0xAA, 0x00, 0x38, 0x9B, 0x71);
    public static readonly Guid YuvMatrix = new("3e23d450-2c75-4d25-a00e-b91670d12327");
    public static readonly Guid VideoPrimaries = new("dbfbe4d7-0740-4ee0-8192-850ab0e21935");
    public static readonly Guid TransferFunction = new("5fb0fce9-be5c-4935-a811-ec838f8eed93");
    public static readonly Guid NominalRange = new("c21b8ee5-b956-4071-8daf-325edf5cab11");
    public static readonly Guid RateControl = new("1c0608e9-370c-4710-8a58-cb6181c42423");
    public static readonly Guid MeanBitRate = new("f7222374-2144-4815-b550-a37f8e12ee52");
    public static readonly Guid MaxBitRate = new("9651eae4-39b9-4ebf-85ef-d7f444ec7465");
    public static readonly Guid GopSize = new("95f31b26-95a4-41aa-9303-246a7fc6eef1");
    public static readonly Guid QualityVsSpeed = new("98332df8-03cd-476b-89fa-3f9e442dec9f");
    public static readonly Guid ReadWriteEnableHardwareTransforms = new(0xa634a91c, 0x822b, 0x41b9, 0xa4, 0x94, 0x4d, 0xe4, 0x64, 0x36, 0x12, 0xb0);
    public static readonly Guid SinkWriterDisableThrottling = new(0x08b845d8, 0x2b74, 0x4afe, 0x9d, 0x53, 0xbe, 0x16, 0xd2, 0xd5, 0xae, 0x4f);
}
