using System.Collections.Generic;
using System.Linq;
using TownOfHostL.Attributes;
using TownOfHostL.Roles.Core;
using static TownOfHostL.Options;

namespace TownOfHostL.Roles.AddOns.Common;

/// <summary>
/// 双極性: 対を成した 2 人。陣営の違う 2 人 (クルー・インポスターとマッド・ニュートラルの 3 つで分ける) に付く。
/// 決めたターンの後、もう 1 人を知る (相手の名前に双極性の印)。相手が死んでいても知る (死んだ人の名前に出る)。
/// 知るまで付いていることを自覚できない設定なら、知るまで本人の属性に出ない
/// </summary>
public static class Bipolar
{
    public static readonly AddOnInfo Info = new(
        CustomRoles.Bipolar,
        AddOnGroup.Buff,
        "#a0c8d5",
        "◐",
        setupOptions: SetupCustomOption,
        onAdd: Add,
        flags: RoleFlags.Pair,
        chatCommand: "双極性");

    private static OptionItem OptionTurns;
    private static OptionItem OptionUnawareUntilKnow;
    // 2 人の組 (お互いの相手)
    private static readonly Dictionary<byte, byte> partners = new();
    private static readonly HashSet<byte> revealed = new();
    private static bool subscribed;

    public static void SetupCustomOption()
    {
        SetupRoleOptions(TabGroup.Addons, CustomRoles.Bipolar, new(1, 1, 1));
        var parent = CustomRoleSpawnChances[CustomRoles.Bipolar];
        OptionTurns = IntegerOptionItem.Create("BipolarTurns", new(1, 99, 1), 3, TabGroup.Addons, false)
            .SetParent(parent).SetValueFormat(OptionFormat.Turns);
        OptionUnawareUntilKnow = BooleanOptionItem.Create("BipolarUnawareUntilKnow", false, TabGroup.Addons, false).SetParent(parent);
    }

    [GameModuleInitializer]
    public static void Init()
    {
        partners.Clear();
        revealed.Clear();
        subscribed = false;
    }
    public static void Add(byte playerId) { }

    public static void Assign(List<PlayerControl> players)
    {
        if (CustomRoles.Bipolar.GetRealCount() <= 0) return;
        var list = players.Where(pc => pc != null && !pc.Is(CustomRoles.Bipolar)).ToList();
        var rnd = IRandom.Instance;
        if (list.Count < 2) return;
        var first = list[rnd.Next(list.Count)];
        var others = list.Where(pc => LAddOnAssign.TeamOf(pc) != LAddOnAssign.TeamOf(first)).ToList();
        if (others.Count == 0) return;
        var second = others[rnd.Next(others.Count)];
        var visible = !OptionUnawareUntilKnow.GetBool();
        foreach (var pc in new[] { first, second }) LAddOnAssign.Give(pc, CustomRoles.Bipolar, visible);
        partners[first.PlayerId] = second.PlayerId;
        partners[second.PlayerId] = first.PlayerId;
        if (!subscribed)
        {
            subscribed = true;
            CustomRoleManager.MarkOthers.Add(GetMarkOthers);
        }
    }

    private static bool Knows(byte id)
    {
        if (!partners.ContainsKey(id)) return false;
        if (revealed.Contains(id)) return true;
        if (MeetingStates.Day <= OptionTurns.GetInt()) return false;
        revealed.Add(id);
        // 知った時に、自覚できない設定でも属性に出す
        var state = PlayerState.GetByPlayerId(id);
        if (state != null && !state.SubRoles.Contains(CustomRoles.Bipolar)) state.SetSubRole(CustomRoles.Bipolar);
        return true;
    }

    private static string GetMarkOthers(PlayerControl seer, PlayerControl seen, bool isForMeeting)
    {
        seen ??= seer;
        if (seer == null || !partners.TryGetValue(seer.PlayerId, out var partner) || seen.PlayerId != partner) return "";
        if (!Knows(seer.PlayerId)) return "";
        return Utils.ColorString(Utils.GetRoleColor(CustomRoles.Bipolar), "◐");
    }
}
