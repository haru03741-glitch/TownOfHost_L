using System.Collections.Generic;
using System.Linq;
using System.Text;

using TownOfHostL.Roles.Core;

using static TownOfHostL.Translator;

namespace TownOfHostL;

public static class WinPriority
{
    private static readonly HashSet<CustomRoles> RideOnly =
    [
        CustomRoles.Opportunist, CustomRoles.Pursuer, CustomRoles.SchrodingerCat, CustomRoles.SchrodingerCatKiller,
        CustomRoles.ShiftApprove, CustomRoles.Freeter, CustomRoles.Ogre, CustomRoles.Totocalcio, CustomRoles.StrayCat,
        CustomRoles.Autocrat, CustomRoles.BakeCat, CustomRoles.Banker, CustomRoles.Chameleon, CustomRoles.Connector, CustomRoles.Cupid,
        CustomRoles.Duelist, CustomRoles.Fool, CustomRoles.LifeSaver, CustomRoles.Obolus, CustomRoles.Pharaoh,
    ];

    public static void EnsureOption(SimpleRoleInfo info)
    {
        if (info == null || info.CustomRoleType != CustomRoleTypes.Neutral) return;
        if (SoloWinOption.AllData.ContainsKey(info.RoleName)) return;
        if (!IsListed(info)) return;
        SoloWinOption.Create(info);
    }

    private static bool IsListed(SimpleRoleInfo info)
        => !info.RoleName.IsDontShowOptionRole()
        && Options.CustomRoleSpawnChances.TryGetValue(info.RoleName, out var spawn) && !spawn.IsHidden;

    public static int Of(CustomWinner winner)
    {
        var role = (CustomRoles)winner;
        var best = SoloWinOption.AllData.TryGetValue(role, out var own) ? own.OptionWin.GetInt() : -1;
        foreach (var info in CustomRoleManager.AllRolesInfo.Values)
        {
            var faction = info.KillingFaction;
            if (faction == null || faction.Winner != winner) continue;
            foreach (var member in faction.WinnerRoles.Append(info.RoleName))
            {
                if (!member.IsEnable() || !SoloWinOption.AllData.TryGetValue(member, out var opt)) continue;
                if (opt.OptionWin.GetInt() > best) best = opt.OptionWin.GetInt();
            }
        }
        return best;
    }

    public static bool CanRide(CustomRoles role)
        => !SoloWinOption.AllData.TryGetValue(role, out var d) || d.OptionWin.GetInt() >= CustomWinnerHolder.WinPriority;

    public static int OfRole(CustomRoles role)
        => SoloWinOption.AllData.TryGetValue(role, out var d) ? d.OptionWin.GetInt() : -1;

    public static void Command(ChatCommandContext c, byte sendTo)
    {
        if (Options.HideGameSettings.GetBool() && sendTo != byte.MaxValue)
        {
            Utils.SendMessageAutoSplit(GetString("Message.HideGameSettings"), true, sendTo: sendTo);
            return;
        }
        var all = c.Args.Skip(1).Any(a => a is "all" or "a" or "全部" or "全");
        var neutrals = CustomRoleManager.AllRolesInfo.Values
            .Where(i => i.CustomRoleType == CustomRoleTypes.Neutral && IsListed(i))
            .Where(i => RoleSet.Has(i.RoleName) && (all || i.RoleName.IsEnable()))
            .ToArray();

        var sb = new StringBuilder();
        sb.Append(GetString("WinPriority.Head")).Append('\n');
        var ranked = neutrals.Where(i => SoloWinOption.AllData.ContainsKey(i.RoleName) && !RideOnly.Contains(i.RoleName))
            .OrderByDescending(i => OfRole(i.RoleName)).ThenBy(i => i.ConfigId).ToArray();
        if (ranked.Length == 0) sb.Append(GetString(all ? "WinPriority.None" : "WinPriority.NoneEnabled")).Append('\n');
        int? last = null;
        foreach (var info in ranked)
        {
            var p = OfRole(info.RoleName);
            var num = last == p ? "　　" : $"<b>{p,2}</b>";
            last = p;
            sb.Append(num).Append("　").Append(Utils.ColorString(Utils.GetRoleColor(info.RoleName), Utils.GetRoleName(info.RoleName))).Append('\n');
        }
        sb.Append(GetString("WinPriority.Base")).Append('\n');
        var riders = neutrals.Where(i => RideOnly.Contains(i.RoleName)).ToArray();
        if (riders.Length > 0)
        {
            sb.Append(GetString("WinPriority.Riders"))
              .Append(string.Join("・", riders.OrderByDescending(i => OfRole(i.RoleName)).Select(i => $"{Utils.ColorString(Utils.GetRoleColor(i.RoleName), Utils.GetRoleName(i.RoleName))} <b>{System.Math.Max(0, OfRole(i.RoleName))}</b>")))
              .Append('\n');
        }
        sb.Append(GetString("WinPriority.Foot"));
        Utils.SendMessageAutoSplit(sb.ToString(), true, GetString("WinPriority.Title"), sendTo);
    }
}
