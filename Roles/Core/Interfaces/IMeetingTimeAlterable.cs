namespace TownOfHostL.Roles.Core.Interfaces;

public interface IMeetingTimeAlterable
{
    public bool RevertOnDie { get; }
    public int CalculateMeetingTimeDelta();
}
