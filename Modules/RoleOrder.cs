using System.Collections.Generic;
using System.Linq;
using TownOfHostL.Roles.Core;
using TownOfHostL.SettingsUI;
using UnityEngine;

namespace TownOfHostL;

public static class RoleOrder
{
    private static Dictionary<CustomRoles, int> keys;
    private static Dictionary<CustomRoles, TabGroup> tabs;
    private static int builtFor = -1;

    private static void Build()
    {
        int stamp = OptionItem.AllOptions.Count * 4096 + Options.CustomRoleSpawnChances.Count;
        if (keys != null && builtFor == stamp) return;
        var all = OptionItem.AllOptions;
        var indexOf = new Dictionary<OptionItem, int>(all.Count);
        for (int i = 0; i < all.Count; i++) indexOf.TryAdd(all[i], i);
        keys = new();
        tabs = new();
        foreach (var (role, option) in Options.CustomRoleSpawnChances)
        {
            if (option == null || !indexOf.TryGetValue(option, out var i)) continue;
            int tab = System.Array.IndexOf(RoleCatalog.Tabs, option.Tab);
            if (tab < 0) tab = RoleCatalog.Tabs.Length;
            keys[role] = tab * 1_000_000 + i;
            tabs[role] = option.Tab;
        }
        builtFor = stamp;
    }

    public static int Key(CustomRoles role)
    {
        Build();
        return keys.TryGetValue(role, out var k) ? k : int.MaxValue;
    }

    public static IEnumerable<CustomRoles> Sort(IEnumerable<CustomRoles> roles) => roles.OrderBy(Key);

    public static TabGroup? TabOf(CustomRoles role)
    {
        Build();
        return tabs.TryGetValue(role, out var t) ? t : null;
    }

    public static string Header(TabGroup tab)
    {
        var color = TownOfHostL.Platform.HtmlColor.ToRgb(GameSettingMenuPatch.CatColor(tab));
        return $"<#{color}><b>■{Translator.GetString("MenuCat." + tab)}</b></color>";
    }
}
