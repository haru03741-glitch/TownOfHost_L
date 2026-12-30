namespace TownOfHostL.Roles.Core.Interfaces;

public interface IRoleCommand
{
    public string RoleCommand { get; }
    public void OnRoleCommand(ChatCommandContext c);
}
