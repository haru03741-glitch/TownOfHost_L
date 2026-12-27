using System;
using UnityEngine;

using TownOfHostL.Core;

namespace TownOfHostL.Roles.Core.Class;

/// <summary>役職がマップに置く物 (ビーコン・罠・牢屋など)。絵は <see cref="CustomNetObject"/> で出す</summary>
public abstract class PortedObject
{
    private CustomNetObject cno;
    public Vector2 Position { get; private set; }
    public bool IsGone => cno == null || cno.IsGone;
    /// <summary>置く。hideFrom に当たる人には見せない</summary>
    protected void Place(string sprite, Vector2 position, byte colorId = CustomNetObject.ColorBlack, Func<PlayerControl, bool> hideFrom = null)
    {
        Position = position;
        cno = CustomNetObject.Create(sprite, position, colorId);
        if (hideFrom != null) cno.HideFrom(hideFrom);
    }
    protected void ChangeSprite(string sprite) => cno?.ChangeSprite(sprite);
    protected void Move(Vector2 position)
    {
        Position = position;
        cno?.MoveTo(position);
    }
    public void Despawn()
    {
        cno?.Despawn();
        cno = null;
    }
}
