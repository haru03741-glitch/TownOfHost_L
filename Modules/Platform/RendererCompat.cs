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
    static readonly Dictionary<IntPtr, Renderer> selfManaged = new();
#endif

    /// <summary>
    /// 自分で enabled を切り替える Renderer (チェックの印など)。Android では間引かない
    /// (隠している間に持ち主が表示を変えると、戻した時に古い表示が出るため)
    /// </summary>
    public static void SelfManaged(Renderer r)
    {
#if ANDROID
        if (r != null) selfManaged[r.Pointer] = r;
#endif
    }

    /// <summary>
    /// root の中の字の本体 (TextMeshPro の Renderer) を、Android では間引かないようにする。
    /// 日本語などの代わりのフォントの字は、TMP が初めて描く時に子 (TMP SubMesh) を作って載せる。
    /// 本体の enabled を下ろしている間に作られた子は止まったまま生まれ、こちらが下ろした覚えも無いので、
    /// 見える所へ来ても戻らない。子の方は今まで通り間引く
    /// </summary>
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

    /// <summary>壊された Renderer の覚えを捨てる (中身を作り直した時に呼ぶ)</summary>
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
