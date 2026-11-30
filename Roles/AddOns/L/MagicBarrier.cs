using System.Collections.Generic;
using TownOfHostL.Attributes;
using TownOfHostL.Roles.Core;
using static TownOfHostL.Options;

namespace TownOfHostL.Roles.AddOns.Common;

/// <summary>マジックバリア (TownOfHost-hamo のアイデア): ふしぎなまもり。ゲッサーで死なない。防いだ時、撃った人に知らせる (撃った人が回数を使うかは設定)</summary>
public static class MagicBarrier
{
    public static readonly AddOnInfo Info = new(
        CustomRoles.MagicBarrier,
        AddOnGroup.Buff,
        "#b00000",
        "Mb",
        setupOptions: SetupCustomOption,
        onAdd: Add,
        chatCommand: "マジックバリア");

    private static OptionItem OptionUsesCount;
    private static readonly HashSet<byte> playerIdList = new();

    public static void SetupCustomOption()
    {
        SetupRoleOptions(TabGroup.Addons, CustomRoles.MagicBarrier);
        OptionUsesCount = BooleanOptionItem.Create("MagicBarrierUsesCount", true, TabGroup.Addons, false)
            .SetParent(CustomRoleSpawnChances[CustomRoles.MagicBarrier]);
    }

    [GameModuleInitializer]
    public static void Init() => playerIdList.Clear();
    public static void Add(byte playerId) => playerIdList.Add(playerId);

    public static void Assign(List<PlayerControl> players)
    {
        foreach (var pc in LAddOnAssign.Pick(CustomRoles.MagicBarrier, players, _ => true))
        {
            LAddOnAssign.Give(pc, CustomRoles.MagicBarrier, true);
            Add(pc.PlayerId);
        }
    }

    public static bool Has(PlayerControl pc) => pc != null && (playerIdList.Contains(pc.PlayerId) || pc.Is(CustomRoles.MagicBarrier));

    /// <summary>防いだ時に撃った人が回数を使うか</summary>
    public static bool UsesCount => OptionUsesCount?.GetBool() ?? true;

    /// <summary>撃った人への知らせ</summary>
    public static void TellShooter(PlayerControl shooter)
        => Utils.SendMessage(Translator.GetString("MagicBarrierBlocked"), shooter.PlayerId, Utils.ColorString(Utils.GetRoleColor(CustomRoles.MagicBarrier), Translator.GetString("MagicBarrier")));
}
