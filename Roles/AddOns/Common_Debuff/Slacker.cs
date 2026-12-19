using TownOfHostL.Roles.Core;
using static TownOfHostL.Options;

namespace TownOfHostL.Roles.AddOns.Common;

/// <summary>リアクターと酸素を直せない属性 (判定は PlayerTraits.CannotFixCritical)</summary>
/// <remarks>元: TownOfHost-K (TownOfHost-hamo 経由)</remarks>
public static class Slacker
{
    public static readonly AddOnInfo Info = new(
        CustomRoles.Slacker,
        AddOnGroup.Debuff,
        "#980098",
        "Sl",
        setupOptions: SetupCustomOption,
        chatCommand: "スラッカー",
        assignAtRandom: true);

    public static void SetupCustomOption()
    {
        SetupRoleOptions(TabGroup.Addons, CustomRoles.Slacker);
    }
}
