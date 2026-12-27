using System;
using System.Collections.Generic;
using UnityEngine;

namespace TownOfHostL.Platform;

public static class RendererCompat
{
#if ANDROID
    static readonly Dictionary<IntPtr, Renderer> hiddenByUs = new();
    static readonly Dictionary<IntPtr, Renderer> selfManaged = new();
#endif

    public static void SelfManaged(Renderer r)
    {
#if ANDROID
        if (r != null) selfManaged[r.Pointer] = r;
#endif
    }

    public static void KeepTexts(Transform root)
    {
#if ANDROID
        foreach (var t in root.GetComponentsInChildren<TMPro.TextMeshPro>(true)) SelfManaged(t.renderer);
#endif
    }

    public static void SetHidden(Renderer r, bool hide)
    {
#if ANDROID
        var key = r.Pointer;
        if (selfManaged.ContainsKey(key)) return;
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

    public static void Prune()
    {
#if ANDROID
        List<IntPtr> dead = null;
        foreach (var (k, r) in hiddenByUs) if (r == null) (dead ??= new()).Add(k);
        if (dead != null) foreach (var k in dead) hiddenByUs.Remove(k);
        dead?.Clear();
        foreach (var (k, r) in selfManaged) if (r == null) (dead ??= new()).Add(k);
        if (dead != null) foreach (var k in dead) selfManaged.Remove(k);
#endif
    }
}
