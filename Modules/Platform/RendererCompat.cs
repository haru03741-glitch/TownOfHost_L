using System;
using System.Collections.Generic;
using UnityEngine;

namespace TownOfHostL.Platform;

/// <summary>
/// 描かないだけの印 (<c>Renderer.forceRenderingOff</c>) の代わり。Android の本編の Unity にはこの口が無い。
/// Android では <c>enabled</c> を下ろし、自分で下ろした物だけを覚えて戻す (ほかの処理が下ろした物は戻さない)。
/// </summary>
public static class RendererCompat
{
#if ANDROID
    static readonly Dictionary<IntPtr, Renderer> hiddenByUs = new();
#endif

    public static void SetHidden(Renderer r, bool hide)
    {
#if ANDROID
        var key = r.Pointer;
        if (hide)
        {
            if (!r.enabled) return;
            r.enabled = false;
            hiddenByUs[key] = r;
        }
        else if (hiddenByUs.Remove(key)) r.enabled = true;
#else
        if (r.forceRenderingOff != hide) r.forceRenderingOff = hide;
#endif
    }

    /// <summary>壊された Renderer の覚えを捨てる (中身を作り直した時に呼ぶ)</summary>
    public static void Prune()
    {
#if ANDROID
        if (hiddenByUs.Count == 0) return;
        List<IntPtr> dead = null;
        foreach (var (k, r) in hiddenByUs) if (r == null) (dead ??= new()).Add(k);
        if (dead != null) foreach (var k in dead) hiddenByUs.Remove(k);
#endif
    }
}
