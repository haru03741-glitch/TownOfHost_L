using TownOfHostL.Roles.Crewmate;

namespace TownOfHostL.Roles.Core.Interfaces;

public interface IRoleChangePress
{
    public bool PressChangesRole { get; }
    public Walkure.RoleChangeSource PressSource => Walkure.RoleChangeSource.Jackal;
}
