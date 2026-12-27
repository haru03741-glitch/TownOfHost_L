using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.InteropServices;
using Il2CppInterop.Common;
using Il2CppInterop.Runtime.Injection;
using Il2CppInterop.Runtime.Startup;

namespace TownOfHostL.Platform;

/// Harmony のパッチの入口は、レジスタに残っていたゴミの値をオブジェクトとして読み、パッチの中身へ届く前に落ちる。
public static unsafe class ThislessHook
{
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    delegate nint Native8(nint a0, nint a1, nint a2, nint a3, nint a4, nint a5, nint a6, nint a7);

    public readonly struct Args
    {
        public readonly nint A0, A1, A2, A3, A4, A5, A6, A7;
        public Args(nint a0, nint a1, nint a2, nint a3, nint a4, nint a5, nint a6, nint a7)
        {
            A0 = a0; A1 = a1; A2 = a2; A3 = a3; A4 = a4; A5 = a5; A6 = a6; A7 = a7;
        }
        public int Int(int i) => (int)(i switch { 0 => A0, 1 => A1, 2 => A2, 3 => A3, 4 => A4, 5 => A5, 6 => A6, _ => A7 });
        public bool Bool(int i) => (Int(i) & 0xFF) != 0;
    }

    public delegate void Postfix(in Args args, ref nint ret);

    sealed class Site
    {
        public Native8 Entry;
        public Native8 Original;
        public IDetour Detour;
        public Postfix[] Posts = Array.Empty<Postfix>();
    }

    static readonly Dictionary<nint, Site> sites = new();

    public static bool AddPostfix(MethodBase target, Postfix postfix)
    {
        try
        {
            nint fn = NativePointer(target);
            if (fn == 0) { PlatformLog.Warn($"本編の関数の番地が無い: {target?.DeclaringType?.Name}.{target?.Name}"); return false; }
            if (!sites.TryGetValue(fn, out var site))
            {
                site = new Site();
                var s = site;
                site.Entry = (a0, a1, a2, a3, a4, a5, a6, a7) =>
                {
                    nint r = s.Original(a0, a1, a2, a3, a4, a5, a6, a7);
                    var posts = s.Posts;
                    var args = new Args(a0, a1, a2, a3, a4, a5, a6, a7);
                    for (int i = 0; i < posts.Length; i++)
                    {
                        try { posts[i](in args, ref r); }
                        catch (Exception e) { PlatformLog.Warn("フックの後の処理で例外: " + e); }
                    }
                    return r;
                };
                #if ANDROID
                site.Detour = Il2CppInteropRuntime.Instance.DetourProvider.Create(fn, site.Entry, false);
#else
                site.Detour = Il2CppInteropRuntime.Instance.DetourProvider.Create(fn, site.Entry);
#endif
                site.Original = site.Detour.GenerateTrampoline<Native8>();
                site.Detour.Apply();
                sites[fn] = site;
                PlatformLog.Info($"this を読まないフックを当てた: {target.DeclaringType?.Name}.{target.Name}");
            }
            var list = new List<Postfix>(site.Posts) { postfix };
            site.Posts = list.ToArray();
            return true;
        }
        catch (Exception e)
        {
            PlatformLog.Warn($"this を読まないフックを当てられない ({target?.DeclaringType?.Name}.{target?.Name}): {e.Message}");
            return false;
        }
    }

    static nint NativePointer(MethodBase m)
    {
        var field = Il2CppInteropUtils.GetIl2CppMethodInfoPointerFieldForGeneratedMethod(m);
        if (field == null) return 0;
        var info = (nint)field.GetValue(null);
        return info == 0 ? 0 : *(nint*)info;
    }
}
