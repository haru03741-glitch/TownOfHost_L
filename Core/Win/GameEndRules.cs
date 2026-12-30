using System;
using System.Collections.Generic;
using System.Linq;

using TownOfHostL.Roles.AddOns.Common;
using TownOfHostL.Roles.Core;

namespace TownOfHostL.Core.Win;

public delegate bool GameEndRule(out GameOverReason reason);

public sealed class GameEndRuleSet
{
    private readonly GameEndRule[] rules;
    public GameEndRuleSet(params GameEndRule[] rules) => this.rules = rules;

    public bool Check(out GameOverReason reason)
    {
        reason = GameOverReason.ImpostorsByKill;
        if (CustomWinnerHolder.WinnerTeam != CustomWinner.Default) return false;
        foreach (var rule in rules)
            if (rule(out reason)) return true;
        return false;
    }

    public static readonly GameEndRuleSet Normal = new(GameEndRules.ByLivingPlayers, GameEndRules.ByTask, GameEndRules.BySabotage);
}

public sealed class KillingFaction
{
    public readonly CountTypes CountType;
    public readonly CustomWinner Winner;
    public readonly int Order;
    public readonly CustomRoles[] WinnerRoles;
    public readonly CustomRoles[] AdditionalWinnerRoles;
    public readonly Func<bool> CanWin;
    public readonly Action AddWinners;

    public KillingFaction(CountTypes countType, CustomWinner winner, int order,
        CustomRoles[] winnerRoles = null, CustomRoles[] additionalWinnerRoles = null,
        Func<bool> canWin = null, Action addWinners = null)
    {
        CountType = countType;
        Winner = winner;
        Order = order;
        WinnerRoles = winnerRoles ?? [];
        AdditionalWinnerRoles = additionalWinnerRoles ?? [];
        CanWin = canWin;
        AddWinners = addWinners;
    }
}

public static class GameEndRules
{
    private static readonly KillingFaction ImpostorFaction = new(CountTypes.Impostor, CustomWinner.Impostor, 0);

    public static KillingFaction FactionOf(CountTypes type) => System.Array.Find(KillingFactions, f => f.CountType == type);

    private static KillingFaction[] killingFactions;
    public static void Forget() => killingFactions = null;
    private static KillingFaction[] KillingFactions => killingFactions ??= BuildKillingFactions();

    private static KillingFaction[] BuildKillingFactions()
    {
        var list = new List<KillingFaction> { ImpostorFaction };
        foreach (var info in CustomRoleManager.AllRolesInfo.Values)
        {
            if (info.KillingFaction is not { } faction) continue;
            if (list.Exists(f => f.CountType == faction.CountType))
            {
                Logger.Error($"{faction.CountType.Key()} の陣営が 2 つ宣言されています ({info.RoleName.Key()})", "GameEndRules");
                continue;
            }
            list.Add(faction);
        }
        list.AddRange(Modules.RoleMoves.Factions());
        list.Sort((a, b) => a.Order.CompareTo(b.Order));
        return list.ToArray();
    }

    private static readonly GameEndCounts counts = new();

    private static bool sawKillers;

    public static void ResetForNewGame() => sawKillers = false;

    static bool SafeHook(Func<bool> hook, string tag)
    {
        try { return hook(); }
        catch (Exception ex) { Logger.Exception(ex, tag); return false; }
    }
    private static void CountAlive(GameEndCounts c)
    {
        c.Clear();
        foreach (var pc in Main.AllAlivePlayerControls)
        {
            if (pc.GetRoleClass() is { CountsForGameEnd: false }) continue;
            c[pc.GetCountTypes()]++;
        }
        foreach (var adjust in CustomRoleManager.GameEndCountAdjustersOthers)
        {
            try { adjust(c); }
            catch (Exception ex) { Logger.Exception(ex, "GameEndCountAdjuster"); }
        }
    }

    public static bool ByLivingPlayers(out GameOverReason reason)
    {
        reason = GameOverReason.ImpostorsByKill;
        if (Options.NoGameEndByCount.GetBool()) return false;

        foreach (var hold in CustomRoleManager.GameEndByCountHoldersOthers)
            if (SafeHook(hold, "GameEndByCountHolder")) return false;

        var c = counts;
        CountAlive(c);
        var killers = c.KillerSide;
        var crew = c.CrewSide;

        foreach (var check in CustomRoleManager.InstantWinsOthers)
            if (SafeHook(() => check(counts), "InstantWin")) return true;

        if (killers == 0 && crew == 0)
        {
            CustomWinnerHolder.ResetAndSetWinner(CustomWinner.None);
            return true;
        }
        if (Main.AllAlivePlayerControls.All(p => p.Is(CustomRoles.Lovers)))
        {
            CustomWinnerHolder.ResetAndSetWinner(CustomWinner.Lovers);
            return true;
        }
        if (Roles.AddOns.Common.LoverPair.CheckLivingWin()) return true;
        foreach (var faction in KillingFactions)
        {
            var mine = c[faction.CountType];
            if (killers != mine || crew > mine) continue;
            if (faction.CanWin != null && !SafeHook(faction.CanWin, "KillingFaction.CanWin")) continue;
            CustomWinnerHolder.ResetAndSetWinner(faction.Winner);
            if (faction.Winner != CustomWinner.Impostor) CustomWinnerHolder.WinPriority = System.Math.Max(0, TownOfHostL.WinPriority.Of(faction.Winner));
            foreach (var role in faction.WinnerRoles) CustomWinnerHolder.WinnerRoles.Add(role);
            foreach (var role in faction.AdditionalWinnerRoles) CustomWinnerHolder.AdditionalWinnerRoles.Add(role);
            try { faction.AddWinners?.Invoke(); }
            catch (Exception ex) { Logger.Exception(ex, "KillingFaction.AddWinners"); }
            return true;
        }
        if (killers > 0) sawKillers = true;
        else if (sawKillers || (sawKillers = WereKillersAssigned()))
        {
            reason = GameOverReason.CrewmatesByVote;
            CustomWinnerHolder.ResetAndSetWinner(CustomWinner.Crewmate);
            return true;
        }
        return false;
    }

    private static bool WereKillersAssigned()
    {
        foreach (var state in PlayerState.AllPlayerStates.Values)
            if (GameEndCounts.IsKillerSide(state.CountType)) return true;
        return false;
    }


    public static bool ByTask(out GameOverReason reason)
    {
        reason = GameOverReason.ImpostorsByKill;
        if (Options.NoGameEndByTask.GetBool() || TaskState.InitialTotalTasks == 0) return false;
        foreach (var block in CustomRoleManager.TaskWinBlockersOthers)
            if (SafeHook(block, "TaskWinBlocker")) return false;
        switch (Options.DisableTaskWin.GetValue())
        {
            case 1: return false;
            case 2 when !Main.AllAlivePlayerControls.Any(p => p.Is(CustomRoleTypes.Crewmate)): return false;
        }

        (int vtComp, int vtTotal) = VentEnterTask.TaskWinCountData();
        if (GameData.Instance.TotalTasks + vtTotal <= 0) return false;
        if (GameData.Instance.TotalTasks + vtTotal <= GameData.Instance.CompletedTasks + vtComp)
        {
            reason = GameOverReason.CrewmatesByTask;
            CustomWinnerHolder.ResetAndSetWinner(CustomWinner.Crewmate);
            Logger.Info($"GemeEndByTask task: {GameData.Instance.CompletedTasks}/{GameData.Instance.TotalTasks}", "CheckGameEndByTask");
            return true;
        }
        return false;
    }

    private static void MarkDirty(ISystemType sys)
    {
        if (sys.TryCast<ReactorSystemType>() is { } reactor) reactor.IsDirty = true;
        else if (sys.TryCast<HeliSabotageSystem>() is { } heli) heli.IsDirty = true;
    }

    public static bool BySabotage(out GameOverReason reason)
    {
        reason = GameOverReason.ImpostorsByKill;
        if (ShipStatus.Instance.Systems == null) return false;
        var blocked = Options.NoGameEndBySabotage.GetBool();

        var systems = ShipStatus.Instance.Systems;
        LifeSuppSystemType lifeSupp;
        if (systems.ContainsKey(SystemTypes.LifeSupp) &&
            (lifeSupp = systems[SystemTypes.LifeSupp].TryCast<LifeSuppSystemType>()) != null &&
            lifeSupp.Countdown < 0f)
        {
            if (blocked)
            {
                if (lifeSupp.TryCast<ICriticalSabotage>() is { } o2) o2.ClearSabotage();
                else lifeSupp.Countdown = 10000f;
                lifeSupp.IsDirty = true;
                return false;
            }
            CustomWinnerHolder.ResetAndSetWinner(CustomWinner.Impostor);
            HamoSabotage.ApplyWinner();
            reason = GameOverReason.ImpostorsBySabotage;
            lifeSupp.Countdown = 10000f;
            return true;
        }

        ISystemType sys = null;
        if (systems.ContainsKey(SystemTypes.Reactor)) sys = systems[SystemTypes.Reactor];
        else if (systems.ContainsKey(SystemTypes.Laboratory)) sys = systems[SystemTypes.Laboratory];
        else if (systems.ContainsKey(SystemTypes.HeliSabotage)) sys = systems[SystemTypes.HeliSabotage];

        ICriticalSabotage critical;
        if (sys != null &&
            (critical = sys.TryCast<ICriticalSabotage>()) != null &&
            critical.Countdown < 0f)
        {
            if (blocked)
            {
                critical.ClearSabotage();
                MarkDirty(sys);
                return false;
            }
            CustomWinnerHolder.ResetAndSetWinner(CustomWinner.Impostor);
            HamoSabotage.ApplyWinner();
            reason = GameOverReason.ImpostorsBySabotage;
            critical.ClearSabotage();
            return true;
        }
        return false;
    }
}
