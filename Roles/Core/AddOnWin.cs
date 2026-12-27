using System;

using TownOfHostL.Core.Win;
using TownOfHostL.Roles.Core.Interfaces;

namespace TownOfHostL.Roles.Core;

public sealed class AddOnWin
{
    public readonly SoloWinTier SoloWinTier;
    public readonly CustomWinner SoloWinner;
    public readonly Func<WinnerResolver.Context, PlayerControl, bool> CheckSoloWin;
    public readonly Func<PlayerControl, bool> CheckAdditionalWin;

    public AddOnWin(
        SoloWinTier soloWinTier = default,
        CustomWinner soloWinner = CustomWinner.Default,
        Func<WinnerResolver.Context, PlayerControl, bool> checkSoloWin = null,
        Func<PlayerControl, bool> checkAdditionalWin = null)
    {
        SoloWinTier = soloWinTier;
        SoloWinner = soloWinner;
        CheckSoloWin = checkSoloWin;
        CheckAdditionalWin = checkAdditionalWin;
    }
}
