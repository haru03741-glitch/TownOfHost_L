
namespace TownOfHostL.Roles.Core.Interfaces;

public interface IDoubleTrigger
{
    public bool SingleAction(PlayerControl killer, PlayerControl target);
    public bool DoubleAction(PlayerControl killer, PlayerControl target);

    public bool CheckAction => true;
}