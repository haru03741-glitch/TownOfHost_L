using System;
using System.Collections.Generic;
using System.Linq;
using Hazel;

namespace TownOfHostL.Roles.Core;

public static class RoleIds
{
    public const string Own = "tohl";
    public const char Separator = ':';

    public const CustomRoles Unknown = (CustomRoles)19999;
    private const string UnknownKey = "UnknownRole";
    private const int FirstAdded = 20000;

    private sealed record Added(string Mod, string Name, string Key, uint Hash, bool Attribute);

    private static readonly CustomRoles[] builtIn = Enum.GetValues<CustomRoles>();
    private static readonly Dictionary<CustomRoles, string> builtInKeys = BuildKeys();
    private static readonly Dictionary<string, CustomRoles> byKey = builtIn.Distinct().ToDictionary(Key, r => r, StringComparer.Ordinal);
    private static readonly Dictionary<string, CustomRoles> byLooseKey = BuildLoose();
    private static readonly Dictionary<uint, CustomRoles> byHash = new();
    private static readonly List<Added> added = new();
    private static CustomRoles[] all = builtIn;

    public static CustomRoles[] All => all;

    public static int Version { get; private set; }

    private static Dictionary<CustomRoles, string> BuildKeys()
    {
        if (builtIn.Max() >= Unknown) throw new InvalidOperationException("CustomRoles の値が、外から足した役職の札と重なっています");
        var map = new Dictionary<CustomRoles, string>();
        foreach (var role in builtIn) map.TryAdd(role, Enum.GetName(role));
        return map;
    }

    private static Dictionary<string, CustomRoles> BuildLoose()
    {
        var map = new Dictionary<string, CustomRoles>(StringComparer.OrdinalIgnoreCase);
        foreach (var (key, role) in byKey) map.TryAdd(key, role);
        return map;
    }

    public static CustomRoles Add(string mod, string name, bool attribute = false)
    {
        if (!IsWord(mod) || mod == Own || !IsWord(name)) throw new ArgumentException($"役職の名前に使えない文字が入っています: {mod}{Separator}{name}");
        var key = mod + Separator + name;
        if (byKey.TryGetValue(key, out var role))
        {
            if (IsAttribute(role) != attribute) throw new ArgumentException($"{key} は、役職と属性の両方では足せません");
            return role;
        }
        var hash = HashOf(key);
        if (byHash.TryGetValue(hash, out var same)) throw new ArgumentException($"{key} と {same.Key()} は、通信で区別できません。名前を変えてください");
        role = (CustomRoles)(FirstAdded + added.Count);
        added.Add(new(mod, name, key, hash, attribute));
        byKey[key] = role;
        byLooseKey.TryAdd(key, role);
        byHash[hash] = role;
        all = all.Append(role).ToArray();
        Version++;
        return role;
    }

    internal static bool IsWord(string text) => !string.IsNullOrEmpty(text) && text.All(c => c < 128 && (char.IsLetterOrDigit(c) || c is '_' or '.' or '-'));

    internal static uint HashOf(string text)
    {
        uint h = 2166136261;
        foreach (var c in text) h = (h ^ c) * 16777619;
        return h;
    }

    private static Added Of(CustomRoles role) => (int)role >= FirstAdded && (int)role - FirstAdded < added.Count ? added[(int)role - FirstAdded] : null;

    public static bool IsAdded(this CustomRoles role) => (int)role >= FirstAdded;

    public static string Key(this CustomRoles role)
        => builtInKeys.TryGetValue(role, out var key) ? key : Of(role)?.Key ?? (role == Unknown ? UnknownKey : ((int)role).ToString());

    public static string Mod(this CustomRoles role) => Of(role)?.Mod ?? Own;

    public static bool Exists(CustomRoles role) => builtInKeys.ContainsKey(role) || Of(role) != null;

    public static bool IsAttribute(this CustomRoles role)
        => role.IsAdded() ? Of(role)?.Attribute == true : role > CustomRoles.StartAddon && role < CustomRoles.MaxAddon;

    public static bool IsStandardMain(this CustomRoles role)
        => role.IsAdded() ? Of(role)?.Attribute == false : role > CustomRoles.NotAssigned && role < CustomRoles.MaxMain;

    public static bool TryParse(string key, out CustomRoles role) => TryParse(key, false, out role);

    public static bool TryParse(string key, bool ignoreCase, out CustomRoles role)
    {
        role = CustomRoles.NotAssigned;
        if (string.IsNullOrEmpty(key)) return false;
        if (key.StartsWith(Own + Separator, StringComparison.Ordinal)) key = key[(Own.Length + 1)..];
        if ((ignoreCase ? byLooseKey : byKey).TryGetValue(key, out var found)) role = found;
        else return false;
        return true;
    }

    public static CustomRoles Parse(string key, bool ignoreCase = false)
        => TryParse(key, ignoreCase, out var role) ? role : throw new ArgumentException($"役職 {key} がありません");

    public static void Write(MessageWriter writer, CustomRoles role)
    {
        if (Of(role) is { } own)
        {
            writer.WritePacked(FirstAdded);
            writer.Write(own.Hash);
        }
        else writer.WritePacked((int)role);
    }

    public static CustomRoles Read(MessageReader reader)
    {
        int value = reader.ReadPackedInt32();
        return value != FirstAdded ? (CustomRoles)value : byHash.TryGetValue(reader.ReadUInt32(), out var role) ? role : Unknown;
    }
}
