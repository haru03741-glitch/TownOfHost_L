using System;
using System.Collections.Generic;
using System.Linq;
using TownOfHostL.Roles.Core;

namespace TownOfHostL.Modules.RoleAnim;

internal sealed class Script
{
    internal sealed record Step(string[][][] Groups);

    public string[] Cast = Array.Empty<string>();
    public readonly List<Step> Steps = new();

    private static Dictionary<string, string> lines;

    public static Script Of(CustomRoles role)
    {
        lines ??= Art.ReadText("scripts.txt").Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0 && l[0] != '#')
            .Select(l => (l, at: l.IndexOf(':'))).Where(x => x.at > 0).GroupBy(x => x.l[..x.at].Trim()).ToDictionary(g => g.Key, g => g.Last().l[(g.Last().at + 1)..]);
        var own = role.Key() + "Anim";
        if (Translator.HasString(own) && Parse(Translator.GetString(own)) is { } mine) return mine;
        var name = role.Key();
        for (int hop = 0; hop < 4 && lines.TryGetValue(name, out var text); hop++)
        {
            if (text.TrimStart().StartsWith('=')) { name = text.Trim()[1..].Trim(); continue; }
            if (Parse(text) is { } found) return found;
            break;
        }
        return Parse(lines.GetValueOrDefault(role.GetCustomRoleTypes() switch
        {
            CustomRoleTypes.Impostor => "_Impostor",
            CustomRoleTypes.Madmate => "_Madmate",
            CustomRoleTypes.Neutral => "_Neutral",
            _ => role.IsAddOn() || role.IsOtherAddOn() ? "_AddOn" : "_Crewmate",
        }, "me50 | = w 1")) ?? new Script();
    }

    private static Script Parse(string text)
    {
        var parts = text.Split('|');
        if (parts.Length < 2) return null;
        var s = new Script { Cast = Words(parts[0]) };
        foreach (var part in parts.Skip(1))
        {
            int at = part.IndexOf('=');
            var groups = part[(at + 1)..].Split(';').Select(g => g.Split('&').Select(Words).Where(w => w.Length > 0).ToArray()).Where(g => g.Length > 0).ToArray();
            s.Steps.Add(new Step(groups));
        }
        return s.Steps.Count > 0 ? s : null;
    }

    private static string[] Words(string s) => s.Split((char[])null, StringSplitOptions.RemoveEmptyEntries);
}
