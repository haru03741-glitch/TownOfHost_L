using System.Collections.Generic;
using System.Linq;
using TownOfHostL.Roles.Core;

namespace TownOfHostL;

class DisplayComingOut
{
    private static OptionItem Enable;
    private static Dictionary<CustomRoleTypes, OptionItem> EachTypes = [];
    private static Dictionary<CustomRoles, OptionItem> EachRoles = [];

    private static readonly string[] displayComingOut =
    [
        "displayComingOut.None", "displayComingOut.OK", "displayComingOut.Limit", "displayComingOut.NG",
    ];
    public enum EnableComingOut
    {
        None,
        OK,
        Limit,
        NG,
    }
    /// <summary>役職ごとの設定が無い役職 (NoComingOutOption) は None。別の役職の姿は元の役職の設定に従う</summary>
    public static EnableComingOut GetEnableComingOut(CustomRoles role)
    {
        if (EachRoles.TryGetValue(role, out var option)) return (EnableComingOut)option.GetValue();
        var alias = role.AliasOf();
        return alias != CustomRoles.NotAssigned && EachRoles.TryGetValue(alias, out option) ? (EnableComingOut)option.GetValue() : EnableComingOut.None;
    }

    public static void SetupCustomOption()
    {
        Enable = BooleanOptionItem.Create("DisplayComingOutEnable", false, TabGroup.ModMainSettings, true).SetColor(Palette.CrewmateBlue);

        SetupTypeComingOut();
    }
    private static void SetupTypeComingOut()
    {
        foreach (var type in CustomRolesHelper.AllRoleTypes)
        {
            if (type is CustomRoleTypes.Unit) continue;

            Dictionary<string, string> replacementDic = new() { { "%type%", Translator.GetString($"CustomRoleTypes.{type}") } };
            EachTypes[type] = BooleanOptionItem.Create("displayComingOut%type%", false, TabGroup.ModMainSettings, true).SetParent(Enable).SetKeyName($"displayComingOut.{type}");
            EachTypes[type].ReplacementDictionary = replacementDic;

            SetupRoleComingOut(type);

        }
    }
    private static void SetupRoleComingOut(CustomRoleTypes type)
    {
        foreach (var role in CustomRolesHelper.AllStandardRoles.Where(x => x.GetCustomRoleTypes() == type).ToArray())
        {
            if (role.HasRoleFlag(RoleFlags.NoComingOutOption)) continue;
            // 別の役職の姿 (殺した後の猫など) は元の役職の項目で足りる。入れると同じ名前の項目が 2 つ並ぶ
            if (role.AliasOf() != CustomRoles.NotAssigned) continue;

            var roleName = Utils.GetRoleName(role);
            Dictionary<string, string> replacementDic = new() { { "%role%", Utils.ColorString(Utils.GetRoleColor(role), roleName) } };
            EachRoles[role] = StringOptionItem.Create("displayComingOut%role%", displayComingOut, 0, TabGroup.ModMainSettings, true).SetParent(EachTypes[type]).SetKeyName($"displayComingOut.{role}").SetEnabled(() => RoleSet.Has(role));
            EachRoles[role].ReplacementDictionary = replacementDic;
        }
    }

    public static string GetString(CustomRoles role)
    {
        if (!Enable.GetBool()) return string.Empty;
        if (!EachTypes.TryGetValue(role.GetCustomRoleTypes(), out var typeOption) || !typeOption.GetBool()) return string.Empty;

        string coStr = string.Empty;
        switch (GetEnableComingOut(role))
        {
            case EnableComingOut.None:
                coStr = string.Empty;
                break;
            case EnableComingOut.OK:
                coStr = "<color=#c8e7fa>CO○</color><color=#ffffff>)</color>";
                break;
            case EnableComingOut.Limit:
                coStr = "<color=#ffd700>CO△</color><color=#ffffff>)</color>";
                break;
            case EnableComingOut.NG:
                coStr = "<color=#ff6347>CO×</color><color=#ffffff>)</color>";
                break;
        }
        return coStr;
    }

}