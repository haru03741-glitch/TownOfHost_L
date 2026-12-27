using System;

namespace TownOfHostL.Core.Win;

public sealed class GameEndCounts
{
    private static readonly int Length = (int)Max() + 1;
    private readonly int[] alive = new int[Length];

    private static CountTypes Max()
    {
        var max = default(CountTypes);
        foreach (CountTypes type in Enum.GetValues(typeof(CountTypes)))
            if (type > max) max = type;
        return max;
    }

    public int this[CountTypes type]
    {
        get => alive[(int)type];
        set => alive[(int)type] = value;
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

    public static bool IsKillerSide(CountTypes type)
        => type is not (CountTypes.OutOfGame or CountTypes.None or CountTypes.Crew or CountTypes.Fox or CountTypes.GrimReaper or CountTypes.Monika);

    internal void Clear() => Array.Clear(alive, 0, alive.Length);
}
