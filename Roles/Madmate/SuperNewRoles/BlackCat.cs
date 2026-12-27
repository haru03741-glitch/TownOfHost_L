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

    /// <summary>インポスターを道連れ候補に含む</summary>
    private static BooleanOptionItem optionImpostorsGetRevenged;

    /// <summary>マッドメイトを道連れ候補に含む</summary>
    private static BooleanOptionItem optionMadmatesGetRevenged;

    /// <summary>ニュートラルを道連れ候補に含む</summary>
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

    /// <summary>
    /// 追放された時のみ道連れを発動
    /// </summary>
    public bool DoRevenge(CustomDeathReason deathReason)
        => deathReason == CustomDeathReason.Vote;

    /// <summary>
    /// 道連れ候補判定
    /// </summary>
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
