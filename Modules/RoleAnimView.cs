using System;
using System.Linq;
using TownOfHostL.Roles.Core;
using UnityEngine;

namespace TownOfHostL.Modules;

/// <summary>
/// 役職辞典の中で、役職の使い方を動く絵で見せる舞台。中身は役職アニメーションパック (packs/ANIM・Modules/RoleAnim) に入っていて、本体には入口だけを置く
/// </summary>
public abstract class RoleAnimView
{
    /// <summary>舞台の横と縦の比</summary>
    public const float Aspect = 2.9f;

    /// <summary>その役職を最初から見せる</summary>
    public abstract void Show(CustomRoles role);
    /// <summary>描く (Repaint の時だけ呼ぶ)。どこの国の人でも分かるように、字は出さない</summary>
    public abstract void Draw(Rect rect);
    /// <summary>止める・動かす</summary>
    public abstract bool Paused { get; set; }
    /// <summary>次の場面・前の場面へ</summary>
    public abstract void Skip(int delta);
    /// <summary>今見せている役職</summary>
    public abstract CustomRoles Role { get; }
    /// <summary>絵を手放す (辞典を閉じた時)</summary>
    public abstract void Release();

    private static RoleAnimView view;

    public static bool Installed => Packs.IsLoaded(Packs.Anim);
    /// <summary>使う人が ON にしているか (自分の画面だけ)</summary>
    public static bool On { get => Main.RoleAnim?.Value != false; set { if (Main.RoleAnim != null) Main.RoleAnim.Value = value; } }

    /// <summary>今の舞台。パックが無い・OFF の時は null</summary>
    public static RoleAnimView Now
    {
        get
        {
            if (!On || !Installed) return null;
            if (view != null) return view;
            var type = Packs.AllTypes.FirstOrDefault(t => !t.IsAbstract && t.IsSubclassOf(typeof(RoleAnimView)));
            return type == null ? null : view = (RoleAnimView)Activator.CreateInstance(type);
        }
    }

    /// <summary>開いた物があれば手放す</summary>
    public static void Close() => view?.Release();
}
