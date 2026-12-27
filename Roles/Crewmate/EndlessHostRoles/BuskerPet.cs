using System;
using TownOfHostL.Modules;
using UnityEngine;

namespace TownOfHostL.Roles.Crewmate;

public sealed class BuskerPet
{
    private readonly float cooldown;
    private readonly Func<Action<PlayerControl>, bool> tryBecomeGhost;
    private float readyAt;

    public BuskerPet(float cooldown, Func<Action<PlayerControl>, bool> tryBecomeGhost)
    {
        this.cooldown = cooldown;
        this.tryBecomeGhost = tryBecomeGhost;
    }

    public void Restart() => readyAt = Time.realtimeSinceStartup + cooldown;

    public void OnPet()
    {
        if (Time.realtimeSinceStartup < readyAt) return;
        if (!tryBecomeGhost(_ => Restart())) return;
        readyAt = float.PositiveInfinity;
    }
}
