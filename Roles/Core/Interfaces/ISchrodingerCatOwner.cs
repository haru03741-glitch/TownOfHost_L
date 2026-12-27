using AmongUs.GameOptions;
using TownOfHostL.Roles.Neutral;

namespace TownOfHostL.Roles.Core.Interfaces;

public interface ISchrodingerCatOwner
{
    public SchrodingerCat.TeamType SchrodingerCatChangeTo { get; }
    public void ApplySchrodingerCatOptions(IGameOptions option) { }

    public void OnSchrodingerCatKill(SchrodingerCat schrodingerCat) { }
    public void OnBakeCatKill(BakeCat bakeCat) { }
}
