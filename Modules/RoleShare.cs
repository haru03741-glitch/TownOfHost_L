using TownOfHostL.Roles.Core;
using UnityEngine;

namespace TownOfHostL.Modules;

public static class RoleShare
{
    private const float Gap = 3f;
    private static float nextAt;

    public static bool Available(CustomRoles role)
        => role != CustomRoles.NotAssigned && AmongUsClient.Instance && AmongUsClient.Instance.AmHost && GameStates.IsLobby;

    public static bool Send(CustomRoles role)
    {
        if (!Available(role) || Time.realtimeSinceStartup < nextAt) return false;
        nextAt = Time.realtimeSinceStartup + Gap;
        Utils.ShowRoleInfoLong(role, byte.MaxValue);
        Logger.Info($"役職の説明をロビーに送りました: {role.Key()}", "RoleShare");
        return true;
    }

    public static bool CanAll => AmongUsClient.Instance && AmongUsClient.Instance.AmHost && PlayerControl.LocalPlayer != null && !GameStates.IsFreePlay;

    public static bool ToAll(CustomRoles role)
    {
        if (!CanAll || role == CustomRoles.NotAssigned || Time.realtimeSinceStartup < nextAt) return false;
        Post(role);
        return true;
    }

    public static void Post(CustomRoles role)
    {
        if (role == CustomRoles.NotAssigned || Time.realtimeSinceStartup < nextAt) return;
        nextAt = Time.realtimeSinceStartup + Gap;
        if (AmongUsClient.Instance && AmongUsClient.Instance.AmHost)
        {
            Utils.ShowRoleInfoLong(role, byte.MaxValue);
            Logger.Info($"役職の説明を全員に送りました: {role.Key()}", "RoleShare");
        }
        else Utils.ShowRoleInfoToMe(role);
    }
}
