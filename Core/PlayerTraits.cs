using TownOfHostL.Roles.Core;
using TownOfHostL.Roles.Neutral;
using TownOfHostL.Roles.AddOns;

namespace TownOfHostL.Core;

public static class PlayerTraits
{
    public static bool IsClumsy(PlayerControl pc)
        => (pc.GetRoleClass()?.IsClumsy ?? false) || Has(pc, RoleFlags.Clumsy);

    public static bool IsInfoPoor(PlayerControl pc)
        => pc != null && ((pc.GetRoleClass()?.IsInfoPoor ?? false) || Has(pc, RoleFlags.InfoPoor));

    public static bool RevengesOnExile(PlayerControl pc)
        => HamoMadmate.RevengesOnExile(pc)
           || (pc.GetRoleClass()?.RevengesOnExile ?? false)
           || Has(pc, RoleFlags.RevengesOnExile);

    public static bool IsMadmateForSabotage(PlayerControl pc, RoleBase role)
        => pc.Is(CustomRoles.SKMadmate) ||
           (role is SchrodingerCat schrodingerCat && schrodingerCat.AmMadmate);

    public static bool LearnsExiledTeam(PlayerControl pc) => Has(pc, RoleFlags.LearnsExiledTeam);
    public static bool CannotReport(PlayerControl reporter, PlayerControl target)
        => Modules.RuleEffects.Has(reporter, "noreport") || Has(reporter, RoleFlags.CannotReport) && AddOnValues.NoReportMode(reporter) != AddOnValues.NoReport.Button && !Has(target, RoleFlags.ReportableByAll);
    public static bool CannotPressButton(PlayerControl pc)
        => Modules.RuleEffects.Has(pc, "nobutton") || Has(pc, RoleFlags.CannotReport) && AddOnValues.NoReportMode(pc) != AddOnValues.NoReport.Report;
    public static bool KeepsTasksWhenDead(PlayerControl pc) => Has(pc, RoleFlags.KeepsTasksWhenDead);
    public static bool RefreshesNameOnMeetingStart(PlayerControl pc) => Has(pc, RoleFlags.RefreshesNameOnMeetingStart);

    public static bool WinsWithBaseTeam(PlayerControl pc)
        => !Has(pc, RoleFlags.NoTeamWin) && (pc.GetRoleClass()?.WinsWithBaseTeam ?? true);
    public static bool NeverWins(PlayerControl pc) => Has(pc, RoleFlags.NeverWins);

    public static bool IsCountedKiller(PlayerControl pc)
        => pc.GetCustomRole().IsImpostor() || pc.IsCountedNeutralKiller() || pc.IsCountedCrewKiller();
    public static bool IsKillerForDivination(PlayerControl pc)
        => IsCountedKiller(pc) || pc.GetCustomRole().HasRoleFlag(RoleFlags.DivinedAsKiller);

    public static bool SeesKillFlash(PlayerControl pc)
        => Has(pc, RoleFlags.SeesKillFlash) && WorksInComms(pc, CustomRoles.AddSeer) || (pc.Is(CustomRoles.SKMadmate) && Options.MadmateCanSeeKillFlash.GetBool());
    public static bool KillFlashToAll(PlayerControl pc) => Has(pc, RoleFlags.KillFlashToAll);
    public static bool SeesDeathReason(PlayerControl pc)
        => Has(pc, RoleFlags.SeesDeathReason) && WorksInComms(pc, CustomRoles.Autopsy) || (pc.Is(CustomRoles.SKMadmate) && Options.MadmateCanSeeDeathReason.GetBool());

    private static bool WorksInComms(PlayerControl pc, CustomRoles addon)
        => !Utils.IsActive(SystemTypes.Comms) || AddOnValues.Bool(pc, addon, AddOnValues.ActiveComms);

    public static bool NeedsSeenNames(PlayerControl pc) => Has(pc, RoleFlags.NeedsSeenNames);
    public static bool NotRevengeTarget(PlayerControl pc) => Has(pc, RoleFlags.NotRevengeTarget);
    public static CustomRoles StandInRole(PlayerControl pc)
    {
        if (pc == null) return CustomRoles.NotAssigned;
        foreach (var subRole in pc.GetCustomSubRoles())
        {
            var standsFor = AddOnList.Get(subRole)?.StandsFor ?? CustomRoles.NotAssigned;
            if (standsFor != CustomRoles.NotAssigned) return standsFor;
        }
        return CustomRoles.NotAssigned;
    }

    public static bool Has(PlayerControl pc, RoleFlags flag)
    {
        if (pc == null) return false;
        if (pc.GetCustomRole().HasRoleFlag(flag)) return true;
        foreach (var subRole in pc.GetCustomSubRoles())
            if (subRole.HasRoleFlag(flag)) return true;
        return false;
    }
}
