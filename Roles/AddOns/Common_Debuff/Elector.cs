using TownOfHostL.Roles.Core;
using static TownOfHostL.Options;

namespace TownOfHostL.Roles.AddOns.Common;

/// <summary>投票をスキップできない属性 (止める所は CastVotePatch)</summary>
/// <remarks>元: TownOfHost-K (TownOfHost-hamo 経由)</remarks>
public static class Elector
{
    public static readonly AddOnInfo Info = new(
        CustomRoles.Elector,
        AddOnGroup.Debuff,
        "#544a47",
        "El",
        setupOptions: SetupCustomOption,
        chatCommand: "イレクター",
        assignAtRandom: true);

    public static void SetupCustomOption()
    {
        SetupRoleOptions(TabGroup.Addons, CustomRoles.Elector);
    }
}
