using TownOfHostL.Modules;
using System;
using System.Collections.Generic;
using System.Linq;
using TownOfHostL.Roles.Core;
using TownOfHostL.Roles.Core.Interfaces;

namespace TownOfHostL.Roles.AddOns.Common;

public static class LAddOnAssign
{
    public static void AssignAll(List<PlayerControl> players)
    {
        if (players == null || players.Count == 0) return;
        try
        {
            Minimum.Assign(players);
            Locker.Assign(players);
            MechanicalDeafness.Assign(players);
            Suspect.Assign(players);
            MagicBarrier.Assign(players);
            Bipolar.Assign(players);
            Exposure.Assign(players);
            Mistletoe.Assign(players);
            BountyGuesser.Assign(players);
            Hamo.HamoAddOns.AssignAll(players);
        }
        catch (Exception ex) { Logger.Exception(ex, nameof(LAddOnAssign)); }
    }

    public static List<PlayerControl> Pick(CustomRoles role, List<PlayerControl> players, Func<PlayerControl, bool> canHave)
    {
        var count = role.GetRealCount();
        var result = new List<PlayerControl>();
        if (count <= 0) return result;
        var list = players.Where(pc => pc != null && !pc.Is(role) && canHave(pc)).ToList();
        var rnd = IRandom.Instance;
        while (result.Count < count && list.Count > 0)
        {
            var p = list[rnd.Next(list.Count)];
            list.Remove(p);
            result.Add(p);
        }
        return result;
    }

    public static void Give(PlayerControl pc, CustomRoles role, bool visible)
    {
        if (visible) PlayerState.GetByPlayerId(pc.PlayerId).SetSubRole(role);
        Logger.Info($"属性設定:{pc?.Data?.PlayerName} = {pc.GetCustomRole().Key()} + {role.Key()}{(visible ? "" : " (自覚なし)")}", "AssignSubRoles");
    }

    public static int TeamOf(PlayerControl pc)
    {
        var role = pc.GetCustomRole();
        if (role.IsImpostorTeam()) return 1;
        if (role.IsNeutral()) return 2;
        return 0;
    }

    public static bool CanVent(PlayerControl pc)
        => pc.CanUseImpostorVentButton() || pc.GetCustomRole().GetRoleTypes() == AmongUs.GameOptions.RoleTypes.Engineer;

    public static bool IsKillingTeam(PlayerControl pc)
    {
        if (pc.RoleAs<IKiller>() is not IKiller killer || !killer.CanKill) return false;
        return pc.Is(CustomRoleTypes.Impostor) || pc.Is(CustomRoleTypes.Neutral);
    }
}
