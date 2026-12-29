using Hazel;

using TownOfHostL.Roles.Core;
using TownOfHostL.Roles.Impostor;
using TownOfHostL.Roles.Neutral;

namespace TownOfHostL
{
    public static partial class NameColorManager
    {
        public static string ApplyNameColorData(this string name, PlayerControl seer, PlayerControl target, bool isMeeting)
        {
            if (!AmongUsClient.Instance.IsGameStarted) return name;
            if (isMeeting && (seer.GetRoleClass()?.HidesNameColorInMeeting(target) ?? false)) return PlainMeetingName(name);
            if (Options.IsSyncColorMode && isMeeting) return PlainMeetingName(name);

            if (!TryGetData(seer, target, out var colorCode))
            {
                if (KnowTargetRoleColor(seer, target, isMeeting))
                    colorCode = target.GetRoleColorCode();
                else if (JackalTeamSees(seer, target, isMeeting))
                    colorCode = Utils.GetRoleColorCode(CustomRoles.Jackal);
            }
            if (seer.PlayerId == target.PlayerId && TownOfHostL.Roles.AddOns.Hamo.HamoAddOns.Amnesia.TryGetSelfColor(seer, out var team))
                colorCode = TownOfHostL.Platform.HtmlColor.ToRgb(team);
            colorCode = CustomRoleManager.ApplyNameColorOthers(seer, target, colorCode);

            string openTag = "", closeTag = "";
            if (colorCode != "")
            {
                if (!colorCode.StartsWith('#'))
                    colorCode = "#" + colorCode;
                openTag = $"<color={colorCode}>";
                closeTag = "</color>";
            }
            else if (isMeeting) return PlainMeetingName(name);
            return openTag + name + closeTag;
        }
        public static string PlainMeetingName(string name) => $"<color=#ffffff>{name}</color>";
        private static bool KnowTargetRoleColor(PlayerControl seer, PlayerControl target, bool isMeeting)
        {
            return TownOfHostL.Core.NativeObject.Same(seer, target)
                || target.GetCustomRole().IsSpectator()
                || (seer.Is(CustomRoleTypes.Impostor) && target.Is(CustomRoleTypes.Impostor) && !seer.IsLoneImpostor() && !target.IsLoneImpostor())
                || (target.GetRoleClass()?.ShowsRoleColorToAll(isMeeting) ?? false)
                || HamoMadmate.SeesImpostor(seer, target)
                || TownOfHostL.Roles.AddOns.Common.LoverPair.KnowsRoleOf(seer, target)
                || (seer.GetRoleClass()?.KnowsRoleColorOf(target, isMeeting) ?? false)
                || (Modules.RoleMerge.Extra(seer)?.KnowsRoleColorOf(target, isMeeting) ?? false) || Modules.RoleMoves.Knows(seer, target);
        }
        public static bool KnowsMate(PlayerControl seer, PlayerControl target)
            => KnowTargetRoleColor(seer, target, false) || JackalTeamSees(seer, target, false) || (seer.GetRoleClass()?.KnowsRoleOf(target, false) ?? false);
        private static bool JackalTeamSees(PlayerControl seer, PlayerControl target, bool isMeeting)
        {
            if (!seer.Is(CountTypes.Jackal) || !target.Is(CountTypes.Jackal)) return false;
            if (seer.GetRoleClass() is JackalWolf || target.GetRoleClass() is JackalWolf)
                return (seer.GetRoleClass()?.KnowsRoleOf(target, isMeeting) ?? false)
                    || (Modules.RoleMerge.Extra(seer)?.KnowsRoleOf(target, isMeeting) ?? false)
                    || (target.GetRoleClass()?.ShowsRoleTo(seer, isMeeting) ?? false);
            return true;
        }
        public static bool TryGetData(PlayerControl seer, PlayerControl target, out string colorCode)
        {
            colorCode = "";
            var state = PlayerState.GetByPlayerId(seer.PlayerId);
            if (!state.TargetColorData.TryGetValue(target.PlayerId, out var value)) return false;
            colorCode = value;
            if (colorCode == "") colorCode = target.GetRoleColorCode();
            return true;
        }

        public static void Add(byte seerId, byte targetId, string colorCode = "")
        {
            var state = PlayerState.GetByPlayerId(seerId);
            if (state.TargetColorData.TryGetValue(targetId, out var value))
            {
                if (colorCode == value) return;
                Logger.Info($"SameKeyAdd seerId: {seerId}, targetId: {targetId}, colorCode: {colorCode},", "NameColorManager");
            }
            state.TargetColorData[targetId] = colorCode;
        }
        public static bool TryGetCode(byte seerId, byte targetId, out string colorCode)
            => PlayerState.GetByPlayerId(seerId).TargetColorData.TryGetValue(targetId, out colorCode);
        public static void Remove(byte seerId, byte targetId)
        {
            var state = PlayerState.GetByPlayerId(seerId);
            if (!state.TargetColorData.ContainsKey(targetId)) return;
            state.TargetColorData.Remove(targetId);
        }
        public static void RemoveAll(byte seerId)
        {
            PlayerState.GetByPlayerId(seerId).TargetColorData.Clear();
        }
    }
}