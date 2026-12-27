using TownOfHostL.Roles.AddOns.Hamo;
using TownOfHostL.Roles.Core;

namespace TownOfHostL;

public static class HamoExtensions
{
    /// <summary>ほかのインポスターの仲間に数えないか (はぐれ狼などの役職と、属性の一匹狼)</summary>
    public static bool IsLoneImpostor(this PlayerControl pc) => pc.GetCustomRole().IsLoneImpostor() || HamoAddOns.OneWolf.Has(pc);
    /// <summary>本人の画面に出す役職。役職を忘れて能力を使えない間 (アムネシア) は、ただのクルーかインポスター</summary>
    public static CustomRoles GetScreenRole(this PlayerControl pc)
        => HamoAddOns.Amnesia.Forgets(pc.PlayerId) ? HamoAddOns.Amnesia.Shown(pc) : pc.GetCustomRole();
}
