using TownOfHostL.Roles.AddOns.Hamo;
using TownOfHostL.Roles.Core;
using TownOfHostL.Roles.Core.Interfaces;

namespace TownOfHostL;

public static class HamoExtensions
{
    public static bool IsLoneImpostor(this PlayerControl pc) => pc.GetCustomRole().IsLoneImpostor() || HamoAddOns.OneWolf.Has(pc) || pc.IsUnaware();
    public static bool IsUnaware(this PlayerControl pc) => pc.GetRoleClass() is IUnaware { Unaware: true };
    public static CustomRoles GetScreenRole(this PlayerControl pc)
        => HamoAddOns.Amnesia.Forgets(pc.PlayerId) ? HamoAddOns.Amnesia.Shown(pc) : pc.IsUnaware() ? CustomRoles.Crewmate : pc.GetCustomRole();
}
