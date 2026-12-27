using System.Collections.Generic;
using AmongUs.GameOptions;
using UnityEngine;
using TownOfHostL.Attributes;

namespace TownOfHostL.Modules;

public static class PlayerSpeed
{
    enum Kind { Freeze, Override, Multiply, Add }
    readonly record struct Modifier(Kind Kind, float Value);

    static readonly Dictionary<byte, Dictionary<string, Modifier>> modifiers = new();

    [GameModuleInitializer]
    public static void Init() => modifiers.Clear();

    public static void Freeze(byte playerId, string key) => Set(playerId, key, new(Kind.Freeze, 0f));
    public static void Override(byte playerId, string key, float speed) => Set(playerId, key, new(Kind.Override, speed));
    public static void Multiply(byte playerId, string key, float rate) => Set(playerId, key, new(Kind.Multiply, rate));
    public static void Add(byte playerId, string key, float amount) => Set(playerId, key, new(Kind.Add, amount));

    public static void Remove(byte playerId, string key)
    {
        if (modifiers.TryGetValue(playerId, out var mods)) mods.Remove(key);
    }
    public static void RemoveFromAll(string key)
    {
        foreach (var mods in modifiers.Values) mods.Remove(key);
    }
    public static bool Has(byte playerId, string key) => modifiers.TryGetValue(playerId, out var mods) && mods.ContainsKey(key);
    public static float GetAdd(byte playerId, string key) =>
        modifiers.TryGetValue(playerId, out var mods) && mods.TryGetValue(key, out var m) && m.Kind == Kind.Add ? m.Value : 0f;

    static void Set(byte playerId, string key, Modifier modifier)
    {
        if (!modifiers.TryGetValue(playerId, out var mods))
        {
            mods = new();
            modifiers[playerId] = mods;
        }
        mods[key] = modifier;
    }

    public static float Get(byte playerId)
    {
        float baseSpeed = Main.RealOptionsData?.GetFloat(FloatOptionNames.PlayerSpeedMod) ?? 1f;
        if (!modifiers.TryGetValue(playerId, out var mods) || mods.Count == 0) return baseSpeed;

        float? overrideSpeed = null;
        float rate = 1f;
        float add = 0f;
        foreach (var m in mods.Values)
        {
            switch (m.Kind)
            {
                case Kind.Freeze: return Main.MinSpeed;
                case Kind.Override: overrideSpeed = m.Value; break;
                case Kind.Multiply: rate *= m.Value; break;
                case Kind.Add: add += m.Value; break;
            }
        }
        return Mathf.Max(Main.MinSpeed, (overrideSpeed ?? baseSpeed) * rate + add);
    }
}
