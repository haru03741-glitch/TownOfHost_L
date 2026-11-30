using System;
using System.Collections.Generic;
using System.Linq;
using TownOfHostL.Attributes;
using TownOfHostL.Roles.Core;
using static TownOfHostL.Options;

namespace TownOfHostL.Roles.AddOns.Common;

/// <summary>機械音痴: あっ…間違えちゃったぁ。サボタージュ (扉以外) を使える役職にだけ付き、決めた確率でサボタージュが別のサボタージュに変わる</summary>
public static class MechanicalDeafness
{
    public static readonly AddOnInfo Info = new(
        CustomRoles.MechanicalDeafness,
        AddOnGroup.Debuff,
        "#965042",
        "Md",
        setupOptions: SetupCustomOption,
        onAdd: Add,
        chatCommand: "機械音痴");

    private static OptionItem OptionChance;
    private static readonly HashSet<byte> playerIdList = new();
    // 変えたサボタージュを送り直している間 (送り直しをもう一度変えない)
    private static bool rerolling;

    public static void SetupCustomOption()
    {
        SetupRoleOptions(TabGroup.Addons, CustomRoles.MechanicalDeafness);
        OptionChance = IntegerOptionItem.Create("MechanicalDeafnessChance", new(1, 100, 1), 20, TabGroup.Addons, false)
            .SetParent(CustomRoleSpawnChances[CustomRoles.MechanicalDeafness]).SetValueFormat(OptionFormat.Percent);
    }

    [GameModuleInitializer]
    public static void Init()
    {
        playerIdList.Clear();
        rerolling = false;
    }
    public static void Add(byte playerId) => playerIdList.Add(playerId);

    public static void Assign(List<PlayerControl> players)
    {
        foreach (var pc in LAddOnAssign.Pick(CustomRoles.MechanicalDeafness, players, p => p.CanUseSabotageButton()))
        {
            LAddOnAssign.Give(pc, CustomRoles.MechanicalDeafness, true);
            Add(pc.PlayerId);
        }
    }

    private static bool Has(PlayerControl pc) => pc != null && (playerIdList.Contains(pc.PlayerId) || pc.Is(CustomRoles.MechanicalDeafness));

    private static readonly SystemTypes[] Candidates =
    [
        SystemTypes.Reactor, SystemTypes.Laboratory, SystemTypes.HeliSabotage,
        SystemTypes.LifeSupp, SystemTypes.Electrical, SystemTypes.Comms, SystemTypes.MushroomMixupSabotage,
    ];

    /// <summary>
    /// サボタージュを別の物に変えるか。変えた時は変えた方を送り直して true (元のサボタージュは止める)
    /// </summary>
    public static bool TryReroll(PlayerControl player, SystemTypes type, Func<SystemTypes, bool> isDisabled)
    {
        if (rerolling || !AmongUsClient.Instance.AmHost || !Has(player) || ShipStatus.Instance == null) return false;
        if (!Candidates.Contains(type)) return false;
        if (IRandom.Instance.Next(100) >= (OptionChance?.GetInt() ?? 20)) return false;
        var choices = Candidates.Where(t => t != type && ShipStatus.Instance.Systems.ContainsKey(t) && !isDisabled(t)).ToList();
        if (choices.Count == 0) return false;
        var next = choices[IRandom.Instance.Next(choices.Count)];
        Logger.Info($"{player.GetNameWithRole()} のサボタージュ {type} が {next} に変わった", nameof(MechanicalDeafness));
        rerolling = true;
        try { ShipStatus.Instance.UpdateSystem(SystemTypes.Sabotage, player, (byte)next); }
        finally { rerolling = false; }
        return true;
    }
}
