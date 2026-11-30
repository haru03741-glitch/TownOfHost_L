using System.Collections.Generic;
using TownOfHostL.Attributes;
using TownOfHostL.Roles.Core;
using static TownOfHostL.Options;

namespace TownOfHostL.Roles.AddOns.Common;

/// <summary>
/// サスペクト: こいつ、どこか怪しい...。自分に 1 票以上入ると (設定で 0 票でも)、決めた票数が足される (投票結果の画面には出ない)。
/// 決まった数の票で追放される役職には効かない (設定で効かせられる)。自覚できない設定なら、本人の属性に出ない
/// </summary>
public static class Suspect
{
    public static readonly AddOnInfo Info = new(
        CustomRoles.Suspect,
        AddOnGroup.Debuff,
        "#ff0000",
        "Sp",
        setupOptions: SetupCustomOption,
        onAdd: Add,
        chatCommand: "サスペクト");

    private static OptionItem OptionVotes;
    private static OptionItem OptionAffectThresholdRoles;
    private static OptionItem OptionUnaware;
    private static OptionItem OptionNeedsVote;
    private static readonly HashSet<byte> playerIdList = new();

    /// <summary>決まった数の票で追放される役職。今のこの MOD には無いので空 (そういう役職を足したらここに入れる)</summary>
    private static readonly HashSet<CustomRoles> ThresholdRoles = [];


    public static void SetupCustomOption()
    {
        SetupRoleOptions(TabGroup.Addons, CustomRoles.Suspect);
        var parent = CustomRoleSpawnChances[CustomRoles.Suspect];
        OptionVotes = IntegerOptionItem.Create("SuspectVotes", new(1, 99, 1), 1, TabGroup.Addons, false)
            .SetParent(parent).SetValueFormat(OptionFormat.Votes);
        OptionAffectThresholdRoles = BooleanOptionItem.Create("SuspectAffectThresholdRoles", false, TabGroup.Addons, false).SetParent(parent);
        OptionUnaware = BooleanOptionItem.Create("SuspectUnaware", false, TabGroup.Addons, false).SetParent(parent);
        OptionNeedsVote = BooleanOptionItem.Create("SuspectNeedsVote", true, TabGroup.Addons, false).SetParent(parent);
    }

    [GameModuleInitializer]
    public static void Init() => playerIdList.Clear();
    public static void Add(byte playerId) => playerIdList.Add(playerId);

    public static void Assign(List<PlayerControl> players)
    {
        foreach (var pc in LAddOnAssign.Pick(CustomRoles.Suspect, players, p => OptionAffectThresholdRoles.GetBool() || !ThresholdRoles.Contains(p.GetCustomRole())))
        {
            LAddOnAssign.Give(pc, CustomRoles.Suspect, !OptionUnaware.GetBool());
            Add(pc.PlayerId);
        }
    }

    /// <summary>票を数える時に、サスペクトへの見えない票を足す</summary>
    public static void AddHiddenVotes(Dictionary<byte, int> votes)
    {
        if (playerIdList.Count == 0) return;
        foreach (var id in playerIdList)
        {
            var state = PlayerState.GetByPlayerId(id);
            if (state == null || state.IsDead || !votes.ContainsKey(id)) continue;
            // 誰も入れていない人を、見えない票だけで追放しない (設定)
            if (OptionNeedsVote.GetBool() && votes[id] <= 0) continue;
            votes[id] += OptionVotes.GetInt();
        }
    }
}
