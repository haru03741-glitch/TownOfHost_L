using System;
using System.Collections.Generic;
using System.Linq;
using AmongUs.GameOptions;
using TownOfHostL.Core.Win;
using TownOfHostL.Roles.Core;
using UnityEngine;

namespace TownOfHostL.Modules;

public static class RoleMoves
{
    private const int Slots = 10, Members = 8, FirstTeam = 9000;
    private static OptionItem moveOn, teamOn;
    private static readonly List<(FilterOptionItem role, OptionItem to)> moves = new();
    private static readonly List<(OptionItem on, OptionItem color, OptionItem know, OptionItem kill, List<FilterOptionItem> members)> teams = new();
    private static readonly Dictionary<CustomRoles, int> side = new();

    public static void SetupCustomOption()
    {
        moves.Clear();
        teams.Clear();
        moveOn = Craft.Toggle("RoleMove", false);
        for (int i = 1; i <= Slots; i++)
        {
            int n = i;
            var role = Craft.Pick("RoleMoveRole", $"RoleMoveRole{i}", moveOn);
            role.SetOptionName(() => Craft.Label("RoleMoveRole", n));
            moves.Add((role, Craft.Choice("RoleMoveTo", new[] { "RoleMove.Crew", "RoleMove.Impostor" }, 0, role, $"RoleMoveTo{i}")));
        }
        teamOn = Craft.Toggle("CraftTeams", false);
        for (int i = 1; i <= Craft.Teams; i++)
        {
            int n = i;
            var on = Craft.Toggle("CraftTeam", false, teamOn, $"CraftTeam{i}");
            on.SetOptionName(() => Craft.Label("CraftTeam", n, $"team{n}"));
            var color = Craft.ColorOf("CraftTeamColor", (i * 4 + 1) % 12, on, $"CraftTeamColor{i}");
            var members = new List<FilterOptionItem>();
            for (int k = 1; k <= Members; k++) members.Add(Craft.Pick("CraftTeamMember", $"CraftTeamMember{i}_{k}", on));
            FilterOptionItem.LinkCollapsed(", ", "CraftTeam.Hint", members.ToArray());
            var know = Craft.Toggle("CraftTeamKnow", true, on, $"CraftTeamKnow{i}");
            var kill = Craft.Toggle("CraftTeamKill", false, on, $"CraftTeamKill{i}");
            teams.Add((on, color, know, kill, members));
        }
    }

    public static void Clear() => side.Clear();

    public static void Apply()
    {
        if (moveOn.GetBool())
            foreach (var (role, to) in moves)
                if (role.GetRole() is var r && r != CustomRoles.NotAssigned) Move(r, to.GetValue() == 0 ? -1 : 0);
        if (teamOn.GetBool())
            for (int i = 0; i < teams.Count; i++)
                if (teams[i].on.GetBool())
                    foreach (var m in teams[i].members)
                        if (m.GetRole() is var r && r != CustomRoles.NotAssigned) Move(r, i + 1);
    }

    private static void Move(CustomRoles role, int to)
    {
        if (role.GetRoleInfo() is not { } info || info.CustomRoleType == CustomRoleTypes.Unit || side.ContainsKey(role) || !RoleSet.Has(role)) return;
        if (to == -1 && info.CustomRoleType == CustomRoleTypes.Crewmate || to == 0 && info.CustomRoleType == CustomRoleTypes.Impostor) return;
        Craft.Keep(info);
        var basis = info.BaseRoleType;
        bool killer = info.IsDesyncImpostor || Craft.IsKillerBase(basis());
        switch (to)
        {
            case -1:
                info.CustomRoleType = CustomRoleTypes.Crewmate;
                info.CountType = CountTypes.Crew;
                info.IsDesyncImpostor = killer;
                info.SetIntro(null, killer, false);
                break;
            case 0:
                info.CustomRoleType = CustomRoleTypes.Impostor;
                info.CountType = CountTypes.Impostor;
                info.IsDesyncImpostor = false;
                info.SetIntro(null, false, false);
                if (!Craft.IsKillerBase(basis())) info.BaseRoleType = () => RoleTypes.Impostor;
                break;
            default:
                info.CustomRoleType = CustomRoleTypes.Neutral;
                info.CountType = CountTypes.CraftTeam1 + (to - 1);
                info.IsDesyncImpostor = killer;
                info.SetIntro(TeamRole(to), false, false);
                break;
        }
        side[role] = to;
        Logger.Info($"{role.Key()} の陣営を {to} へ", "RoleMoves");
    }

    public static CustomRoles TeamRole(int team) => (CustomRoles)(FirstTeam + team);
    public static bool IsTeamRole(CustomRoles role) => (int)role is > FirstTeam and <= FirstTeam + Craft.Teams;
    public static string TeamName(CustomRoles role) => Craft.NameOf("team", (int)role - FirstTeam);
    public static string TeamCode(CustomRoles role) => Craft.Code(teams[(int)role - FirstTeam - 1].color);

    public static bool Moved(CustomRoles role) => side.Count > 0 && side.ContainsKey(role);
    public static bool ToCrew(CustomRoles role) => side.Count > 0 && side.TryGetValue(role, out int s) && s < 0;
    public static string Tail(CustomRoles role)
    {
        if (side.Count == 0 || !side.TryGetValue(role, out int to)) return "";
        var (name, color) = to switch
        {
            -1 => (Translator.GetString("RoleMove.Crew"), "#8cffff"),
            0 => (Translator.GetString("RoleMove.Impostor"), "#ff1919"),
            _ => (Craft.NameOf("team", to), Craft.Code(teams[to - 1].color)),
        };
        return $"<size=70%><color={color}>({name})</color></size>";
    }
    public static bool ToImpostor(CustomRoles role) => side.Count > 0 && side.TryGetValue(role, out int s) && s == 0;
    public static CustomRoleTypes? AssignType(CustomRoles role) => Moved(role) ? role.GetRoleInfo().CustomRoleType : null;
    private static int TeamOf(PlayerControl pc) => side.Count > 0 && pc && side.TryGetValue(pc.GetCustomRole(), out int s) ? s : -1;

    public static bool StopsKill(PlayerControl killer, PlayerControl target)
        => TeamOf(killer) is > 0 and var t && killer.PlayerId != target.PlayerId && TeamOf(target) == t && !teams[t - 1].kill.GetBool();
    public static bool Knows(PlayerControl seer, PlayerControl target)
        => TeamOf(seer) is > 0 and var t && TeamOf(target) == t && teams[t - 1].know.GetBool();

    public static IEnumerable<KillingFaction> Factions()
        => Enumerable.Range(1, Craft.Teams).Select(i => new KillingFaction(CountTypes.CraftTeam1 + (i - 1), (CustomWinner)TeamRole(i), 9000 + i));

    public static bool TryTranslate(ref CustomWinner winner)
    {
        if (side.Count == 0 || !side.TryGetValue((CustomRoles)winner, out int to)) return true;
        var w = winner;
        if (winner is CustomWinner.Crewmate or CustomWinner.Impostor || CustomRoleManager.AllRolesInfo.Values.Any(i => i.KillingFaction?.Winner == w && !Moved(i.RoleName))) return true;
        if (to <= 0) return false;
        winner = (CustomWinner)TeamRole(to);
        return true;
    }

    public static void Settle()
    {
        if (side.Count == 0 || CustomWinnerHolder.WinnerTeam is CustomWinner.Draw or CustomWinner.None or CustomWinner.Default) return;
        foreach (var pc in Main.AllPlayerControls)
        {
            var role = pc.GetCustomRole();
            if (!side.TryGetValue(role, out int to)) continue;
            var mine = to switch { -1 => CustomWinner.Crewmate, 0 => CustomWinner.Impostor, _ => (CustomWinner)TeamRole(to) };
            CustomWinnerHolder.AdditionalWinnerRoles.Remove(role);
            if (CustomWinnerHolder.WinnerTeam == mine) CustomWinnerHolder.WinnerIds.Add(pc.PlayerId);
            else if (!pc.IsLovers())
            {
                CustomWinnerHolder.WinnerIds.Remove(pc.PlayerId);
                CustomWinnerHolder.CantWinPlayerIds.Add(pc.PlayerId);
            }
        }
    }
}
