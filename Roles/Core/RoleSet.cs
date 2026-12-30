using System.Collections.Generic;
using System.Linq;
using TownOfHostL.Modules;
using TownOfHostL.Core;
using TownOfHostL.Roles.Core;

namespace TownOfHostL;

public static class RoleSet
{
    private static readonly Dictionary<string, OptionItem> switches = new();
    private static readonly (string id, RoleMods.Mods mod)[] Sources = { (Packs.L, RoleMods.Mods.L), (Packs.Pko, RoleMods.Mods.Pko), (Packs.HM, RoleMods.Mods.HM) };

    public static RoleMods.Mods On
    {
        get
        {
            var on = RoleMods.Mods.None;
            foreach (var (id, mod) in Sources) if (IsOn(id)) on |= mod;
            return on;
        }
    }

    public static bool NoneOn => switches.Count > 0 && !switches.Keys.Any(IsOn);

    public static bool LOn => IsOn(Packs.L);

    /// <summary>TOH-Pko・hamo の役職だけで遊んでいるか (L にもあって能力の違うジャッカルは、L が ON なら L の物)</summary>
    public static bool IsHamo => On is var on && on != RoleMods.Mods.None && (on & RoleMods.Mods.L) == 0;

    public static bool Has(CustomRoles role)
    {
        if (switches.Count == 0 || Modules.CraftAddOns.Is(role) || Modules.CraftRoles.Is(role)) return true;
        if (role is >= CustomRoles.Extra001 and <= CustomRoles.Extra200) return Packs.OwnerOf(role) is { } pack && IsOn(pack.Id);
        return (RoleMods.Of(role) & On) != 0 || RoleCatalog.Get(role).Has(RoleFlags.Vanilla);
    }

    public static string PackFor(CustomRoles[] roles) => Sources.Where(s => Packs.IsLoaded(s.id)).Select(s => (s.id, n: roles.Count(r => (RoleMods.Of(r) & s.mod) != 0))).Where(s => s.n > 0).OrderByDescending(s => s.n).Select(s => s.id).FirstOrDefault();
    public static int CountOf(string pack) => Sources.Where(s => s.id == pack).Select(s => RoleMods.CountOf(s.mod)).FirstOrDefault();

    public static bool IsHamoOnly(CustomRoles role) => (RoleMods.Of(role) & RoleMods.Mods.L) == 0;

    public static string NameMark(string key)
    {
        var mark = key switch
        {
            "Spectre" or "Psychic" => "(L)",
            "Fox" or "Medium" or "GhostGuardianAngel" or "GhostInfluencer" => "(hamo)",
            _ => null,
        };
        return mark != null && switches.Count > 0 && LOn && !IsHamo && On != RoleMods.Mods.L ? mark : null;
    }

    public static IEnumerable<(string name, string color)> PackTags(CustomRoles role)
    {
        if (Modules.CraftRoles.Is(role)) return Enumerable.Empty<(string, string)>();
        if (Packs.OwnerOf(role) is { } extra) return new[] { (PackShop.NameOf(extra.Id), "#ffd166") };
        if (RoleCatalog.Get(role).Has(RoleFlags.Vanilla)) return Enumerable.Empty<(string, string)>();
        var mine = RoleMods.Of(role);
        return Sources.Where(s => (s.mod & mine) != 0).Select(s => (s.id == Packs.HM ? "hamo" : s.id, ColorOf(s.id)));
    }

    /// <summary>その役職が入っている役職パックの名前を全部 (「TOH-L・TOH-Pko」など)。本編の役職は空</summary>
    public static string PackNames(CustomRoles role)
    {
        if (Modules.CraftRoles.Is(role)) return "";
        if (Packs.OwnerOf(role) is { } extra) return $"<color=#ffd166>{PackShop.NameOf(extra.Id)}</color>";
        if (RoleCatalog.Get(role).Has(RoleFlags.Vanilla)) return "";
        var mine = RoleMods.Of(role);
        return string.Join("・", Sources.Where(s => (s.mod & mine) != 0).Select(s => $"<color={ColorOf(s.id)}>TOH-{(s.id == Packs.HM ? "hamo" : s.id)}</color>"));
    }

    /// <summary>役職の説明に足す「パック: TOH-L・TOH-Pko」の行。本編の役職は空</summary>
    public static string PackLine(CustomRoles role) => PackNames(role) is { Length: > 0 } names ? string.Format(Translator.GetString("Packs.InPacks"), names) : "";

    public static string OriginTag(CustomRoles role, bool small = false)
    {
        if (Packs.OwnerOf(role) is { } extra)
        {
            var name = PackShop.NameOf(extra.Id);
            return $"<color=#ffd166>{(small ? "+" : name.Length > 10 ? name[..10] + "…" : name)}</color>";
        }
        if (switches.Count == 0 || RoleCatalog.Get(role).Has(RoleFlags.Vanilla)) return "";
        var mine = RoleMods.Of(role);
        var tags = Sources.Where(s => (s.mod & mine) != 0).Select(s => TagOf(s.id, small)).ToArray();
        return string.Join(small ? " " : "・", tags);
    }

    private static string TagOf(string id, bool small) => id switch
    {
        Packs.L => $"<color={ColorOf(id)}>L</color>",
        Packs.Pko => $"<color={ColorOf(id)}>{(small ? "P" : "Pko")}</color>",
        _ => $"<color={ColorOf(id)}>{(small ? "hm" : "hamo")}</color>",
    };

    private static string ColorOf(string id) => id switch { Packs.L => "#7fb4ff", Packs.Pko => "#ffb066", _ => "#fb85ff" };

    public static string TextKey(string key) => key == "JackalInfoLong" && IsHamo ? "JackalHamoInfoLong" : key;

    public static void Setup()
    {
        switches.Clear();
        foreach (var (id, _) in Sources) switches[id] = Make("UsePack" + id, id);
        foreach (var pack in Packs.Extras.Where(p => p.State == Packs.State.Loaded && p.Kind == Packs.Kind.Role).OrderBy(p => p.Id, System.StringComparer.Ordinal))
        {
            var option = Make("UsePackExtra", pack.Id).SetKeyName("UsePack." + pack.Id);
            option.ReplacementDictionary = new() { { "%pack%", PackShop.NameOf(pack.Id) } };
            switches[pack.Id] = option;
        }
    }

    private static OptionItem Make(string key, string pack)
    {
        var option = BooleanOptionItem.Create(key, true, TabGroup.ModMainSettings, false)
            .SetHeader(pack == Packs.L)
            .SetGameMode(CustomGameMode.All)
            .SetEnabled(() => Packs.IsLoaded(pack));
        option.RegisterUpdateValueEvent((_, _) => GameSettingMenuPatch.Restyle());
        return option;
    }

    public static bool IsSwitch(OptionItem option) => switches.ContainsValue(option);
    public static IEnumerable<string> Switches => switches.Keys;

    public static bool IsOn(string pack) => Packs.IsLoaded(pack) && OptionOf(pack)?.GetBool() != false;
    public static OptionItem OptionOf(string pack) => switches.GetValueOrDefault(pack);

    public static void Set(string pack, bool on)
    {
        var option = OptionOf(pack);
        if (option == null || option.GetBool() == on) return;
        option.SetValue(on ? 1 : 0);
    }
}
