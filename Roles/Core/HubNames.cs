using System;
using System.Collections.Generic;
using System.Linq;
using Hazel;
using TownOfHostL.Roles.Core;

namespace TownOfHostL;

public sealed class HubNames<T> where T : struct, Enum
{
    private readonly T[] builtIn = Enum.GetValues<T>().Distinct().ToArray();
    private readonly int first;
    private readonly Func<int, T> toValue;
    private readonly Func<T, int> toInt;
    private readonly List<string> added = new();
    private readonly Dictionary<string, T> byKey = new(StringComparer.Ordinal);
    private readonly Dictionary<uint, T> byHash = new();

    public HubNames(int first, Func<int, T> toValue, Func<T, int> toInt)
    {
        this.first = first;
        this.toValue = toValue;
        this.toInt = toInt;
        if (builtIn.Max(toInt) >= first) throw new InvalidOperationException($"{typeof(T).Name} の値が、外から足した項目の札と重なっています");
        All = builtIn;
    }

    public T[] All { get; private set; }

    public int Length => first + added.Count;

    public T Add(string mod, string name)
    {
        if (!RoleIds.IsWord(mod) || mod == RoleIds.Own || !RoleIds.IsWord(name)) throw new ArgumentException($"名前に使えない文字が入っています: {mod}{RoleIds.Separator}{name}");
        var key = mod + RoleIds.Separator + name;
        if (byKey.TryGetValue(key, out var value)) return value;
        if (!byHash.TryAdd(RoleIds.HashOf(key), value = toValue(first + added.Count))) throw new ArgumentException($"{key} は、通信でほかの項目と区別できません。名前を変えてください");
        added.Add(key);
        byKey[key] = value;
        All = All.Append(value).ToArray();
        return value;
    }

    public bool IsAdded(T value) => toInt(value) >= first;

    public string Key(T value)
    {
        int at = toInt(value) - first;
        return at < 0 ? Enum.GetName(value) ?? toInt(value).ToString() : at < added.Count ? added[at] : toInt(value).ToString();
    }

    public void Write(MessageWriter writer, T value)
    {
        if (!IsAdded(value)) { writer.WritePacked(toInt(value)); return; }
        writer.WritePacked(first);
        writer.Write(RoleIds.HashOf(Key(value)));
    }

    public T Read(MessageReader reader, T unknown)
    {
        int value = reader.ReadPackedInt32();
        return value != first ? toValue(value) : byHash.GetValueOrDefault(reader.ReadUInt32(), unknown);
    }
}

public static class Factions
{
    private static readonly HubNames<CountTypes> names = new(64, i => (CountTypes)i, t => (int)t);
    private static readonly HashSet<CountTypes> notKillers = new() { CountTypes.OutOfGame, CountTypes.None, CountTypes.Crew, CountTypes.Fox, CountTypes.GrimReaper, CountTypes.Monika };

    public static CountTypes[] All => names.All;
    public static int Length => names.Length;
    public static string Key(this CountTypes type) => names.Key(type);

    public static CountTypes Add(string mod, string name, bool killerSide)
    {
        var type = names.Add(mod, name);
        if (!killerSide) notKillers.Add(type);
        return type;
    }

    public static bool IsKillerSide(CountTypes type) => !notKillers.Contains(type);
}

public static class DeathReasons
{
    private static readonly HubNames<CustomDeathReason> names = new(1000, i => (CustomDeathReason)i, r => (int)r);

    public static CustomDeathReason[] All => names.All;

    public static CustomDeathReason Add(string mod, string name) => names.Add(mod, name);
    public static string Key(this CustomDeathReason reason) => names.Key(reason);
    public static void Write(MessageWriter writer, CustomDeathReason reason) => names.Write(writer, reason);
    public static CustomDeathReason Read(MessageReader reader) => names.Read(reader, CustomDeathReason.etc);
}

public static class WinnerIds
{
    public static string Key(this CustomWinner winner) => Enum.GetName(winner) ?? ((CustomRoles)winner).Key();
}
