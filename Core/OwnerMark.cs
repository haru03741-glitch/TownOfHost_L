using UnityEngine;

namespace TownOfHostL.Core;

/// <summary>
/// 本人の画面にだけ出す、場所の印 (CNO)。置く・動かす・消すを <see cref="Set"/> だけで行う。毎 fixed update で呼んでよい。
/// </summary>
public sealed class OwnerMark
{
    // 出している途中で消えた物を出し直す間隔 (消える原因が続く時に spawn を繰り返さない)
    private const float RecreateGap = 5f;

    private readonly string sprite;
    // 文字の真ん中が、CNO の位置からどれだけ上にあるか
    private readonly float center;
    private CustomNetObject cno;
    private Vector2 position;
    private float nextCreateAt;

    public OwnerMark(string sprite, float center)
    {
        this.sprite = sprite;
        this.center = center;
    }

    /// <summary>1 文字の印</summary>
    public static OwnerMark Letter(string letter, string color)
        => new($"<size=7><color={color}><b>{letter}</b></color></size>", 0.13f);

    /// <summary><paramref name="owner"/> の画面の <paramref name="at"/> に出す。null なら消す</summary>
    public void Set(PlayerControl owner, Vector2? at)
    {
        if (at is not { } pos || !owner)
        {
            cno?.Despawn();
            cno = null;
            return;
        }
        if (cno is { IsGone: true }) cno = null;
        if (cno == null)
        {
            if (Time.realtimeSinceStartup < nextCreateAt) return;
            nextCreateAt = Time.realtimeSinceStartup + RecreateGap;
            position = pos;
            cno = CustomNetObject.Create(sprite, pos + Vector2.down * center);
            if (cno == null) return;
            cno.ShowOnlyTo(owner.PlayerId);
            // 長く残る物なので、相手の画面が止まった時に借りた人の姿のまま残らないよう送り直す
            cno.ResendSprite();
        }
        else if (pos != position)
        {
            position = pos;
            cno.MoveTo(pos + Vector2.down * center);
        }
    }
}
