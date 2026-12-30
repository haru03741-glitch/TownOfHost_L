using System;
using System.Collections.Generic;
using System.Linq;
using Hazel;

namespace TownOfHostL.Roles.Core;

/// <summary>
/// 役職の身元の台帳。身元は名前 (本体の役職は「Sheriff」、外から足した役職は「MOD の ID:役職の名前」) で、
/// CustomRoles の値は、起動している間だけ使う札。外から足した役職の値は起動のたびに変わるので、保存や通信に使わない。
/// </summary>
public static class RoleIds
{
    public const string Own = "tohl";
    public const char Separator = ':';

    /// <summary>手元に無い MOD の役職を、ほかの人から受け取った時の札</summary>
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

    /// <summary>本体の役職と、外から足した役職の全部 (区切りの StartAddon なども含む)</summary>
    public static CustomRoles[] All => all;

    /// <summary>役職が足されるたびに増える。役職の一覧を覚えておく側が、作り直すかを見る</summary>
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

    /// <summary>外の役職を台帳に足して、今の起動で使う札を返す。同じ名前なら、前に渡した札を返す</summary>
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

    // 設定の保存のキー (/ #) と、設定の書き出し (; = &) の区切りに使う文字を入れない
    internal static bool IsWord(string text) => !string.IsNullOrEmpty(text) && text.All(c => c < 128 && (char.IsLetterOrDigit(c) || c is '_' or '.' or '-'));

    internal static uint HashOf(string text)
    {
        uint h = 2166136261;
        foreach (var c in text) h = (h ^ c) * 16777619;
        return h;
    }

    private static Added Of(CustomRoles role) => (int)role >= FirstAdded && (int)role - FirstAdded < added.Count ? added[(int)role - FirstAdded] : null;

    public static bool IsAdded(this CustomRoles role) => (int)role >= FirstAdded;

    /// <summary>役職の身元。保存・翻訳のキー・外へ送る名前に使う</summary>
    public static string Key(this CustomRoles role)
        => builtInKeys.TryGetValue(role, out var key) ? key : Of(role)?.Key ?? (role == Unknown ? UnknownKey : ((int)role).ToString());

    /// <summary>どの MOD の役職か。本体の役職は tohl</summary>
    public static string Mod(this CustomRoles role) => Of(role)?.Mod ?? Own;

    public static bool Exists(CustomRoles role) => builtInKeys.ContainsKey(role) || Of(role) != null;

    public static bool IsAttribute(this CustomRoles role)
        => role.IsAdded() ? Of(role)?.Attribute == true : role > CustomRoles.StartAddon && role < CustomRoles.MaxAddon;

    /// <summary>ふつうのモードで配る、属性でない役職</summary>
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

    // 本体の役職は、バージョンの確認が済んだ相手にだけ送るので値のまま。外の役職は値が端末ごとに違うので名前のハッシュで送る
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
