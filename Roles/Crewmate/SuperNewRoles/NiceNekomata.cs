using AmongUs.GameOptions;

using TownOfHostL.Modules;
using TownOfHostL.Roles.Core;
using TownOfHostL.Roles.Core.Interfaces;

namespace TownOfHostL.Roles.Crewmate;

public sealed class NiceNekomata : PortedRole, INekomata
{
    public static readonly SimpleRoleInfo RoleInfo =
        SimpleRoleInfo.Create(
            typeof(NiceNekomata),
            player => new NiceNekomata(player),
            CustomRoles.NiceNekomata,
            () => RoleTypes.Crewmate,
            CustomRoleTypes.Crewmate,
            (int)Options.offsetId.Hamo + 38000,
            SetupOptionItems,
            "nn",
            "#FFA55A"
        );

    public NiceNekomata(PlayerControl player)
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

    private enum OptionName
    {
        NiceNekomataImpostorsGetRevenged,
        NiceNekomataMadmatesGetRevenged,
        NiceNekomataNeutralsGetRevenged,
    }

    private static void SetupOptionItems()
    {
        optionImpostorsGetRevenged =
            BooleanOptionItem.Create(
                RoleInfo, 
                OptionName.NiceNekomataImpostorsGetRevenged,
                false,
                false
            );

        optionMadmatesGetRevenged =
            BooleanOptionItem.Create(
                RoleInfo, 
                OptionName.NiceNekomataMadmatesGetRevenged,
                false,
                false
            );

        optionNeutralsGetRevenged =
            BooleanOptionItem.Create(
                RoleInfo, 
                OptionName.NiceNekomataNeutralsGetRevenged,
                false,
                false
            );
    }

    #endregion

    private static bool impostorsGetRevenged;
    private static bool madmatesGetRevenged;
    private static bool neutralsGetRevenged;

    public bool DoRevenge(CustomDeathReason deathReason)
    {
        return deathReason == CustomDeathReason.Vote;
    }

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
