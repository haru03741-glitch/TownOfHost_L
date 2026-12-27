using System;
using UnityEngine;

using TownOfHostL.Core;

namespace TownOfHostL.Roles.Core.Class;

public abstract class PortedObject
{
    private CustomNetObject cno;
    public Vector2 Position { get; private set; }
    public bool IsGone => cno == null || cno.IsGone;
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
