using AmongUs.GameOptions;

using TownOfHostL.Roles.Core;

namespace TownOfHostL.Roles.Crewmate;
public sealed class Nekomata : RoleBase
{
    public override bool RevengesOnExile => true;
    public static readonly SimpleRoleInfo RoleInfo =
         SimpleRoleInfo.Create(
            typeof(Nekomata),
            player => new Nekomata(player),
            CustomRoles.Nekomata,
            () => RoleTypes.Crewmate,
            CustomRoleTypes.Crewmate,
            (int)Options.offsetId.CrewY + 200,
            SetupOptionItem,
            "猫又",
            "#e27dfd"
        );
    public Nekomata(PlayerControl player)
    : base(
        RoleInfo,
        player
    )
    { }

    private static OptionItem OptionOwnTargets, OptionImpostors, OptionMadmates, OptionNeutrals;
    enum OptionName { RevengerOwnTargets, NiceNekomataImpostorsGetRevenged, NiceNekomataMadmatesGetRevenged, NiceNekomataNeutralsGetRevenged }
    private static void SetupOptionItem()
    {
        OptionOwnTargets = BooleanOptionItem.Create(RoleInfo, OptionName.RevengerOwnTargets, false, false);
        OptionImpostors = BooleanOptionItem.Create(RoleInfo, OptionName.NiceNekomataImpostorsGetRevenged, true, false, OptionOwnTargets);
        OptionMadmates = BooleanOptionItem.Create(RoleInfo, OptionName.NiceNekomataMadmatesGetRevenged, true, false, OptionOwnTargets);
        OptionNeutrals = BooleanOptionItem.Create(RoleInfo, OptionName.NiceNekomataNeutralsGetRevenged, true, false, OptionOwnTargets);
    }
    public override bool? PicksRevengeTarget(PlayerControl candidate) => !OptionOwnTargets.GetBool() ? null : candidate.GetCustomRole().GetCustomRoleTypes() switch
    {
        CustomRoleTypes.Impostor => OptionImpostors.GetBool(),
        CustomRoleTypes.Madmate => OptionMadmates.GetBool(),
        CustomRoleTypes.Neutral => OptionNeutrals.GetBool(),
        _ => true,
    };
}