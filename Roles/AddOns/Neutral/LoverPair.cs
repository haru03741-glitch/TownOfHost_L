using System;
using System.Collections.Generic;
using System.Linq;

using TownOfHostL.Attributes;
using TownOfHostL.Core.Win;
using TownOfHostL.Roles.Core.Interfaces;
using TownOfHostL.Roles.Core;
using TownOfHostL.Roles.Neutral;

namespace TownOfHostL.Roles.AddOns.Common;

public sealed class LoverPair
{
    public static readonly LoverPair Madonna = new(CustomRoles.MadonnaLovers, CustomWinner.MadonnaLovers, "#f09199",
        () => Roles.Neutral.Madonna.MadonnaLoverAddwin, () => Roles.Neutral.Madonna.MaLoversSolowin3players, () => Roles.Neutral.Madonna.IsKnowRole);
    public static readonly LoverPair Cupid = new(CustomRoles.CupidLovers, CustomWinner.CupidLovers, "#f09199",
        () => Roles.Neutral.Cupid.CupidLoverAddwin, () => Roles.Neutral.Cupid.CuLoversSolowin3players, () => Roles.Neutral.Cupid.IsKnowRole);
    // 始めに 2 人へ配る色ちがいの恋人と、片思い (TownOfHost-hamo の ColorLovers・OneLove)
    public static readonly LoverPair[] Colors =
    {
        new(CustomRoles.RedLovers, CustomWinner.RedLovers, "#d70035"),
        new(CustomRoles.YellowLovers, CustomWinner.YellowLovers, "#fac559"),
        new(CustomRoles.BlueLovers, CustomWinner.BlueLovers, "#6c9bd2"),
        new(CustomRoles.GreenLovers, CustomWinner.GreenLovers, "#00885a"),
        new(CustomRoles.WhiteLovers, CustomWinner.WhiteLovers, "#fdede4"),
        new(CustomRoles.PurpleLovers, CustomWinner.PurpleLovers, "#af0082"),
        new(CustomRoles.OneLove, CustomWinner.OneLove, "#ff7961"),
    };
    public static readonly LoverPair[] All = [Madonna, Cupid, .. Colors];

    public readonly CustomRoles Role;
    public readonly AddOnInfo Info;
    public readonly List<byte> Members = new(2);
    private readonly CustomWinner winner;
    private readonly System.Func<OptionItem> addWin, soloWinAt3;
    private readonly System.Func<bool> knowsRole;
    private bool followed;

    private OptionItem optionSeesRole, optionAddWin, optionThree, optionFixed, optionMutual;
    private readonly FilterOptionItem[] optionRoles = new FilterOptionItem[2];
    private Dictionary<CustomRoleTypes, OptionItem> optionTeams;
    private byte beloved = byte.MaxValue;
    private bool IsOneLove => Role == CustomRoles.OneLove;

    private LoverPair(CustomRoles role, CustomWinner winner, string color)
    {
        Role = role;
        this.winner = winner;
        addWin = () => optionAddWin;
        soloWinAt3 = () => optionThree;
        knowsRole = () => optionSeesRole?.GetBool() ?? false;
        Info = new(role, AddOnGroup.Neutral, color,
            setupOptions: SetupOptions,
            onAdd: Add,
            flags: RoleFlags.FirstWriteAddOn | RoleFlags.Pair | RoleFlags.TasksNotCountedForWin | RoleFlags.NoTeamWin | RoleFlags.NeedsSeenNames,
            win: new(SoloWinTier.Pair, winner, CheckSoloWin, CheckAdditionalWin));
    }

    private void SetupOptions()
    {
        Options.SetupRoleOptions(TabGroup.Addons, Role, (1, 1, 1));
        var parent = Options.CustomRoleSpawnChances[Role];
        OptionItem Bool(string name) => BooleanOptionItem.Create(name, false, TabGroup.Addons, false).SetParent(parent);
        optionFixed = Bool("FixedRole");
        for (int i = 0; i < 2; i++)
        {
            var o = new FilterOptionItem($"LoversRole{i + 1}", 0, TabGroup.Addons, false, true, true, true, true, notassing: () => NotLovers);
            o.SetParent(optionFixed);
            optionRoles[i] = o;
        }
        optionTeams = Hamo.HamoAddOn.TeamSwitches(parent);
        foreach (var o in optionTeams.Values) o.SetEnabled(() => !optionFixed.GetBool());
        if (IsOneLove) optionMutual = IntegerOptionItem.Create("OneLoverLovers", new(0, 100, 2), 20, TabGroup.Addons, false).SetParent(parent).SetValueFormat(OptionFormat.Percent);
        else optionSeesRole = Bool("LoversRole");
        optionAddWin = Bool("LoversRoleAddwin");
        SoloWinOption.Create(TabGroup.Addons, Role, IsOneLove ? 5 : 6);
        optionThree = Bool("LoverSoloWin3players");
    }

    private static readonly CustomRoles[] NotLovers =
    {
        CustomRoles.GM, CustomRoles.Limiter, CustomRoles.Madonna, CustomRoles.Cupid, CustomRoles.King, CustomRoles.Autocrat,
        CustomRoles.Vega, CustomRoles.Altair, CustomRoles.Romeo, CustomRoles.Juliet,
    };

    public static void AssignColors(List<PlayerControl> players)
    {
        foreach (var pair in Colors.OrderBy(p => p.optionFixed.GetBool() ? 0 : 1))
        {
            if (!pair.Role.IsPresent()) continue;
            try { pair.Assign(players); }
            catch (Exception ex) { Logger.Exception(ex, pair.Role.ToString()); }
        }
    }
    private void Assign(List<PlayerControl> players)
    {
        var free = players.Where(pc => !pc.IsLovers() && Array.TrueForAll(All, p => p.beloved != pc.PlayerId) && !NotLovers.Contains(pc.GetCustomRole())).ToList();
        var first = Choose(free, 0);
        if (first == null) return;
        free.Remove(first);
        var second = Choose(free, 1);
        if (second == null) return;
        bool mutual = !IsOneLove || IRandom.Instance.Next(100) < optionMutual.GetInt();
        if (!mutual) beloved = second.PlayerId;
        PlayerState.GetByPlayerId(first.PlayerId).SetSubRole(Role);
        if (mutual) PlayerState.GetByPlayerId(second.PlayerId).SetSubRole(Role);
        else Members.Add(second.PlayerId);
        Logger.Info($"{first.GetNameWithRole()} と {second.GetNameWithRole()} ({(mutual ? "両思い" : "片思い")})", Role.ToString());
    }
    private PlayerControl Choose(List<PlayerControl> free, int slot)
    {
        var role = optionFixed.GetBool() ? optionRoles[slot].GetRole() : CustomRoles.NotAssigned;
        var list = free.Where(pc => optionFixed.GetBool() ? role == CustomRoles.NotAssigned || pc.Is(role) : Hamo.HamoAddOn.AllowsTeam(optionTeams, pc)).ToList();
        return list.Count == 0 ? null : list[IRandom.Instance.Next(list.Count)];
    }

    public static void AddBeloved()
    {
        foreach (var pair in All)
        {
            if (pair.beloved == byte.MaxValue || (CustomWinnerHolder.WinnerTeam != pair.winner && !CustomWinnerHolder.AdditionalWinnerRoles.Contains(pair.Role))) continue;
            CustomWinnerHolder.CantWinPlayerIds.Remove(pair.beloved);
            CustomWinnerHolder.WinnerIds.Add(pair.beloved);
        }
    }

    private LoverPair(CustomRoles role, CustomWinner winner, string color, System.Func<OptionItem> addWin, System.Func<OptionItem> soloWinAt3, System.Func<bool> knowsRole)
    {
        Role = role;
        this.winner = winner;
        this.addWin = addWin;
        this.soloWinAt3 = soloWinAt3;
        this.knowsRole = knowsRole;
        Info = new(role, AddOnGroup.None, color,
            onAdd: Add,
            flags: RoleFlags.FirstWriteAddOn | RoleFlags.DontShowOption | RoleFlags.TasksNotCountedForWin | RoleFlags.NoTeamWin | RoleFlags.NeedsSeenNames,
            win: new(SoloWinTier.Pair, winner, CheckSoloWin, CheckAdditionalWin));
    }

    [GameModuleInitializer]
    public static void Init()
    {
        foreach (var pair in All)
        {
            pair.Members.Clear();
            pair.followed = false;
            pair.beloved = byte.MaxValue;
        }
    }

    private void Add(byte playerId)
    {
        if (!Members.Contains(playerId)) Members.Add(playerId);
        CustomRoleManager.OnPlayerDeadOthers.Add(OnPlayerDead);
        CustomRoleManager.OnPlayerRevivedOthers.Add(OnPlayerRevived);
    }

    private static bool Alive(byte id) => PlayerState.GetByPlayerId(id) is { IsDead: false };
    private bool AllAlive => Members.Count > 0 && Members.TrueForAll(Alive);
    private bool WinsAdditionally => addWin()?.GetBool() ?? false;

    private void OnPlayerRevived(byte _)
    {
        if (AllAlive) followed = false;
    }

    private void OnPlayerDead(byte playerId, CustomDeathReason _) => Follow(playerId, GameStates.IsMeeting);

    public static void OnVotedOut(byte playerId)
    {
        foreach (var pair in All) pair.Follow(playerId, true);
    }

    private void Follow(byte deadId, bool afterMeeting)
    {
        if (!AmongUsClient.Instance.AmHost || followed || !Members.Contains(deadId)) return;
        if (beloved != byte.MaxValue && deadId != beloved) return;
        followed = true;
        var dead = Utils.GetPlayerById(deadId);
        foreach (var id in Members)
        {
            var lover = Utils.GetPlayerById(id);
            if (id == deadId || lover == null || !lover.IsAlive()) continue;
            lover.SetRealKiller(dead);
            if (afterMeeting) MeetingHudPatch.TryAddAfterMeetingDeathPlayers(CustomDeathReason.FollowingSuicide, id);
            else
            {
                PlayerState.GetByPlayerId(id).DeathReason = CustomDeathReason.FollowingSuicide;
                Kill.Suicide(lover);
            }
            Logger.Info($"{dead.GetNameWithRole()} の後を追う: {lover.GetNameWithRole()}", Role.ToString());
        }
    }

    public static void OnDisconnected(byte playerId)
    {
        foreach (var pair in All)
        {
            if (!pair.Members.Contains(playerId)) continue;
            foreach (var id in pair.Members) PlayerState.GetByPlayerId(id)?.RemoveSubRole(pair.Role);
            pair.Members.Clear();
            pair.beloved = byte.MaxValue;
        }
    }

    private bool CheckSoloWin(WinnerResolver.Context ctx, PlayerControl pc)
        => pc.IsAlive() && AllAlive && ctx.Reason != GameOverReason.CrewmatesByTask && !WinsAdditionally;
    private bool CheckAdditionalWin(PlayerControl pc) => pc.IsAlive() && WinsAdditionally;

    public static bool CheckLivingWin()
    {
        foreach (var pair in All)
        {
            if (!pair.AllAlive) continue;
            bool onlyLovers = Main.AllAlivePlayerControls.All(pc => pair.Members.Contains(pc.PlayerId));
            bool lastThree = (pair.soloWinAt3()?.GetBool() ?? false) && Main.AllAlivePlayerControls.Count() <= 3;
            if (!onlyLovers && !lastThree) continue;
            CustomWinnerHolder.ResetAndSetWinner(pair.winner);
            foreach (var id in pair.Members) CustomWinnerHolder.WinnerIds.Add(id);
            return true;
        }
        return false;
    }

    public static List<PlayerControl> MatesOf(PlayerControl pc)
    {
        var pair = Array.Find(All, p => p.beloved == byte.MaxValue && p.Members.Contains(pc.PlayerId));
        return pair?.Members.Select(id => Utils.GetPlayerById(id)).Where(p => p != null && p.IsAlive()).ToList();
    }

    public static string GetMark(PlayerControl seer, PlayerControl seen)
    {
        seen ??= seer;
        foreach (var pair in All)
        {
            if (pair.Members.Count == 0 || !pair.Members.Contains(seen.PlayerId)) continue;
            if (seer.Is(pair.Role) || !seer.IsAlive()) return "♥".Color(Utils.GetRoleColor(pair.Role));
        }
        return "";
    }

    public static bool KnowsRoleOf(PlayerControl seer, PlayerControl seen)
    {
        if (seer.PlayerId == seen.PlayerId) return false;
        foreach (var pair in All)
            if (pair.Members.Contains(seer.PlayerId) && pair.Members.Contains(seen.PlayerId)) return pair.knowsRole();
        return false;
    }
}
