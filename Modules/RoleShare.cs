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

    /// <summary>役職の説明を全員へ送れるか (ホストだけ。ロビーでも試合中でも)</summary>
    public static bool CanAll => AmongUsClient.Instance && AmongUsClient.Instance.AmHost && PlayerControl.LocalPlayer != null && !GameStates.IsFreePlay;

    /// <summary>役職辞典の「全員に見せる」。チャットの /h r 役職名 と同じ物を全員へ送る</summary>
    public static bool ToAll(CustomRoles role)
    {
        if (!CanAll || role == CustomRoles.NotAssigned || Time.realtimeSinceStartup < nextAt) return false;
        Post(role);
        return true;
    }

    /// <summary>
    /// 設定画面の役職のカードの「?」を右クリックした時: ホストは部屋の全員へ (ロビーでも試合中でも)、ホストでない時は自分にだけ出す。
    /// 連打でチャットが流れないよう、Send と同じ間をあける
    /// </summary>
    public static void Post(CustomRoles role)
    {
        if (role == CustomRoles.NotAssigned || Time.realtimeSinceStartup < nextAt) return;
        nextAt = Time.realtimeSinceStartup + Gap;
        if (AmongUsClient.Instance && AmongUsClient.Instance.AmHost)
        {
            Utils.ShowRoleInfoLong(role, byte.MaxValue);
            Logger.Info($"役職の説明を全員に送りました: {role}", "RoleShare");
        }
        else Utils.ShowRoleInfoToMe(role);
    }
}
