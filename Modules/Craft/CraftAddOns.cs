using System.Collections.Generic;
using System.Linq;
using TownOfHostL.Attributes;
using TownOfHostL.Roles.AddOns;
using TownOfHostL.Roles.Core;

namespace TownOfHostL.Modules;

public static class CraftAddOns
{
    private static readonly OptionItem[] colors = new OptionItem[Craft.AddOns];
    private static readonly Tuning[] tunings = new Tuning[Craft.AddOns];
    private static readonly HashSet<byte>[] owners = Enumerable.Range(0, Craft.AddOns).Select(_ => new HashSet<byte>()).ToArray();

    private static CustomRoles RoleOf(int i) => CustomRoles.CraftAddOn1 + i;
    public static bool Is(CustomRoles role) => role is >= CustomRoles.CraftAddOn1 and < CustomRoles.CraftAddOn1 + Craft.AddOns;
    public static string NameOf(CustomRoles role) => Craft.NameOf("addon", role - CustomRoles.CraftAddOn1 + 1);
    public static string CodeOf(CustomRoles role) => Craft.Code(colors[role - CustomRoles.CraftAddOn1]);

    public static readonly AddOnInfo[] Infos = Enumerable.Range(0, Craft.AddOns).Select(Make).ToArray();
    private static AddOnInfo Make(int i) => new(
        RoleOf(i),
        AddOnGroup.Buff,
        "#ffc45c",
        "①②③"[i].ToString(),
        setupOptions: () => Setup(i),
        onAdd: id => { owners[i].Add(id); tunings[i].Start(id, $"CraftAddOn{i}"); },
        chatCommand: $"属性{i + 1}",
        assignAtRandom: true);

    private static void Setup(int i)
    {
        TownOfHostL.Options.SetupRoleOptions(TabGroup.Addons, RoleOf(i));
        var parent = TownOfHostL.Options.CustomRoleSpawnChances[RoleOf(i)];
        colors[i] = Craft.ColorOf("CraftAddOnColor", (i * 3 + 3) % 12, parent, $"CraftAddOnColor{i + 1}", TabGroup.Addons);
        tunings[i] = new Tuning(parent, $"CraftAddOn{i + 1}.", TabGroup.Addons);
    }

    [GameModuleInitializer]
    public static void Init()
    {
        foreach (var o in owners) o.Clear();
    }

    public static bool Anyone => owners.Any(o => o.Count > 0);
    public static IEnumerable<Tuning> On(PlayerControl pc)
    {
        for (int i = 0; i < owners.Length; i++)
            if (owners[i].Contains(pc.PlayerId) && pc.Is(RoleOf(i))) yield return tunings[i];
    }
}
