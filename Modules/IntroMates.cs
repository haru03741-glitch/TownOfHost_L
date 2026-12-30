using System;
using AmongUs.GameOptions;
using TownOfHostL.Roles.Core;

namespace TownOfHostL.Modules;

public static class IntroMates
{
    private const float HoldSeconds = 9f;

    public static bool Shows(PlayerControl seer, PlayerControl seen)
    {
        if (SuddenDeath.Active || seer == null || seen == null || seer.PlayerId == seen.PlayerId) return false;
        var seenRole = seen.GetScreenRole();
        if (seer.GetScreenRole().IsMadmate())
        {
            if (!seenRole.IsMadmate() && (!seenRole.IsImpostor() || Roles.AddOns.Hamo.HamoAddOns.OneWolf.Has(seen))) return false;
        }
        else if (!seer.GetScreenRole().IsNeutral() || !seenRole.IsNeutral() || !SameTeam(seer, seen)) return false;
        return NameColorManager.KnowsMate(seer, seen);
    }

    public static bool ImpostorPair(PlayerControl a, PlayerControl b)
    {
        if (a.PlayerId == b.PlayerId) return false;
        foreach (var role in new[] { a.GetScreenRole(), b.GetScreenRole() })
            if (role.GetCustomRoleTypes() != CustomRoleTypes.Impostor || role.GetRoleInfo()?.IsDesyncImpostor == true) return false;
        return !Roles.AddOns.Hamo.HamoAddOns.OneWolf.Separates(a, b);
    }

    private static bool SameTeam(PlayerControl a, PlayerControl b)
    {
        var type = a.GetCountTypes();
        if (type is not (CountTypes.Crew or CountTypes.None or CountTypes.OutOfGame or CountTypes.Impostor) && type == b.GetCountTypes()) return true;
        return a.GetScreenRole().GetRoleInfo()?.IntroTeam is CustomRoles team && b.GetScreenRole().GetRoleInfo()?.IntroTeam == team;
    }

    public static void AddTo(Il2CppSystem.Collections.Generic.List<PlayerControl> team)
    {
        var me = PlayerControl.LocalPlayer;
        if (!me.GetScreenRole().IsNeutral() && !me.GetScreenRole().IsMadmate()) return;
        foreach (var pc in Main.AllPlayerControls)
        {
            if (pc.AmOwner) continue;
            if (AmongUsClient.Instance.AmHost ? Shows(me, pc) : pc.Data?.Role != null && pc.Data.Role.IsImpostor) team.Add(pc);
        }
    }

    public static void Send(PlayerControl seer)
    {
        foreach (var seen in Main.AllPlayerControls)
        {
            if (!Shows(seer, seen)) continue;
            var mate = seen;
            bool stays = RoleView.Default(mate, seer) == RoleTypes.Impostor;
            _ = new LateTask(() =>
            {
                if (!Valid(seer, mate)) return;
                mate.RpcSetRoleDesync(RoleTypes.Impostor, seer.GetClientId(), transient: !stays);
            }, 0.1f, "IntroMates.Send");
            if (stays) continue;
            _ = new LateTask(() => End(seer, mate), HoldSeconds, "IntroMates.End");
        }
    }

    private static void End(PlayerControl seer, PlayerControl mate)
    {
        if (!Valid(seer, mate) || !GameStates.IsInGame) return;
        if (IntroSelfRole.WaitsMeeting && (MeetingStates.FirstMeeting || GameStates.InMeetingWindow))
        {
            _ = new LateTask(() => End(seer, mate), 1f, "");
            return;
        }
        if (mate.IsAlive()) RoleView.SendIfChanged(mate, seer, RoleView.Living(mate, seer));
    }

    private static bool Valid(PlayerControl seer, PlayerControl mate)
        => seer != null && mate != null && seer.Data != null && !seer.Data.Disconnected && seer.GetClientId() >= 0 && !GameStates.IsLobby;
}
