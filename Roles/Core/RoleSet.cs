using System.Collections.Generic;
using System.Linq;
using TownOfHostL.Modules;
using TownOfHostL.Core;
using TownOfHostL.Roles.Core;

namespace TownOfHostL;

/// <summary>
/// 今使える役職の決まり。入れてある役職パック (Modules/Packs.cs) のうち、ホストが ON にした物の役職だけを出す。
/// OFF のパックの役職は、設定を残したまま出現率を 0 と見て、一覧にも出さない
/// </summary>
public static class RoleSet
{
    // パックの ID → ON/OFF の設定
    private static readonly Dictionary<string, OptionItem> switches = new();
    // 公式の役職パックと、その役職が居た MOD の印
    private static readonly (string id, RoleMods.Mods mod)[] Sources = { (Packs.L, RoleMods.Mods.L), (Packs.Pko, RoleMods.Mods.Pko), (Packs.HM, RoleMods.Mods.HM) };

    /// <summary>ON になっている公式の役職パック</summary>
    public static RoleMods.Mods On
    {
        get
        {
            var on = RoleMods.Mods.None;
            foreach (var (id, mod) in Sources) if (IsOn(id)) on |= mod;
            return on;
        }
    }

    public static bool LOn => IsOn(Packs.L);

    /// <summary>TOH-Pko・hamo の役職だけで遊んでいるか (L にもあって能力の違うジャッカルは、L が ON なら L の物)</summary>
    public static bool IsHamo => On is var on && on != RoleMods.Mods.None && (on & RoleMods.Mods.L) == 0;

    /// <summary>今使える役職か (設定を作っている間は全部)</summary>
    public static bool Has(CustomRoles role)
    {
        if (switches.Count == 0) return true;
        if (role is >= CustomRoles.Extra001 and <= CustomRoles.Extra200) return Packs.OwnerOf(role) is { } pack && IsOn(pack.Id);
        return (RoleMods.Of(role) & On) != 0 || RoleCatalog.Get(role).Has(RoleFlags.Vanilla);
    }

    /// <summary>これらの役職を一番多く持つ、入れてある役職パック。どれも持っていなければ null</summary>
    public static string PackFor(CustomRoles[] roles) => Sources.Where(s => Packs.IsLoaded(s.id)).Select(s => (s.id, n: roles.Count(r => (RoleMods.Of(r) & s.mod) != 0))).Where(s => s.n > 0).OrderByDescending(s => s.n).Select(s => s.id).FirstOrDefault();
    /// <summary>公式の役職パックに入っている役職の数 (本編の役職と印だけの物は数えない)</summary>
    public static int CountOf(string pack) => Sources.Where(s => s.id == pack).Select(s => RoleMods.CountOf(s.mod)).FirstOrDefault();

    /// <summary>TOH-L には無かった役職か</summary>
    public static bool IsHamoOnly(CustomRoles role) => (RoleMods.Of(role) & RoleMods.Mods.L) == 0;

    /// <summary>L とほかの MOD の両方が ON の時だけ、同じ名前で中身の違う役職の名前に付ける印。無ければ null</summary>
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

    /// <summary>その役職が入っている役職パックの短い名前と色</summary>
    public static IEnumerable<(string name, string color)> PackTags(CustomRoles role)
    {
        if (Packs.OwnerOf(role) is { } extra) return new[] { (PackShop.NameOf(extra.Id), "#ffd166") };
        if (RoleCatalog.Get(role).Has(RoleFlags.Vanilla)) return Enumerable.Empty<(string, string)>();
        var mine = RoleMods.Of(role);
        return Sources.Where(s => (s.mod & mine) != 0).Select(s => (s.id == Packs.HM ? "hamo" : s.id, ColorOf(s.id)));
    }

    /// <summary>その役職が入っている役職パックの名前を全部 (「TOH-L・TOH-Pko」など)。本編の役職は空</summary>
    public static string PackNames(CustomRoles role)
    {
        if (Packs.OwnerOf(role) is { } extra) return $"<color=#ffd166>{PackShop.NameOf(extra.Id)}</color>";
        if (RoleCatalog.Get(role).Has(RoleFlags.Vanilla)) return "";
        var mine = RoleMods.Of(role);
        return string.Join("・", Sources.Where(s => (s.mod & mine) != 0).Select(s => $"<color={ColorOf(s.id)}>TOH-{(s.id == Packs.HM ? "hamo" : s.id)}</color>"));
    }

    /// <summary>役職の説明に足す「パック: TOH-L・TOH-Pko」の行。本編の役職は空</summary>
    public static string PackLine(CustomRoles role) => PackNames(role) is { Length: > 0 } names ? string.Format(Translator.GetString("Packs.InPacks"), names) : "";

    /// <summary>どの役職パックに入っているかの小さな札 (L・Pko・hamo・ほかの人のパックの名前)。本編の役職は空</summary>
    /// <param name="small">カード用の短い形 (L・Pk・hm・全)</param>
    public static string OriginTag(CustomRoles role, bool small = false)
    {
        if (Packs.OwnerOf(role) is { } extra)
        {
            var name = PackShop.NameOf(extra.Id);
            return $"<color=#ffd166>{(small ? "+" : name.Length > 10 ? name[..10] + "…" : name)}</color>";
        }
        if (switches.Count == 0 || RoleCatalog.Get(role).Has(RoleFlags.Vanilla)) return "";
        var mine = RoleMods.Of(role);
        if (small && mine == RoleMods.Mods.All) return $"<color=#a9b1bd>{Translator.GetString("Packs.BothShort")}</color>";
        var tags = Sources.Where(s => (s.mod & mine) != 0).Select(s => TagOf(s.id, small)).ToArray();
        return string.Join("・", tags);
    }

    private static string TagOf(string id, bool small) => id switch
    {
        Packs.L => $"<color={ColorOf(id)}>L</color>",
        Packs.Pko => $"<color={ColorOf(id)}>{(small ? "Pk" : "Pko")}</color>",
        _ => $"<color={ColorOf(id)}>{(small ? "hm" : "hamo")}</color>",
    };

    private static string ColorOf(string id) => id switch { Packs.L => "#7fb4ff", Packs.Pko => "#ffb066", _ => "#fb85ff" };

    /// <summary>組で文の違う役職の訳のキー (ジャッカルだけ、組で能力が違う)</summary>
    public static string TextKey(string key) => key == "JackalInfoLong" && IsHamo ? "JackalHamoInfoLong" : key;

    public static void Setup()
    {
        switches.Clear();
        foreach (var (id, _) in Sources) switches[id] = Make("UsePack" + id, id);
        // ほかの人のパック。名前はパックごとに違うので、キーだけ決めて表示は置き換える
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
        // 開いている設定画面を今の役職で組み直す (役職の辞典は、次に描く時に自分で気付く)
        option.RegisterUpdateValueEvent((_, _) => GameSettingMenuPatch.Restyle());
        return option;
    }

    /// <summary>役職パックの ON/OFF の設定か</summary>
    public static bool IsSwitch(OptionItem option) => switches.ContainsValue(option);
    /// <summary>ON/OFF を替えられる役職パックの ID</summary>
    public static IEnumerable<string> Switches => switches.Keys;

    public static bool IsOn(string pack) => Packs.IsLoaded(pack) && OptionOf(pack)?.GetBool() != false;
    public static OptionItem OptionOf(string pack) => switches.GetValueOrDefault(pack);

    /// <summary>パックの ON/OFF を替える (ホストだけ)</summary>
    public static void Set(string pack, bool on)
    {
        var option = OptionOf(pack);
        if (option == null || option.GetBool() == on) return;
        option.SetValue(on ? 1 : 0);
    }
}
