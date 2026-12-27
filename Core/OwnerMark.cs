using TownOfHostL.Roles.Core;
using UnityEngine;

namespace TownOfHostL.Core;

public sealed class OwnerMark
{
    private const float RecreateGap = 5f;

    private string sprite;
    private CustomNetObject cno;
    private Vector2 position;
    private float nextCreateAt;

    public OwnerMark(string sprite) => this.sprite = sprite;

    public static OwnerMark Badge(string color, CustomRoles role, char letter = '\0')
    {
        if (Modules.ArtStyles.Mark(role) == Modules.ArtStyles.MarkStyle.Star)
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

    public void SetSprite(string next)
    {
        if (next == sprite) return;
        sprite = next;
        if (cno is { IsGone: false }) cno.ChangeSprite(next);
    }

    private static readonly Vector2 Parked = new(50f, 48f);

    public void Park(PlayerControl owner)
    {
        SetSprite("");
        Set(owner, Parked);
    }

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
            cno.ResendSprite();
        }
        else if (pos != position)
        {
            position = pos;
            cno.MoveTo(pos);
        }
    }
}
