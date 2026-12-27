using System;
using System.Collections.Generic;
using System.Linq;
using TownOfHostL.Roles.Core;

namespace TownOfHostL;

/// <summary>役職や属性を何個でも選ぶ設定。中身は役職を 1 つ選ぶ設定 (FilterOptionItem) の並びで、画面には 1 行で出す</summary>
public sealed class AssignOptionItem
{
    private const int Slots = 12;
    private readonly List<FilterOptionItem> slots = new(Slots);

    public static AssignOptionItem Create(SimpleRoleInfo roleInfo, Enum name, int defaultIndex, bool isSingleValue, OptionItem parent = null,
        bool imp = false, bool mad = false, bool crew = false, bool neu = false, bool addon = false, params CustomRoles[] notassing)
    {
        var option = new AssignOptionItem();
        for (int i = 0; i < Slots; i++)
        {
            var slot = FilterOptionItem.Create(roleInfo, name, defaultIndex, isSingleValue, parent, imp, mad, crew, neu, addon, () => notassing);
            slot.SetKeyName($"{name}{i}");
            option.slots.Add(slot);
        }
        FilterOptionItem.LinkCollapsed(", ", null, option.slots.ToArray());
        return option;
    }

    public AssignOptionItem SetEnabled(Func<bool> value)
    {
        foreach (var slot in slots) slot.SetEnabled(value);
        return this;
    }
    public List<CustomRoles> GetNowRoleValue()
        => slots.Select(s => s.GetRole()).Where(r => r != CustomRoles.NotAssigned).Distinct().ToList();
    public bool GetBool() => slots.Any(s => s.GetRole() != CustomRoles.NotAssigned);
}
