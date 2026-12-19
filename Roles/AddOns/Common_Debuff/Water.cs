using TownOfHostL.Roles.Core;
using static TownOfHostL.Options;

namespace TownOfHostL.Roles.AddOns.Common;

/// <summary>停電を直せない属性 (判定は PlayerTraits.CannotFixLights)</summary>
/// <remarks>元: TownOfHost-K (TownOfHost-hamo 経由)</remarks>
public static class Water
{
    public static readonly AddOnInfo Info = new(
        CustomRoles.Water,
        AddOnGroup.Debuff,
        "#003f8e",
        "Wt",
        setupOptions: SetupCustomOption,
        chatCommand: "ウォーター",
        assignAtRandom: true);

    public static void SetupCustomOption()
    {
        SetupRoleOptions(TabGroup.Addons, CustomRoles.Water);
    }
}
