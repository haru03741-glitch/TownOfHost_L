using TownOfHostL.Roles.Core;
using static TownOfHostL.Options;

namespace TownOfHostL.Roles.AddOns.Common;

/// <summary>死体を誰も通報できない属性 (判定は PlayerTraits.CannotReport)</summary>
/// <remarks>元: TownOfHost-K (TownOfHost-hamo 経由)</remarks>
public static class Transparent
{
    public static readonly AddOnInfo Info = new(
        CustomRoles.Transparent,
        AddOnGroup.Debuff,
        "#7b7c7d",
        "Tr",
        setupOptions: SetupCustomOption,
        chatCommand: "トランスパレント",
        assignAtRandom: true);

    public static void SetupCustomOption()
    {
        SetupRoleOptions(TabGroup.Addons, CustomRoles.Transparent);
    }
}
