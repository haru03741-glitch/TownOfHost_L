using TownOfHostL.Roles.Core;
using static TownOfHostL.Options;

namespace TownOfHostL.Roles.AddOns.Common;

/// <summary>入れた票が数えられない属性。投票で使う能力は使える</summary>
/// <remarks>元: TownOfHost-K (TownOfHost-hamo 経由)</remarks>
public static class Notvoter
{
    public static readonly AddOnInfo Info = new(
        CustomRoles.Notvoter,
        AddOnGroup.Debuff,
        "#6c848d",
        "Nv",
        setupOptions: SetupCustomOption,
        chatCommand: "ノットヴォウター",
        assignAtRandom: true);

    public static void SetupCustomOption()
    {
        SetupRoleOptions(TabGroup.Addons, CustomRoles.Notvoter);
    }
}
