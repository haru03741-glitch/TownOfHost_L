using TownOfHostL.Roles.Crewmate;

namespace TownOfHostL.Roles.Core.Interfaces;

/// <summary>キルボタンの押しで相手の役職を替える役職 (サイドキック化・任命)。ワルキューレの反射が、押しを止めずに通すかを決めるのに使う</summary>
public interface IRoleChangePress
{
    /// <summary>今キルボタンを押すと、相手の役職が替わるか</summary>
    public bool PressChangesRole { get; }
    public Walkure.RoleChangeSource PressSource => Walkure.RoleChangeSource.Jackal;
}
