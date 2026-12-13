using TownOfHostL.Roles.Core;
using UnityEngine;

namespace TownOfHostL.Modules;

/// <summary>
/// 役職の説明をロビーの全員へ送る (設定画面の役職の欄・役職辞典の「ロビーに送る」)。中身はチャットの /r 役職名 と同じ。
/// 全員へ送れるのはホストだけなので、ホストがロビーにいる間だけ使える。続けて押してもチャットを埋めないよう間をあける。
/// </summary>
public static class RoleShare
{
    private const float Gap = 3f;
    private static float nextAt;

    public static bool Available(CustomRoles role)
        => role != CustomRoles.NotAssigned && AmongUsClient.Instance && AmongUsClient.Instance.AmHost && GameStates.IsLobby;

    /// <summary>送った時は true (使えない時・間をあけている間は false)</summary>
    public static bool Send(CustomRoles role)
    {
        if (!Available(role) || Time.realtimeSinceStartup < nextAt) return false;
        nextAt = Time.realtimeSinceStartup + Gap;
        Utils.ShowRoleInfoLong(role, byte.MaxValue);
        Logger.Info($"役職の説明をロビーに送りました: {role}", "RoleShare");
        return true;
    }
}
