using System;
using System.Collections.Generic;
using System.Linq;
using Hazel;
using TownOfHostL.Roles.Core;

namespace TownOfHostL;

/// <summary>
/// 本体の enum に、外から「MOD の ID:名前」で項目を足す表。身元は名前で、値は起動している間だけの札 (役職の RoleIds と同じ考え)。
/// </summary>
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

    /// <summary>値を添字にする配列の長さ</summary>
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

/// <summary>人数で勝敗を決める時の陣営</summary>
public static class Factions
{
    private static readonly HubNames<CountTypes> names = new(64, i => (CountTypes)i, t => (int)t);
    private static readonly HashSet<CountTypes> notKillers = new() { CountTypes.OutOfGame, CountTypes.None, CountTypes.Crew, CountTypes.Fox, CountTypes.GrimReaper, CountTypes.Monika };

    public static CountTypes[] All => names.All;
    public static int Length => names.Length;
    public static string Key(this CountTypes type) => names.Key(type);

    /// <summary>外の陣営を足す。killerSide は、生きている間はクルーが勝てない陣営か</summary>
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

    /// <summary>外の死因を足す。画面に出る名前は、翻訳の「DeathReason.MOD の ID:名前」</summary>
    public static CustomDeathReason Add(string mod, string name) => names.Add(mod, name);
    public static string Key(this CustomDeathReason reason) => names.Key(reason);
    public static void Write(MessageWriter writer, CustomDeathReason reason) => names.Write(writer, reason);
    public static CustomDeathReason Read(MessageReader reader) => names.Read(reader, CustomDeathReason.etc);
}

public static class WinnerIds
{
    /// <summary>勝った陣営の名前。CustomWinner に無い役職の勝ちは、役職の名前</summary>
    public static string Key(this CustomWinner winner) => Enum.GetName(winner) ?? ((CustomRoles)winner).Key();
}
