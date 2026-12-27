using AmongUs.GameOptions;

using TownOfHostL.Modules;
using TownOfHostL.Roles.Core;
using TownOfHostL.Roles.Core.Interfaces;

namespace TownOfHostL.Roles.Madmate;

public sealed class BlackCat : PortedRole, INekomata
{
    public static readonly SimpleRoleInfo RoleInfo =
        SimpleRoleInfo.Create(
            typeof(BlackCat),
            player => new BlackCat(player),
            CustomRoles.BlackCat,
            () => RoleTypes.Crewmate,
            CustomRoleTypes.Madmate,
            (int)Options.offsetId.Hamo + 22500,
            SetupOptionItems,
            "bc"
        );

    public BlackCat(PlayerControl player)
        : base(
            RoleInfo,
            player
        )
    {
        impostorsGetRevenged = optionImpostorsGetRevenged.GetBool();
        madmatesGetRevenged = optionMadmatesGetRevenged.GetBool();
        neutralsGetRevenged = optionNeutralsGetRevenged.GetBool();
    }

    #region Custom Options

    private static BooleanOptionItem optionImpostorsGetRevenged;

    private static BooleanOptionItem optionMadmatesGetRevenged;

    private static BooleanOptionItem optionNeutralsGetRevenged;

    private static void SetupOptionItems()
    {
        optionImpostorsGetRevenged =
            BooleanOptionItem.Create(RoleInfo, 
                OptionName.BlackCatImpostorsGetRevenged,
                false, false);

        optionMadmatesGetRevenged =
            BooleanOptionItem.Create(RoleInfo, 
                OptionName.BlackCatMadmatesGetRevenged,
                false, false);

        optionNeutralsGetRevenged =
            BooleanOptionItem.Create(RoleInfo, 
                OptionName.BlackCatNeutralsGetRevenged,
                false, false);
    }

    private enum OptionName
    {
        BlackCatImpostorsGetRevenged,
        BlackCatMadmatesGetRevenged,
        BlackCatNeutralsGetRevenged,
    }

    #endregion

    private static bool impostorsGetRevenged;
    private static bool madmatesGetRevenged;
    private static bool neutralsGetRevenged;

    public bool DoRevenge(CustomDeathReason deathReason)
        => deathReason == CustomDeathReason.Vote;

    public bool IsCandidate(PlayerControl player)
    {
        return player.GetCustomRole().GetCustomRoleTypes() switch
        {
            CustomRoleTypes.Impostor => impostorsGetRevenged,
            CustomRoleTypes.Madmate => madmatesGetRevenged,
            CustomRoleTypes.Neutral => neutralsGetRevenged,
            _ => true,
        };
    }
}
