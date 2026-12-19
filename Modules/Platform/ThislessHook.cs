using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.InteropServices;
using Il2CppInterop.Common;
using Il2CppInterop.Runtime.Injection;
using Il2CppInterop.Runtime.Startup;

namespace TownOfHostL.Platform;

/// <summary>
/// 本編の関数を、this や引数を C# のオブジェクトに直さずに横取りするフック。
/// </summary>
/// <remarks>
/// Android の本編は、this (や引数) を使わない関数を直接呼ぶ所で、その値をレジスタに入れずに呼ぶ (最適化で省かれる)。
/// Harmony のパッチの入口は、レジスタに残っていたゴミの値をオブジェクトとして読み、パッチの中身へ届く前に落ちる。
/// このフックは x0〜x7 をそのまま本編へ素通しし、前後で呼ぶ処理には戻り値のレジスタだけを渡す。
/// 使えるのは、小数や構造体を値で受けない関数だけ (それらは x0〜x7 でなく浮動小数のレジスタで渡り、間の C# の処理で壊れうる)。
/// どの関数が当たるかは、本編の機械語で「直接の呼び出しが this を入れずに呼ぶ所」を数えて決める。
/// </remarks>
public static unsafe class ThislessHook
{
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    delegate nint Native8(nint a0, nint a1, nint a2, nint a3, nint a4, nint a5, nint a6, nint a7);

    /// <summary>本編に渡したレジスタ x0〜x7 (this は当てにならない。int や bool は下位のビット)</summary>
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

    /// <summary>本編の処理の後に呼ぶ。<paramref name="ret"/> は戻り値のレジスタ (bool は下位 1 バイト)</summary>
    public delegate void Postfix(in Args args, ref nint ret);

    sealed class Site
    {
        public Native8 Entry;
        public Native8 Original;
        public IDetour Detour;
        public Postfix[] Posts = Array.Empty<Postfix>();
    }

    // 呼び出し側の委譲を回収させないため、フックを外さない間は持ち続ける
    static readonly Dictionary<nint, Site> sites = new();

    /// <summary><paramref name="target"/> の後に <paramref name="postfix"/> を呼ぶ</summary>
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

    /// <summary>interop の関数から、本編のコンパイル済みの関数の先頭</summary>
    static nint NativePointer(MethodBase m)
    {
        var field = Il2CppInteropUtils.GetIl2CppMethodInfoPointerFieldForGeneratedMethod(m);
        if (field == null) return 0;
        var info = (nint)field.GetValue(null);
        // Il2CppMethodInfo の先頭の欄が関数の番地
        return info == 0 ? 0 : *(nint*)info;
    }
}
