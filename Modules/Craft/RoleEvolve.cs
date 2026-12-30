using System.Collections.Generic;
using TownOfHostL.Roles.Core;
using UnityEngine;

namespace TownOfHostL.Modules;

public static class RoleEvolve
{
    private const int Slots = 6;
    private static OptionItem on;
    private static readonly List<(FilterOptionItem from, FilterOptionItem to, OptionItem when, OptionItem count)> rules = new();
    private static readonly HashSet<(byte, int)> used = new();
    private static float next;

    public static void SetupCustomOption()
    {
        rules.Clear();
        on = Craft.Toggle("RoleEvolve", false);
        for (int i = 1; i <= Slots; i++)
        {
            int n = i;
            var from = Craft.Pick("RoleEvolveFrom", $"RoleEvolveFrom{i}", on);
            var to = Craft.Pick("RoleEvolveTo", $"RoleEvolveTo{i}", on);
            from.SetOptionName(() => Craft.Label("RoleEvolveFrom", n));
            FilterOptionItem.LinkCollapsed(" → ", "RoleEvolve.Hint", from, to);
            var when = Craft.Choice("RoleEvolveWhen", new[] { "RoleEvolve.Tasks", "RoleEvolve.Kills", "RoleEvolve.Meetings", "RoleEvolve.Alive" }, 0, from, $"RoleEvolveWhen{i}");
            rules.Add((from, to, when, Craft.Number("RoleEvolveCount", 1, 15, 2, from, $"RoleEvolveCount{i}").SetEnabled(() => when.GetValue() != 0)));
        }
    }

    public static void Begin()
    {
        used.Clear();
        next = 0f;
    }

    public static void Tick()
    {
        if (on == null || !on.GetBool() || !AmongUsClient.Instance.AmHost || !Craft.Active || Time.time < next || !Main.introDestroyed) return;
        next = Time.time + 0.5f;
        if (GameEndChecker.EndingStarted) return;
        for (int i = 0; i < rules.Count; i++)
        {
            var (from, to, when, count) = rules[i];
            CustomRoles a = from.GetRole(), b = to.GetRole();
            if (a == CustomRoles.NotAssigned || b == CustomRoles.NotAssigned || a == b || !RoleSet.Has(b) || RoleDraft.IsBanned(b)) continue;
            foreach (var pc in Main.AllAlivePlayerControls)
            {
                if (pc.GetCustomRole() != a || used.Contains((pc.PlayerId, i)) || !Met(pc, when.GetValue(), count.GetInt())) continue;
                used.Add((pc.PlayerId, i));
                Logger.Info($"{pc.PlayerId}: {a.Key()} → {b.Key()} (条件 {when.GetValue()})", "RoleEvolve");
                pc.RpcChangeRole(b);
                return;
            }
        }
    }

    private static bool Met(PlayerControl pc, int when, int n)
    {
        var state = PlayerState.GetByPlayerId(pc.PlayerId);
        return when switch
        {
            0 => state.taskState.hasTasks && state.taskState.IsTaskFinished,
            1 => state.GetKillCount(true) >= n,
            2 => MeetingStates.Day - 1 >= n,
            _ => Utils.AllAlivePlayersCount <= n,
        };
    }
}
