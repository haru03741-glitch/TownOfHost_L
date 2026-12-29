using System.Collections.Generic;
using System.Linq;
using System.Text;
using UnityEngine;
using TownOfHostL.Roles.AddOns.Common;
using TownOfHostL.Roles.Core;
using TownOfHostL.Roles.AddOns;
using TownOfHostL.Core;
using TownOfHostL.Roles.AddOns.Hamo;

namespace TownOfHostL;
public static class RoleText
{
    public static string GetDisplayRoleName(bool isMeeting, PlayerControl seer, PlayerControl seen = null)
    {
        seen ??= seer;
        bool enabled = TownOfHostL.Core.NativeObject.Same(seer, seen)
            || seen.GetCustomRole().IsSpectator()
            || (Main.VisibleTasksCount && !seer.Is(CustomRoles.AsistingAngel) && (GmOptions.IsGM(seer) ? GmOptions.Get(GmOptions.CanSeeRoles) : !seer.IsAlive() && !Options.GhostCantSeeOtherRoles.GetBool()));
        var view = new RoleNameView(enabled);

        if (seen.GetRoleClass() is { } seenRole)
        {
            view.Enabled |= seenRole.ShowsRoleTo(seer, isMeeting);
            seenRole.OverrideDisplayRoleNameAsSeen(seer, isMeeting, ref view);
        }
        view.Enabled |= HamoAddOns.Damudo.ShowsRole(seer, seen);
        view.Enabled |= SpecialMode.KnowsRole(seer, seen);
        view.Enabled |= TownOfHostL.Roles.AddOns.Common.LoverPair.KnowsRoleOf(seer, seen);

        if (seer.GetRoleClass() is { } seerRole)
        {
            view.Enabled |= seerRole.KnowsRoleOf(seen, isMeeting);
            seerRole.OverrideDisplayRoleNameAsSeer(seen, isMeeting, ref view);
        }

        if (seer.PlayerId == seen.PlayerId && seer.IsAlive() && HamoAddOns.Amnesia.Has(seer))
        {
            var (team, color) = HamoAddOns.Amnesia.TeamName(seer);
            view.SetMainRole(color, team, showAddons: true);
        }
        return Render(seen.PlayerId, view);
    }
    private static bool IsNowMainRole(byte playerId, Color color, string text)
    {
        var role = PlayerState.GetByPlayerId(playerId)?.GetNowMainRole() ?? CustomRoles.Crewmate;
        return color == Utils.GetRoleColor(role) && text == Utils.GetRoleName(role);
    }
    private static string Render(byte seenId, in RoleNameView view)
    {
        if (!view.Enabled) return "";
        if (view.Replaced != null) return view.Prefix + view.Replaced;
        if (view.MainChanged && !IsNowMainRole(seenId, view.MainColor, view.MainText))
        {
            var main = Utils.ColorString(view.MainColor, view.MainText);
            return view.Prefix + (view.MainShowAddons ? GetRoleNameText(seenId, showSubRole: true, mainRoleText: main) : main);
        }
        return view.Prefix + GetRoleNameText(seenId, showSubRole: view.ShowAddons);
    }
    public static string GetDisplayTeamMark(PlayerControl seer, PlayerControl seen = null)
    {
        seen ??= seer;
        bool enabled = false;

        if (Options.DisplayTeamMark.GetBool())
        {
            enabled = TownOfHostL.Core.NativeObject.Same(seer, seen)
                || seen.GetCustomRole().IsSpectator()
                || (Main.VisibleTasksCount && (GmOptions.IsGM(seer) ? GmOptions.Get(GmOptions.CanSeeRoles) : !seer.IsAlive() && !Options.GhostCantSeeOtherRoles.GetBool()));
        }

        enabled |= Main.VisibleTasksCount && !seer.IsAlive()
            && Options.GhostCantSeeOtherRoles.GetBool() && Options.GhostCanSeeOtherTeams.GetBool();

        return enabled ? Utils.GetTeamMark(seen.GetCustomRole(), 90) : "";
    }
    public static string GetRoleNameText(byte playerId, bool allWrite = false, bool showSubRole = true, string mainRoleText = null)
    {
        StringBuilder roleText = new();

        if (allWrite) showSubRole = false;
        var isTOHDisplay = Options.GetAddonShowModes() == AddonShowMode.TOH;

        var subRolesList = PlayerState.GetByPlayerId(playerId)?.SubRoles;
        if (subRolesList != null)
        {
            var count = subRolesList.Count;
            foreach (var subRole in subRolesList.Where(role => role.IsFirstWriteAddOn()))
            {
                var str = AddOnList.Get(subRole)?.PrefixKey ?? subRole.ToString();
                roleText.Append(Utils.ColorString(Utils.GetRoleColor(subRole), Translator.GetRoleString(str)));
                if (TownOfHostL.Roles.Ghost.GhostRoles.IsGhostRole(subRole)) roleText.Append("<color=#ffffff>＋</color>");
                count--;
            }
            if (showSubRole && !isTOHDisplay)
            {
                if (count >= 2 && Options.GetAddonShowModes() == AddonShowMode.Default)
                {
                    roleText.Insert(0, Utils.ColorString(Color.gray, "＋"));
                }
                else
                {
                    int i = 0;
                    foreach (var subRole in subRolesList)
                    {
                        if (subRole.IsFirstWriteAddOn()) continue;

                        roleText.Append(Utils.ColorString(Utils.GetRoleColor(subRole), Utils.GetRoleName(subRole)));
                        i++;
                        if (i % 2 == 0) roleText.Append('\n');
                    }
                }
            }
        }

        roleText.Append(allWrite ? GetAllMainRoleText(playerId) : mainRoleText ?? GetDisplayMainRole(playerId));

        if (allWrite)
        {
            string subRoleMarks = GetSubRoleMarks(subRolesList);
            if (subRoleMarks != string.Empty)
            {
                roleText.Append($" / {GetSubRoleMarks(subRolesList)}");
            }
        }
        else if (showSubRole && isTOHDisplay)
        {
            string subRoleMarks = GetSubRoleMarks(subRolesList);
            if (roleText.ToString() != string.Empty && subRoleMarks != string.Empty)
                roleText.Append((subRolesList.Count >= 2) ? "\n" : " ").Append(subRoleMarks);
        }

        return roleText.ToString();
    }

    public static string GetDisplayMainRole(byte playerId, bool disableColor = false)
    {
        var sb = new StringBuilder();
        var MainRoles = PlayerState.GetByPlayerId(playerId)?.MainRoleList;

        if (MainRoles == null || MainRoles.Count == 0) return "";

        if (Main.ShowChangeMainRole.Contains(playerId) && MainRoles.Count >= 2)
        {
            var PreviousRole = MainRoles[^2];
            if (disableColor)
            {
                sb.Append(Utils.GetRoleName(PreviousRole));
                sb.Append(" ⇒ ");
            }
            else
            {
                sb.Append(Utils.ColorString(Utils.GetRoleColor(PreviousRole), Utils.GetRoleName(PreviousRole)));
                sb.Append(Utils.ColorString(Color.white, " ⇒ "));
            }
        }
        var roleClass = CustomRoleManager.GetByPlayerId(playerId);
        var NowRole = roleClass?.DisplayedRole ?? MainRoles.Last();
        (Color color, string text) = (Utils.GetRoleColor(NowRole), Utils.GetRoleName(NowRole));

        roleClass?.ApplyShownMainRole(ref color, ref text);
        text += Modules.RoleMerge.NameTail(playerId, NowRole);
        Modules.RoleCopies.Rename(playerId, ref color, ref text);

        sb.Append(disableColor ? text : Utils.ColorString(color, text));

        sb.Append(disableColor ? Modules.RoleMoves.Tail(NowRole).RemoveHtmlTags() : Modules.RoleMoves.Tail(NowRole));
        return sb.ToString();
    }

    public static string GetAllMainRoleText(byte playerId, bool disableColor = false)
    {
        var MainRoles = PlayerState.GetByPlayerId(playerId)?.MainRoleList;
        if (MainRoles == null) return "";
        var sb = new StringBuilder();

        bool first = true;
        foreach (var role in MainRoles)
        {
            if (disableColor)
            {
                if (!first) sb.Append("⇒");
                sb.Append(Utils.GetRoleName(role));
            }
            else
            {
                if (!first) sb.Append(Utils.ColorString(Color.gray, "⇒"));
                sb.Append(Utils.ColorString(Utils.GetRoleColor(role), Utils.GetRoleName(role)));
            }
            first = false;
        }
        return sb.ToString();
    }

    public static string GetSubRoleMarks(List<CustomRoles> subRolesList)
    {
        var sb = new StringBuilder(100);
        if (subRolesList != null)
        {
            foreach (var subRole in subRolesList)
            {
                if (subRole.IsFirstWriteAddOn()) continue;
                var mark = AddOnList.Get(subRole)?.Mark;
                if (mark != null) sb.Append(mark);
            }
        }
        return sb.ToString();
    }
}