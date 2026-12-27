using TownOfHostL.Core.Win;

namespace TownOfHostL.Roles.Core.Interfaces;

public enum SoloWinTier
{
    Tasks,
    Survival,
    Pair,
    Steal,
}

public interface ISoloWinner
{
    public SoloWinTier SoloWinTier { get; }
    public bool CheckSoloWin(WinnerResolver.Context ctx, out CustomWinner winner);
}
