using System;
using System.Runtime.InteropServices;
using Il2CppInterop.Runtime;

namespace TownOfHostL.Core;

public static class NativeObject
{
    static int cachedPtrOffset = -1;

    static int CachedPtrOffset
    {
        get
        {
            if (cachedPtrOffset < 0) cachedPtrOffset = ResolveOffset(Il2CppClassPointerStore<UnityEngine.Object>.NativeClassPtr, "m_CachedPtr");
            return cachedPtrOffset;
        }
    }

    internal static int ResolveOffset(IntPtr klass, string name)
    {
        try
        {
            IntPtr field = klass == IntPtr.Zero ? IntPtr.Zero : IL2CPP.il2cpp_class_get_field_from_name(klass, name);
            uint off = field == IntPtr.Zero ? 0 : IL2CPP.il2cpp_field_get_offset(field);
            return off is 0 or uint.MaxValue ? 0 : (int)off;
        }
        catch
        {
            return 0;
        }
    }

    public static bool IsAlive(UnityEngine.Object obj)
    {
        if (obj is null) return false;
        IntPtr p = obj.Pointer;
        if (p == IntPtr.Zero) return false;
        int off = CachedPtrOffset;
        if (off == 0) return obj != null;
        return Marshal.ReadIntPtr(p, off) != IntPtr.Zero;
    }

    public static bool Same(UnityEngine.Object a, UnityEngine.Object b)
    {
        if (a is null) return !IsAlive(b);
        if (b is null) return !IsAlive(a);
        return a.Pointer == b.Pointer;
    }
}
