using System;
using System.Linq;
using TownOfHostL.Roles.Core;

using static TownOfHostL.Translator;

namespace TownOfHostL.Core.Modes;

public static class VanillaHnsCommands
{
    public static bool TryRun(PlayerControl player, string[] args)
    {
        args = args.Where(a => a != "").ToArray();
        if (args.Length == 0 || player == null) return false;
        bool host = player.AmOwner;
        if (!host && ChatCommandTable.Find(args[0])?.IsRestricted == true) return false;
        var answer = Answer(args);
        if (answer == null) return false;
        if (host) TownOfHostL.Modules.HostNote.Post(answer);
        else if (ChatCommands.TryTakeReplySlot(player)) VanillaHideAndSeekRoles.SendChatTo(player.OwnerId, answer);
        return true;
    }

    private static string Answer(string[] args)
    {
        switch (args[0].ToLowerInvariant())
        {
            case "/h":
            case "/help":
                if (args.Length < 2 || args[1].ToLowerInvariant() is not ("r" or "roles")) return null;
                return args.Length == 2 ? Help() : Describe(string.Join(" ", args.Skip(2)));
            case "/r":
            case "/hr":
                return args.Length < 2 ? Help() : Describe(string.Join(" ", args.Skip(1)));
            case "/n":
            case "/now":
                if (args.Length > 2 && args[1].ToLowerInvariant() is "r" or "roles") return Describe(string.Join(" ", args.Skip(2)));
                return args.Length < 2 || args[1].ToLowerInvariant() is "r" or "roles" ? Settings() : null;
            default:
                return null;
        }
    }

    private static string RoleName(CustomRoles role) => GetString(role.Key());

    private static string Help()
        => string.Format(GetString("VanillaHns.Help"), string.Join(", ", CustomRolesHelper.AllHASRoles.Select(RoleName)));

    private static string Describe(string name)
    {
        foreach (var role in CustomRolesHelper.AllHASRoles)
        {
            var key = role.Key();
            if (!name.Equals(RoleName(role), StringComparison.OrdinalIgnoreCase)
                && !name.Equals(key, StringComparison.OrdinalIgnoreCase)
                && !name.Equals(key["HAS".Length..], StringComparison.OrdinalIgnoreCase)) continue;
            return $"{RoleName(role)}\n{GetString(key + "InfoLong")}";
        }
        return null;
    }

    private static string Settings()
    {
        var lines = CustomRolesHelper.AllHASRoles
            .Where(role => role.IsEnable())
            .Select(role => $"{RoleName(role)}: {role.GetChance()}% ×{role.GetCount()}")
            .ToList();
        foreach (var opt in new[] { Options.VanillaHnsSeekers, Options.VanillaHnsTimeOnKill, Options.VanillaHnsSeekerRole, Options.VanillaHnsGhostGuard, Options.VanillaHnsCatch, Options.VanillaHnsRise, Options.VanillaHnsFury, Options.VanillaHnsDash, Options.VanillaHnsLastSpeed })
            if (opt.CurrentValue != opt.DefaultValue) lines.Add($"{opt.GetName(disableColor: true)}: {opt.GetString().RemoveHtmlTags()}");
        return lines.Count == 0 ? GetString("VanillaHns.NoRoles") : string.Join("\n", lines);
    }
}
