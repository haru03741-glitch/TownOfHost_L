using TownOfHostL.Roles.Core;
using static TownOfHostL.Options;

namespace TownOfHostL.Roles.AddOns.Common;

/// <summary>ドアを開けると、その部屋のドアが全部開く属性 (開ける所は DoorsSystemTypeUpdateSystemPatch)</summary>
/// <remarks>元: TownOfHost-K (TownOfHost-hamo 経由)</remarks>
public static class Opener
{
    public static readonly AddOnInfo Info = new(
        CustomRoles.Opener,
        AddOnGroup.Buff,
        "#007bbb",
        "Op",
        setupOptions: SetupCustomOption,
        chatCommand: "オープナー",
        assignAtRandom: true);

    public static void SetupCustomOption()
    {
        SetupRoleOptions(TabGroup.Addons, CustomRoles.Opener);
    }
}
