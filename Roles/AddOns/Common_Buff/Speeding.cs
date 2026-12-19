using TownOfHostL.Roles.Core;
using static TownOfHostL.Options;
using TownOfHostL.Modules;

namespace TownOfHostL.Roles.AddOns.Common;

/// <summary>ほかの人より足が速くなる属性</summary>
/// <remarks>元: TownOfHost-K (TownOfHost-hamo 経由)</remarks>
public static class Speeding
{
    public static readonly AddOnInfo Info = new(
        CustomRoles.Speeding,
        AddOnGroup.Buff,
        "#33ccff",
        "Sp",
        setupOptions: SetupCustomOption,
        onAdd: Add,
        chatCommand: "スピーディング",
        assignAtRandom: true);

    public static void SetupCustomOption()
    {
        SetupRoleOptions(TabGroup.Addons, CustomRoles.Speeding);
        AddOnValues.SetupShared(CustomRoles.Speeding);
    }
    public static void Add(byte playerId)
    {
        var pc = Utils.GetPlayerById(playerId);
        if (pc != null) PlayerSpeed.Add(playerId, nameof(Speeding), AddOnValues.Of(pc, CustomRoles.Speeding, AddOnValues.Speed)?.GetFloat() ?? 0f);
    }
}
