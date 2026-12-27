using AmongUs.GameOptions;
using TownOfHostL.Roles.Neutral;

namespace TownOfHostL.Roles.Core.Interfaces;

public interface IImpostor : IKiller, ISchrodingerCatOwner
{
    bool IKiller.CanUseSabotageButton() => true;
    public bool CanBeLastImpostor => true;

    SchrodingerCat.TeamType ISchrodingerCatOwner.SchrodingerCatChangeTo => SchrodingerCat.TeamType.Mad;

    void ISchrodingerCatOwner.ApplySchrodingerCatOptions(IGameOptions option)
    {
        SchrodingerCat.ApplyMadCatOptions(option);
    }
}
