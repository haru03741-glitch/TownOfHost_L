using TownOfHostL.Roles.AddOns.Hamo;
using TownOfHostL.Roles.Core;

namespace TownOfHostL;

public static class HamoExtensions
{
    public static bool IsLoneImpostor(this PlayerControl pc) => pc.GetCustomRole().IsLoneImpostor() || HamoAddOns.OneWolf.Has(pc);
    public static CustomRoles GetScreenRole(this PlayerControl pc)
        => HamoAddOns.Amnesia.Forgets(pc.PlayerId) ? HamoAddOns.Amnesia.Shown(pc) : pc.GetCustomRole();
}
