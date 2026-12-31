using System.Collections.Generic;
using System.Linq;
using TownOfHostL.Roles.Core;
using UnityEngine;

namespace TownOfHostL.Modules;

public static class RoleCopies
{
    internal const string SpeedKey = "RoleCopy";
    private static OptionItem on;
    private static readonly List<(FilterOptionItem of, OptionItem count, OptionItem color, Tuning tuning)> copies = new();
    private static readonly Dictionary<byte, (int slot, CustomRoles role)> owners = new();

    public static void SetupCustomOption()
    {
        copies.Clear();
        on = Craft.Toggle("RoleCopy", false);
        for (int i = 1; i <= Craft.Copies; i++)
        {
            int n = i;
            var of = Craft.Pick("RoleCopyOf", $"RoleCopyOf{i}", on);
            of.SetOptionName(() => Craft.Label("RoleCopyOf", n, $"copy{n}"));
            var count = Craft.Number("RoleCopyCount", 1, 15, 1, of, $"RoleCopyCount{i}").SetValueFormat(OptionFormat.Players);
            copies.Add((of, count, Craft.ColorOf("RoleCopyColor", (i * 5) % 12, of, $"RoleCopyColor{i}"), new Tuning(of, $"RoleCopy{i}.", TabGroup.ModMainSettings)));
        }
    }

    public static void Clear() => owners.Clear();

    public static void Assign()
    {
        owners.Clear();
        if (on == null || !on.GetBool() || !Craft.Active) return;
        for (int i = 0; i < copies.Count; i++)
        {
            var role = copies[i].of.GetRole();
            if (role == CustomRoles.NotAssigned) continue;
            var pool = Main.AllPlayerControls.Where(p => p.GetCustomRole() == role && !owners.ContainsKey(p.PlayerId)).ToList();
            for (int k = copies[i].count.GetInt(); k > 0 && pool.Count > 0; k--)
            {
                var pc = pool[IRandom.Instance.Next(pool.Count)];
                pool.Remove(pc);
                owners[pc.PlayerId] = (i, role);
                copies[i].tuning.Start(pc.PlayerId, SpeedKey);
                Logger.Info($"{pc.PlayerId}: {role.Key()} をコピー {i + 1} に", "RoleCopies");
            }
        }
    }

    private static bool TryGet(byte id, out int slot)
    {
        slot = -1;
        if (owners.Count == 0 || !owners.TryGetValue(id, out var o) || PlayerState.GetByPlayerId(id)?.GetNowMainRole() != o.role) return false;
        slot = o.slot;
        return true;
    }

    public static Tuning TuningOf(PlayerControl pc) => TryGet(pc.PlayerId, out int s) ? copies[s].tuning : null;

    public static void Rename(byte id, ref Color color, ref string text)
    {
        if (!TryGet(id, out int s)) return;
        var plain = Utils.GetRoleName(copies[s].of.GetRole());
        text = Craft.HasName("copy", s + 1) ? text.Replace(plain, Craft.NameOf("copy", s + 1)) : text + "'";
        if (Platform.HtmlColor.TryParse(Craft.Code(copies[s].color), out var c)) color = c;
    }
}
