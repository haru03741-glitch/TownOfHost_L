using System.Collections.Generic;
using UnityEngine;

using TownOfHostL;
using TownOfHostL.Roles.Core;
using TownOfHostL.Roles.AddOns;

namespace TownOfHostL.Core;

public sealed class RoleDef
{
    public readonly CustomRoles Role;
    public readonly CustomRoleTypes Team;
    public readonly RoleFlags Flags;
    public readonly SimpleRoleInfo Info;
    public readonly string ColorCode;
    public readonly Color Color;
    public readonly bool HasColor;

    public RoleDef(CustomRoles role, CustomRoleTypes team, RoleFlags flags, SimpleRoleInfo info, string colorCode)
    {
        Role = role;
        Team = team;
        Flags = flags;
        Info = info;
        ColorCode = colorCode;
        HasColor = TownOfHostL.Platform.HtmlColor.TryParse(colorCode, out Color);
    }
    public bool Has(RoleFlags flags) => (Flags & flags) != 0;
}

public static class RoleCatalog
{
    private const CustomRoleTypes Crew = CustomRoleTypes.Crewmate;

    private static readonly (CustomRoles role, CustomRoleTypes team, string color, RoleFlags flags)[] Unclassed =
    {
        (CustomRoles.NotAssigned, Crew, "#ffffff", RoleFlags.None),
        (CustomRoles.GM, Crew, "#ff5b70", RoleFlags.NoTasks | RoleFlags.Spectator | RoleFlags.DontShowOption | RoleFlags.NoComingOutOption),
        (CustomRoles.Phantom, Crew, null, RoleFlags.Vanilla | RoleFlags.NoComingOutOption),
        (CustomRoles.Tracker, Crew, null, RoleFlags.Vanilla | RoleFlags.NoComingOutOption),
        (CustomRoles.SKMadmate, CustomRoleTypes.Madmate, "#ff1919", RoleFlags.DontShowOption | RoleFlags.FakeTasksLabel | RoleFlags.NoTasks),

        (CustomRoles.Archenemy, Crew, "#ff6347", RoleFlags.FirstWriteAddOn | RoleFlags.TasksNotCountedForWin | RoleFlags.NoTeamWin),

        (CustomRoles.HASFox, CustomRoleTypes.Neutral, "#e478ff", RoleFlags.NoTasks | RoleFlags.NotCounted),
        (CustomRoles.HASTroll, CustomRoleTypes.Neutral, "#00ff00", RoleFlags.NoTasks | RoleFlags.NotCounted),
        (CustomRoles.HASPortalMaker, CustomRoleTypes.Crewmate, "#9b5cff", RoleFlags.NoTasks | RoleFlags.NotCounted),
        (CustomRoles.HASMimic, CustomRoleTypes.Crewmate, "#ff8a3d", RoleFlags.NoTasks | RoleFlags.NotCounted),

        // タスクバトル (TownOfHost-K が元・TownOfHost-hamo 経由)
        (CustomRoles.TaskPlayerB, Crew, "#87cffa", RoleFlags.None),

        (CustomRoles.CCRedLeader, CustomRoleTypes.Impostor, "#ff0000", RoleFlags.CCLeader),
        (CustomRoles.CCBlueLeader, Crew, "#00b4eb", RoleFlags.CCLeader),
        (CustomRoles.CCYellowLeader, Crew, "#f8cd46", RoleFlags.CCLeader),
        (CustomRoles.CCNoCat, Crew, "#696969", RoleFlags.CCNoCat),
        (CustomRoles.CCRedCat, Crew, "#ff0000", RoleFlags.CCColorCat),
        (CustomRoles.CCBlueCat, Crew, "#00b4eb", RoleFlags.CCColorCat),
        (CustomRoles.CCYellowCat, Crew, "#f8cd46", RoleFlags.CCColorCat),
    };

    private const int Offset = 1;
    private static readonly int Size = (int)CustomRoles.MaxAddon + Offset + 1;
    private static RoleDef[] defs;
    private static readonly Dictionary<CustomRoles, RoleDef> outside = new();
    private static readonly Dictionary<CustomRoles, (CustomRoleTypes team, string color, RoleFlags flags)> unclassedMap = BuildUnclassedMap();

    public static void Build()
    {
        var table = new RoleDef[Size];
        for (int i = 0; i < Size; i++)
            table[i] = Compose((CustomRoles)(i - Offset));
        defs = table;
        outside.Clear();
        foreach (var role in RoleIds.All) if (role.IsAdded()) outside[role] = Compose(role);
        CustomRolesHelper.Refresh();
    }

    public static bool IsKnown(CustomRoles role) => role.GetRoleInfo() != null || AddOnList.Get(role) != null || unclassedMap.ContainsKey(role);

    public static RoleDef Get(CustomRoles role)
    {
        var table = defs;
        int i = (int)role + Offset;
        if (table == null) return Compose(role);
        if ((uint)i < (uint)table.Length) return table[i];
        if (!outside.TryGetValue(role, out var def)) outside[role] = def = Compose(role);
        return def;
    }

    private static RoleDef Compose(CustomRoles role)
    {
        if (Modules.RoleMoves.IsTeamRole(role)) return new RoleDef(role, CustomRoleTypes.Neutral, RoleFlags.None, null, Modules.RoleMoves.TeamCode(role));
        var info = role.GetRoleInfo();
        var addOn = AddOnList.Get(role);
        var hasUnclassed = unclassedMap.TryGetValue(role, out var u);

        var team = info?.CustomRoleType ?? (hasUnclassed ? u.team : Crew);
        var flags = (info?.Flags ?? RoleFlags.None) | (addOn?.Flags ?? RoleFlags.None) | (hasUnclassed ? u.flags : RoleFlags.None);
        var color = (Modules.CraftAddOns.Is(role) && defs != null ? Modules.CraftAddOns.CodeOf(role) : addOn?.ColorCode) ?? (hasUnclassed && u.color != null ? u.color : info?.RoleColorCode);
        return new RoleDef(role, team, flags, info, color);
    }

    private static Dictionary<CustomRoles, (CustomRoleTypes, string, RoleFlags)> BuildUnclassedMap()
    {
        var map = new Dictionary<CustomRoles, (CustomRoleTypes, string, RoleFlags)>(Unclassed.Length);
        foreach (var (role, team, color, flags) in Unclassed)
            map.Add(role, (team, color, flags));
        return map;
    }
}
