using System.Collections.Generic;
using TownOfHostL.Attributes;
using TownOfHostL.Roles.Core;
using static TownOfHostL.Options;

namespace TownOfHostL.Roles.AddOns.Common;

/// <summary>ロッカー: このベント繋がってないんだけど!? ベントを使える役職にだけ付き、ベントの中で隣へ移れない</summary>
public static class Locker
{
    public static readonly AddOnInfo Info = new(
        CustomRoles.Locker,
        AddOnGroup.Debuff,
        "#778899",
        "Lk",
        setupOptions: SetupCustomOption,
        onAdd: Add,
        chatCommand: "ロッカー");

    private static readonly HashSet<byte> playerIdList = new();

    public static void SetupCustomOption() => SetupRoleOptions(TabGroup.Addons, CustomRoles.Locker);

    [GameModuleInitializer]
    public static void Init() => playerIdList.Clear();
    public static void Add(byte playerId) => playerIdList.Add(playerId);

    public static void Assign(List<PlayerControl> players)
    {
        foreach (var pc in LAddOnAssign.Pick(CustomRoles.Locker, players, LAddOnAssign.CanVent))
        {
            LAddOnAssign.Give(pc, CustomRoles.Locker, true);
            Add(pc.PlayerId);
        }
    }

    /// <summary>ベントの中で隣へ移れない人か</summary>
    public static bool Has(PlayerControl pc) => pc != null && (playerIdList.Contains(pc.PlayerId) || pc.Is(CustomRoles.Locker));
}
