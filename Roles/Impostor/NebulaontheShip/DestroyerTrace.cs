using UnityEngine;

using TownOfHostL.Modules;

namespace TownOfHostL.Roles.Impostor;

public sealed class DestroyerTrace
{
    private const byte BodyColor = 12;
    private static readonly string StainSprite = TownOfHostL.Core.VectorArt.Splat("#700", "#A22").Build();
    private readonly TownOfHostL.Core.CustomNetObject cno;
    private int _turnsLeft;

    public bool IsAlive { get; private set; } = true;

    public DestroyerTrace(Vector2 spawnPos, int turns)
    {
        _turnsLeft = turns;
        var sprite = StainSprite;
        cno = TownOfHostL.Core.CustomNetObject.Create(sprite, spawnPos, BodyColor);
        if (cno == null) { IsAlive = false; return; }
        cno.Spawned = c => ClientEffects.BloodStain(c.NetId, spawnPos);
        Logger.Info($"DestroyerTrace: position={spawnPos} turns={_turnsLeft}", "Destroyer");
    }

    public bool PassTurn()
    {
        if (!IsAlive) return true;
        if (cno.IsGone) { IsAlive = false; return true; }
        if (--_turnsLeft > 0) return false;
        Remove();
        return true;
    }

    public void Remove()
    {
        if (!IsAlive) return;
        IsAlive = false;
        cno?.Despawn();
    }
}
