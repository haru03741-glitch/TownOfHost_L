using System;

namespace TownOfHostL.Core.Win;

public sealed class GameEndCounts
{
    private int[] alive = new int[Factions.Length];

    public int this[CountTypes type]
    {
        get => (int)type < alive.Length ? alive[(int)type] : 0;
        set
        {
            if ((int)type >= alive.Length) Array.Resize(ref alive, Factions.Length);
            alive[(int)type] = value;
        }
    }

    public int CrewSide => this[CountTypes.Crew] + this[CountTypes.Fox];

    public int KillerSide
    {
        get
        {
            var sum = 0;
            for (var i = 0; i < alive.Length; i++)
                if (IsKillerSide((CountTypes)i)) sum += alive[i];
            return sum;
        }
    }

    public static bool IsKillerSide(CountTypes type) => Factions.IsKillerSide(type);

    internal void Clear() => Array.Clear(alive, 0, alive.Length);
}
