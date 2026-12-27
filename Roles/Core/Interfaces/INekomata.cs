namespace TownOfHostL.Roles.Core.Interfaces;

public interface INekomata
{
    public bool DoRevenge(CustomDeathReason deathReason);
    public bool IsCandidate(PlayerControl player);
}
