using System.Collections.Generic;
using System.Linq;
using TownOfHostL.Modules;
using TownOfHostL.Roles.Core;
using UnityEngine;
using static TownOfHostL.Options;

namespace TownOfHostL.Roles.AddOns;

/// <summary>
/// 属性を付ける人を、陣営ごとの人数の上限と、役職の一覧で絞る設定。
/// 一覧に役職を選んだ陣営はその役職だけ、選んでいない陣営は全員が対象になる。
/// 配り方の元: TownOfHost-K の AddOnsAssignData (TownOfHost-hamo 経由)
/// </summary>
public sealed class AddOnTeamAssign
{
    public const string SwitchKey = "AssignByTeam";
    // 1 つの属性で選べる役職の数 (陣営を合わせて)
    private const int Slots = 12;

    private static readonly Dictionary<CustomRoles, AddOnTeamAssign> All = new();

    // 絞るかどうか (null なら、いつも陣営ごとに配る)
    private readonly OptionItem enabled;
    private readonly (CustomRoleTypes team, OptionItem max)[] teams;
    private readonly List<FilterOptionItem> roles = new();

    private AddOnTeamAssign(CustomRoles addon, OptionItem parent, OptionItem enabled)
    {
        this.enabled = enabled;
        teams = new[]
        {
            (CustomRoleTypes.Crewmate, Maximum("TeamCrewmate", Palette.CrewmateBlue, 15)),
            (CustomRoleTypes.Impostor, Maximum("TeamImpostor", Palette.ImpostorRed, 3)),
            (CustomRoleTypes.Madmate, Maximum("Madmate", Palette.ImpostorRed, 15)),
            (CustomRoleTypes.Neutral, Maximum("Neutral", Palette.AcceptedGreen, 15)),
        };
        for (int i = 0; i < Slots; i++)
        {
            var o = new FilterOptionItem("AddOnAssignRoles", 0, TabGroup.Addons, false, true, true, true, true, false);
            o.SetParent(parent);
            o.SetKeyName($"AssignRole{i}");
            roles.Add(o);
        }
        FilterOptionItem.LinkCollapsed(", ", "AddOnAssignRoles.Hint", roles.ToArray());
        All[addon] = this;

        // 名前は 4 つとも同じなので、保存のキーは陣営で分ける
        OptionItem Maximum(string team, Color color, int max)
        {
            var o = IntegerOptionItem.Create("%roleTypes%Maximum", new(0, max, 1), max, TabGroup.Addons, false)
                .SetParent(parent).SetKeyName($"{team}Maximum").SetValueFormat(OptionFormat.Players);
            o.ReplacementDictionary = new() { { "%roleTypes%", Utils.ColorString(color, Translator.GetString(team)) } };
            return o;
        }
    }

    /// <summary>無作為に配る属性の設定に、絞るスイッチとその中身を足す</summary>
    public static void Setup(CustomRoles addon)
    {
        var on = BooleanOptionItem.Create(SwitchKey, false, TabGroup.Addons, false).SetParent(CustomRoleSpawnChances[addon]);
        _ = new AddOnTeamAssign(addon, on, on);
    }

    /// <summary>いつも陣営ごとに配る属性 (ゲッサー) の設定</summary>
    public static void SetupAlways(CustomRoles addon) => _ = new AddOnTeamAssign(addon, CustomRoleSpawnChances[addon], null);

    /// <summary>絞る設定が入っていれば、付ける人を選ぶ (入っていなければ false)</summary>
    public static bool TryChoose(CustomRoles addon, IEnumerable<PlayerControl> players, int count, out List<PlayerControl> chosen)
    {
        chosen = null;
        if (!All.TryGetValue(addon, out var data) || (data.enabled != null && !data.enabled.GetBool())) return false;
        chosen = new();
        var only = data.roles.Select(o => o.GetRole()).Where(r => r != CustomRoles.NotAssigned).ToHashSet();
        var rand = IRandom.Instance;
        foreach (var (team, max) in data.teams)
        {
            bool narrowed = only.Any(r => r.GetCustomRoleTypes() == team);
            var list = players.Where(pc => pc.Is(team) && (!narrowed || only.Contains(pc.GetCustomRole()))).ToList();
            for (int i = max.GetInt(); i > 0 && list.Count > 0; i--)
            {
                int at = rand.Next(list.Count);
                chosen.Add(list[at]);
                list.RemoveAt(at);
            }
        }
        while (chosen.Count > count) chosen.RemoveAt(rand.Next(chosen.Count));
        return true;
    }

    /// <summary>選んだ人に付ける</summary>
    public static void Give(CustomRoles addon, List<PlayerControl> chosen)
    {
        foreach (var pc in chosen)
        {
            PlayerState.GetByPlayerId(pc.PlayerId).SetSubRole(addon);
            Logger.Info("属性設定:" + pc.Data?.PlayerName + " = " + pc.GetCustomRole() + " + " + addon, "AssignSubRoles");
        }
    }
}
