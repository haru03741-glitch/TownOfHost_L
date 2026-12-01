using System.Collections.Generic;
using TownOfHostL.Attributes;
using TownOfHostL.Roles.Core;
using static TownOfHostL.Options;

namespace TownOfHostL.Roles.AddOns.Common;

/// <summary>ミニマム: 無駄なものを省き、身軽になろう。キルできる陣営にだけ付く。ベント・サボタージュ・投票 (0 票) ができない代わりに、キルクールが決めた値になる</summary>
public static class Minimum
{
    public static readonly AddOnInfo Info = new(
        CustomRoles.Minimum,
        AddOnGroup.Buff,
        "#a0a0a0",
        "Mn",
        setupOptions: SetupCustomOption,
        onAdd: Add,
        chatCommand: "ミニマム");

    private static OptionItem OptionNoVent;
    private static OptionItem OptionNoSabotage;
    private static OptionItem OptionNoVote;
    private static OptionItem OptionKillCooldown;
    private static readonly HashSet<byte> playerIdList = new();

    public static void SetupCustomOption()
    {
        SetupRoleOptions(TabGroup.Addons, CustomRoles.Minimum);
        var parent = CustomRoleSpawnChances[CustomRoles.Minimum];
        OptionNoVent = BooleanOptionItem.Create("MinimumNoVent", true, TabGroup.Addons, false).SetParent(parent);
        OptionNoSabotage = BooleanOptionItem.Create("MinimumNoSabotage", true, TabGroup.Addons, false).SetParent(parent);
        OptionNoVote = BooleanOptionItem.Create("MinimumNoVote", true, TabGroup.Addons, false).SetParent(parent);
        OptionKillCooldown = FloatOptionItem.Create("MinimumKillCooldown", new(0f, 180f, 1f), 23f, TabGroup.Addons, false)
            .SetParent(parent).SetValueFormat(OptionFormat.Seconds);
    }

    [GameModuleInitializer]
    public static void Init() => playerIdList.Clear();
    public static void Add(byte playerId) => playerIdList.Add(playerId);

    public static void Assign(List<PlayerControl> players)
    {
        foreach (var pc in LAddOnAssign.Pick(CustomRoles.Minimum, players, LAddOnAssign.IsKillingTeam))
        {
            LAddOnAssign.Give(pc, CustomRoles.Minimum, true);
            Add(pc.PlayerId);
            pc.ResetKillCooldown();
        }
    }

    private static bool Has(PlayerControl pc) => pc != null && (playerIdList.Contains(pc.PlayerId) || pc.Is(CustomRoles.Minimum));
    private static bool Has(byte id) => playerIdList.Contains(id) || (Utils.GetPlayerById(id)?.Is(CustomRoles.Minimum) ?? false);

    public static bool BlocksVent(PlayerControl pc) => OptionNoVent?.GetBool() == true && Has(pc);
    public static bool BlocksSabotage(PlayerControl pc) => OptionNoSabotage?.GetBool() == true && Has(pc);

    /// <summary>サボタージュを使えないミニマムがいる試合か</summary>
    public static bool BlocksAnySabotage => playerIdList.Count > 0 && OptionNoSabotage?.GetBool() == true;

    /// <summary>投票できない (0 票)</summary>
    public static int OnVote(byte voter, int numVotes)
        => OptionNoVote?.GetBool() == true && Has(voter) ? 0 : numVotes;

    /// <summary>キルクールを決めた値にする (ResetKillCooldown から呼ぶ)</summary>
    public static void OverrideKillCooldown(PlayerControl pc)
    {
        if (!Has(pc)) return;
        Main.AllPlayerKillCooldown[pc.PlayerId] = OptionKillCooldown.GetFloat();
    }
}
