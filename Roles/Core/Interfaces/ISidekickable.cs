namespace TownOfHostL.Roles.Core.Interfaces;

public interface ISidekickable
{
    public CustomRoles SidekickTargetRole => CustomRoles.SKMadmate;
    public bool CanMakeSidekick() => true;
}
