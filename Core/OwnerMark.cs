using UnityEngine;

namespace TownOfHostL.Core;

/// <summary>
/// 本人の画面にだけ出す、場所の印 (CNO)。置く・動かす・消すを <see cref="Set"/> だけで行う。毎 fixed update で呼んでよい。
/// </summary>
public sealed class OwnerMark
{
    // 出している途中で消えた物を出し直す間隔 (消える原因が続く時に spawn を繰り返さない)
    private const float RecreateGap = 5f;

    private string sprite;
    private CustomNetObject cno;
    private Vector2 position;
    private float nextCreateAt;

    /// <summary>sprite は <see cref="VectorArt"/> で描いた絵 (真ん中が印の場所に来る)</summary>
    public OwnerMark(string sprite) => this.sprite = sprite;

    /// <summary>黒いふちの丸い札。letter ('I'・'C'・'N') を入れるか、0 なら的のような点にする</summary>
    public static OwnerMark Badge(string color, char letter = '\0')
    {
        if (Modules.ArtStyles.Mark == Modules.ArtStyles.MarkStyle.Star)
        {
            var star = new VectorArt().Star(0f, 0f, 0.86f, "#112").Star(0f, 0f, 0.7f, color);
            if (letter == '\0') star.Star(0f, 0f, 0.3f, "#FFF");
            else star.Glyph(letter, 0f, -0.02f, letter == 'I' ? 0.05f : 0.15f, 0.2f, "#112");
            return new OwnerMark(star.Build());
        }
        var art = new VectorArt().Dot(0f, 0f, 0.62f, color + "4").Dot(0f, 0f, 0.46f, "#112").Dot(0f, 0f, 0.38f, color);
        if (letter == '\0') art.Dot(0f, 0f, 0.24f, "#112").Dot(0f, 0f, 0.15f, "#FFF");
        else art.Glyph(letter, 0f, 0f, letter == 'I' ? 0.06f : 0.18f, 0.23f, "#112");
        return new OwnerMark(art.Build());
    }

    /// <summary>絵を替える (同じ絵なら何もしない)</summary>
    public void SetSprite(string next)
    {
        if (next == sprite) return;
        sprite = next;
        if (cno is { IsGone: false }) cno.ChangeSprite(next);
    }

    // 使わない間の置き場 (マップの外)
    private static readonly Vector2 Parked = new(50f, 48f);

    /// <summary>
    /// 消さずに、見えない所へしまう (まだ出ていなければ出しておく)。
    /// 何度も出し入れする物は、出し直すたびに全員へ送る物が多いので、<see cref="Set"/> の null ではなくこちらを使う
    /// </summary>
    public void Park(PlayerControl owner)
    {
        SetSprite("");
        Set(owner, Parked);
    }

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
            cno = CustomNetObject.Create(sprite, pos);
            if (cno == null) return;
            cno.ShowOnlyTo(owner.PlayerId);
            // 長く残る物なので、相手の画面が止まった時に借りた人の姿のまま残らないよう送り直す
            cno.ResendSprite();
        }
        else if (pos != position)
        {
            position = pos;
            cno.MoveTo(pos);
        }
    }
}
