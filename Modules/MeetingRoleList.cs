using System.Collections.Generic;
using System.Linq;
using TownOfHostL.Core.Modes;
using TownOfHostL.Roles;
using TownOfHostL.Roles.Core;
using UnityEngine;
using static TownOfHostL.Translator;

namespace TownOfHostL.Modules;

public static class MeetingRoleList
{
    private const string FormatTag = "<size=70%><line-height=1.96pic>";
    private static readonly string[] OffOn = { "ColoredOff", "ColoredOn" };

    private static readonly (CustomRoleTypes Type, string Key, string Color)[] Teams =
    {
        (CustomRoleTypes.Impostor, "MeetingRoleList.Impostor", "#ff1919"),
        (CustomRoleTypes.Madmate, "MeetingRoleList.Madmate", "#ff7f50"),
        (CustomRoleTypes.Crewmate, "MeetingRoleList.Crewmate", "#8cffff"),
        (CustomRoleTypes.Neutral, "MeetingRoleList.Neutral", "#ffb400"),
    };

    private static OptionItem Enabled, From, ShowCount, HideDead, FirstOnly, ShowAddons;
    private static readonly Dictionary<CustomRoleTypes, OptionItem> TeamShown = new();

    public static void SetupCustomOption()
    {
        Enabled = StringOptionItem.Create("MeetingRoleList", OffOn, 0, TabGroup.ModMainSettings, false)
            .SetColor(new Color32(255, 180, 0, 255))
            .SetGameMode(CustomGameMode.Standard);
        From = Child("MeetingRoleListFrom", new[] { "MeetingRoleListFrom.Assigned", "MeetingRoleListFrom.Enabled" }, 0);
        foreach (var (type, _, _) in Teams)
            TeamShown[type] = Child("MeetingRoleList" + type, OffOn, 1);
        ShowAddons = Child("MeetingRoleListAddons", OffOn, 0);
        ShowCount = Child("MeetingRoleListCount", OffOn, 0);
        HideDead = Child("MeetingRoleListHideDead", OffOn, 0);
        FirstOnly = Child("MeetingRoleListFirstOnly", OffOn, 0);
    }

    private static OptionItem Child(string name, string[] choices, int first)
        => StringOptionItem.Create(name, choices, first, TabGroup.ModMainSettings, false).SetParent(Enabled)
            .SetGameMode(CustomGameMode.Standard);

    public static void OnMeetingStart()
    {
        if (!AmongUsClient.Instance.AmHost || Enabled == null || !Enabled.GetBool() || !ModeCatalog.Current.UsesStandardRoles) return;
        if (FirstOnly.GetBool() && !MeetingStates.FirstMeeting) return;
        var roles = From.GetValue() == 0 ? Assigned() : FromSettings();
        var blocks = new List<string>();
        foreach (var (type, key, color) in Teams)
        {
            if (!TeamShown[type].GetBool()) continue;
            var rows = Rows(roles.Where(kv => kv.Key < CustomRoles.StartAddon && kv.Key.GetCustomRoleTypes() == type));
            if (rows == "" && type == CustomRoleTypes.Madmate) continue;
            blocks.Add($"<{color}><b>{GetString(key)}</b></color>\n{(rows == "" ? GetString("MeetingRoleList.None") : rows)}");
        }
        if (ShowAddons.GetBool())
        {
            var rows = Rows(roles.Where(kv => kv.Key > CustomRoles.StartAddon));
            if (rows != "") blocks.Add($"<b>{GetString("Addons")}</b>\n{rows}");
        }
        if (blocks.Count == 0) return;
        var title = GetString(From.GetValue() == 0 ? "MeetingRoleList.TitleAssigned" : "MeetingRoleList.TitleEnabled");
        Utils.SendBlocks(blocks, $"【{title}】".Color(Color.yellow), byte.MaxValue, FormatTag);
    }

    private static string Rows(IEnumerable<KeyValuePair<CustomRoles, int>> roles)
    {
        var counts = roles.ToDictionary(kv => kv.Key, kv => kv.Value);
        return string.Join("\n", RoleOrder.Sort(counts.Keys).Select(role =>
            "・" + Utils.ColorString(Utils.GetRoleColor(role), Utils.GetRoleName(role)) + (ShowCount.GetBool() ? $" ×{counts[role]}" : "")));
    }

    private static bool Listed(CustomRoles role)
        => role is not (CustomRoles.NotAssigned or CustomRoles.NormalImpostor) && !role.IsVanilla() && !role.IsSpectator();

    private static Dictionary<CustomRoles, int> Assigned()
    {
        var counts = new Dictionary<CustomRoles, int>();
        foreach (var state in PlayerState.AllPlayerStates.Values)
        {
            if (state.GetNowMainRole().IsSpectator() || HideDead.GetBool() && state.IsDead) continue;
            foreach (var role in state.SubRoles.Prepend(state.GetNowMainRole()))
                if (Listed(role)) counts[role] = counts.GetValueOrDefault(role) + 1;
        }
        return counts;
    }

    private static Dictionary<CustomRoles, int> FromSettings()
    {
        var counts = new Dictionary<CustomRoles, int>();
        foreach (var role in CustomRolesHelper.AllStandardRoles.Where(r => r.IsEnable()))
            foreach (var unit in role.GetAssignUnitRolesArray().Prepend(role).Distinct())
                if (Listed(unit) && !RoleDraft.IsBanned(unit)) counts[unit] = Mathf.Max(counts.GetValueOrDefault(unit), role.GetCount());
        foreach (var role in CustomRolesHelper.AllAddOnRoles)
            if (role.IsEnable() && Listed(role)) counts[role] = role.GetCount();
        return counts;
    }
}
