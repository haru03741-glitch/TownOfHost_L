using System.Text;
using UnityEngine;

using TownOfHostL;
using TownOfHostL.Roles.AddOns.Common;
using TownOfHostL.Roles.Core;
using TownOfHostL.Roles.Crewmate;
using TownOfHostL.Roles.Impostor;
using TownOfHostL.Roles.Neutral;

using TownOfHostL.Core.Modes;
using TownOfHostL.Roles.AddOns;

namespace TownOfHostL.Core;

public static class NameParts
{
    public static StringBuilder AppendMark(StringBuilder sb, PlayerControl seer, PlayerControl seen, bool isMeeting)
    {
        sb.Append(seer.GetRoleClass()?.GetMark(seer, seen, isMeeting));
        sb.Append(Modules.RoleMerge.Extra(seer)?.GetMark(seer, seen, isMeeting));
        sb.Append(CustomRoleManager.GetMarkOthers(seer, seen, isMeeting));
        sb.Append(Lovers.GetMark(seer, seen));
        sb.Append(LoverPair.GetMark(seer, seen));
        return sb;
    }
    public static StringBuilder AppendSelfMark(StringBuilder sb, PlayerControl seer, bool isMeeting)
    {
        AppendMark(sb, seer, null, isMeeting);
        return AppendReportMark(sb, seer);
    }
    public static StringBuilder AppendReportMark(StringBuilder sb, PlayerControl seer)
    {
        if (ReportDeadBodyPatch.DontReportMarkList.Contains(seer.PlayerId))
            sb.Append(Utils.ColorString(Palette.Orange, "◀×"));
        return sb;
    }

    public static StringBuilder AppendSuffix(StringBuilder sb, PlayerControl seer, PlayerControl seen, bool isMeeting)
    {
        sb.Append(Modules.GavelAbility.Swap(seer, seer.GetRoleClass()?.GetSuffix(seer, seen, isMeeting), isMeeting));
        sb.Append(Modules.GavelAbility.Swap(seer, Modules.RoleMerge.Extra(seer)?.GetSuffix(seer, seen, isMeeting), isMeeting));
        sb.Append(CustomRoleManager.GetSuffixOthers(seer, seen, isMeeting));
        foreach (var subRole in seer.GetCustomSubRoles())
        {
            var getSuffix = AddOnList.Get(subRole)?.GetSuffix;
            if (getSuffix != null) sb.Append(getSuffix(seer, seen, isMeeting));
        }
        if (isMeeting && (seen == null || NativeObject.Same(seer, seen))) sb.Append(RandomSpawn.NextRoomText(seer.PlayerId));
        if (!isMeeting)
        {
            sb.Append(TargetDeadArrow.GetDeadBodiesArrow(seer, seen ?? seer));
            if (seen == null || NativeObject.Same(seer, seen)) AppendOwnNotice(sb, seer);
        }
        return sb;
    }
    private static void AppendOwnNotice(StringBuilder sb, PlayerControl seer)
    {
        if (ModeCatalog.IsCatchCat || (!seer.AmOwner && MeetingStates.FirstMeeting && Options.ChangeNameToRoleInfo.GetBool()))
            AppendLine(sb, Utils.ColorString(seer.GetRoleColor(), seer.GetRoleInfo()));
    }
    public static void AppendLine(StringBuilder sb, string text)
    {
        if (string.IsNullOrEmpty(text)) return;
        text = text.Trim('\r', '\n');
        if (text.Length == 0) return;
        if (sb.Length > 0) sb.Append("\r\n");
        sb.Append(text);
        for (int open = Count(text, "<size=") - Count(text, "</size>"); open > 0; open--) sb.Append("</size>");
    }
    private static int Count(string text, string part)
    {
        int count = 0;
        for (int at = text.IndexOf(part, System.StringComparison.Ordinal); at >= 0; at = text.IndexOf(part, at + part.Length, System.StringComparison.Ordinal)) count++;
        return count;
    }
    public static StringBuilder AppendSeenSuffix(StringBuilder sb, PlayerControl seer, PlayerControl seen, bool isMeeting)
    {
        AppendLine(sb, Modules.AfkDetector.NameText(seer, seen, isMeeting));
        AppendLine(sb, CustomRoleManager.GetLowerTextOthers(seer, seen, isMeeting));
        int lower = sb.Length;
        AppendSuffix(sb, seer, seen, isMeeting);
        if (lower > 0 && sb.Length > lower && sb[lower] is not ('\r' or '\n')) sb.Insert(lower, "\r\n");
        return sb;
    }
    public static StringBuilder AppendSelfLower(StringBuilder sb, PlayerControl seer, bool isMeeting)
    {
        AppendLine(sb, VentEnterTask.GetLowerText(seer, isForMeeting: isMeeting));
        AppendLine(sb, HamoMeeting.LowerText(seer, isMeeting));
        AppendLine(sb, Modules.GavelAbility.Swap(seer, seer.GetRoleClass()?.GetLowerText(seer, isForMeeting: isMeeting), isMeeting));
        AppendLine(sb, Modules.GavelAbility.Swap(seer, Modules.RoleMerge.Extra(seer)?.GetLowerText(seer, isForMeeting: isMeeting), isMeeting));
        if (Modules.GavelAbility.Hint(seer, isMeeting, sb.ToString()) is { Length: > 0 } gavel) AppendLine(sb, $"<size=60%>{gavel}</size>");
        AppendLine(sb, CustomRoleManager.GetLowerTextOthers(seer, isForMeeting: isMeeting));
        return sb;
    }

    public static string DeathReason(PlayerControl seer, PlayerControl seen)
        => seer.KnowDeathReason(seen)
            ? (HamoGhost.SeesKillerColor(seer)
                ? $"({Utils.GetVitalText(seen.PlayerId, true)})"
                : $"({Utils.ColorString(Utils.GetRoleColor(CustomRoles.Doctor), Utils.GetVitalText(seen.PlayerId))})")
            : "";

    public static bool HideSeenName(bool isMeeting)
    {
        if (isMeeting) return false;
        if (SuddenDeath.HidesNames) return true;
        if (Utils.IsActive(SystemTypes.Comms) && Options.CommsCamouflage.GetBool() && !Options.IsSyncColorMode) return true;
        return false;
    }

    public static bool EveryoneNeedsSeenNames()
    {
        if ((Utils.IsActive(SystemTypes.Comms) && Options.CommsCamouflage.GetBool())
            || ModeCatalog.IsCatchCat
            || Options.GetNameChangeModes() == NameChange.Crew
            || PortedRole.AnyTemporaryName) return true;
        foreach (var needs in CustomRoleManager.EveryoneNeedsSeenNamesOthers)
        {
            try { if (needs()) return true; }
            catch (System.Exception ex) { Logger.Exception(ex, "EveryoneNeedsSeenNames"); }
        }
        return false;
    }

    public static bool NeedsSeenNames(PlayerControl seer)
        => seer.Data.IsDead || !seer.IsAlive()
            || seer.GetCustomRole().IsImpostor()
            || PlayerState.GetByPlayerId(seer.PlayerId)?.TargetColorData.Count > 0
            || seer.IsCountedNeutralKiller()
            || seer.GetRoleClass()?.NeedsSeenNames == true || Modules.RoleMerge.Extra(seer)?.NeedsSeenNames == true
            || PlayerTraits.NeedsSeenNames(seer)
            || PlayerTraits.SeesDeathReason(seer)
            || HamoMadmate.SeesImpostors(seer)
            || VentEnterTask.HaveTask(seer)
            || GuessCommand.NeedsNumbers(seer);

    public static string TeamText(PlayerControl seen)
    {
        var role = seen.GetCustomRole();
        if (role.IsImpostor() || role.IsMadmate())
            return Translator.GetString("TeamImpostor").Color(Palette.ImpostorRed);
        if (role.IsNeutral())
            return Translator.GetString("Neutral").Color(Palette.Orange);
        return Translator.GetString("TeamCrewmate").Color(Palette.CrewmateBlue);
    }
}
