using System;
using System.Linq;

using TownOfHostL.Roles.AddOns;
using TownOfHostL.Roles.Core;
using TownOfHostL.Roles.Core.Interfaces;

namespace TownOfHostL.Core.Win;

public static class WinnerResolver
{
    public sealed class Context
    {
        public readonly CustomWinner Original;
        public GameOverReason Reason;
        public bool Overridden;
        public Context(CustomWinner original, GameOverReason reason)
        {
            Original = original;
            Reason = reason;
        }
    }

    private static readonly SoloWinTier[] SoloWinTiers = (SoloWinTier[])Enum.GetValues(typeof(SoloWinTier));

    public static GameOverReason Resolve(GameOverReason reason)
    {
        Roles.AddOns.Hamo.AmnesiaAddOn.Suspended = true;
        var ctx = new Context(CustomWinnerHolder.WinnerTeam, reason);

        AddBaseTeamWinners(ctx);
        if (ctx.Original is CustomWinner.Draw or CustomWinner.None) return ctx.Reason;

        foreach (var tier in SoloWinTiers) ApplySoloWins(ctx, tier);

        if (!ctx.Overridden && CustomWinnerHolder.WinnerTeam == ctx.Original && CustomWinnerHolder.WinnerIds.Count == 0)
            AddBaseTeamWinners(ctx);

        WinTakeOvers.RunAfterSoloWins(ref ctx.Reason, ctx.Original);
        TownOfHostL.Roles.Crewmate.Notary.TryRestoreBaseWin(ctx.Original);

        return ResolveAdditional(ctx.Reason);
    }

    public static GameOverReason ResolveAdditional(GameOverReason reason)
    {
        Roles.AddOns.Hamo.AmnesiaAddOn.Suspended = true;
        foreach (var pc in Main.AllPlayerControls)
        {
            try { AddAdditionalWinners(pc); }
            catch (Exception ex) { Logger.Exception(ex, "AddAdditionalWinners"); }
        }
        foreach (var role in CustomRoleManager.AllActiveRoles.Values.ToArray())
        {
            if (role is not IAdditionalWinGranter granter) continue;
            try { granter.GrantAdditionalWins(); }
            catch (Exception ex) { Logger.Exception(ex, "GrantAdditionalWins"); }
        }

        foreach (var pc in Main.AllPlayerControls)
        {
            if (pc.GetRoleClass() is not ILateWinner lateWinner) continue;
            try { lateWinner.CheckLateWin(); }
            catch (Exception ex) { Logger.Exception(ex, "CheckLateWin"); }
        }

        Modules.RoleMoves.Settle();
        foreach (var pc in Main.AllPlayerControls)
        {
            if (!PlayerTraits.NeverWins(pc)) continue;
            CustomWinnerHolder.WinnerIds.Remove(pc.PlayerId);
            CustomWinnerHolder.CantWinPlayerIds.Add(pc.PlayerId);
        }

        foreach (var pc in Main.AllPlayerControls)
        {
            try { pc.GetRoleClass()?.CheckWinner(reason); }
            catch (Exception ex) { Logger.Exception(ex, "CheckWinner"); }
        }
        try { Roles.Ghost.GhostRoles.CheckWin(); }
        catch (Exception ex) { Logger.Exception(ex, "GhostRoles.CheckWin"); }
        Roles.AddOns.Common.LoverPair.AddBeloved();
        Roles.AddOns.Hamo.HamoAddOns.CheckWin(reason);
        Roles.Neutral.Ruler.ApplyGameEndRules();
        return reason;
    }

    private static void AddBaseTeamWinners(Context ctx)
    {
        var team = ctx.Original;
        if (SuddenDeath.Active) return;
        if (team is CustomWinner.Crewmate or CustomWinner.Impostor && WinTakeOvers.RunBaseTeamWin(ref ctx.Reason, team)) return;
        switch (team)
        {
            case CustomWinner.Crewmate:
                foreach (var pc in PlayerControl.AllPlayerControls)
                {
                    if (pc.Is(CustomRoleTypes.Crewmate) && PlayerTraits.WinsWithBaseTeam(pc))
                        CustomWinnerHolder.WinnerIds.Add(pc.PlayerId);
                }
                break;
            case CustomWinner.Impostor:
                foreach (var pc in Main.AllPlayerControls)
                {
                    if ((pc.Is(CustomRoleTypes.Impostor) || pc.Is(CustomRoleTypes.Madmate)) && PlayerTraits.WinsWithBaseTeam(pc))
                        CustomWinnerHolder.WinnerIds.Add(pc.PlayerId);
                }
                break;
        }
    }

    private static void ApplySoloWins(Context ctx, SoloWinTier tier)
    {
        var triggered = false;
        foreach (var pc in Main.AllPlayerControls)
        {
            try
            {
                if (pc.GetRoleClass() is ISoloWinner soloWinner && soloWinner.SoloWinTier == tier
                    && soloWinner.CheckSoloWin(ctx, out var winner) && Modules.RoleMoves.TryTranslate(ref winner))
                    AddSoloWinner(ctx, pc, winner, ref triggered);
            }
            catch (Exception ex) { Logger.Exception(ex, "CheckSoloWin"); }

            foreach (var subRole in pc.GetCustomSubRoles())
            {
                try
                {
                    var win = AddOnList.Get(subRole)?.Win;
                    if (win?.CheckSoloWin != null && win.SoloWinTier == tier && win.CheckSoloWin(ctx, pc))
                        AddSoloWinner(ctx, pc, win.SoloWinner, ref triggered);
                }
                catch (Exception ex) { Logger.Exception(ex, "CheckSoloWin.AddOn"); }
            }
        }
    }

    private static void AddSoloWinner(Context ctx, PlayerControl pc, CustomWinner winner, ref bool triggered)
    {
        var priority = System.Math.Max(0, TownOfHostL.WinPriority.Of(winner));
        if (priority < CustomWinnerHolder.WinPriority) return;
        if (!triggered || priority > CustomWinnerHolder.WinPriority)
        {
            CustomWinnerHolder.ResetAndSetWinner(winner);
            CustomWinnerHolder.WinPriority = priority;
            ctx.Overridden = true;
            triggered = true;
        }
        else
        {
            CustomWinnerHolder.WinnerTeam = winner;
        }
        CustomWinnerHolder.WinnerIds.Add(pc.PlayerId);
    }

    private static void AddAdditionalWinners(PlayerControl pc)
    {
        foreach (var subRole in pc.GetCustomSubRoles())
        {
            var win = AddOnList.Get(subRole)?.Win;
            if (win?.CheckAdditionalWin == null || !win.CheckAdditionalWin(pc)) continue;
            CustomWinnerHolder.WinnerIds.Add(pc.PlayerId);
            CustomWinnerHolder.AdditionalWinnerRoles.Add(subRole);
        }

        if (pc.GetRoleClass() is IAdditionalWinner additionalWinner)
        {
            var winnerRole = pc.GetCustomRole();
            if (!TownOfHostL.WinPriority.CanRide(pc.GetCustomRole())) return;
            if (additionalWinner.CheckWin(ref winnerRole))
            {
                CustomWinnerHolder.WinnerIds.Add(pc.PlayerId);
                CustomWinnerHolder.AdditionalWinnerRoles.Add(winnerRole);
            }
        }
    }
}
