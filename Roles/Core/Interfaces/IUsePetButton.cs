namespace TownOfHostL.Roles.Core.Interfaces;

public interface IUsePetButton
{
    public bool UsesPet => true;

    public string PetButtonText => null;

    public bool PetReplacesKillButton => false;

    public void OnPet();
}
