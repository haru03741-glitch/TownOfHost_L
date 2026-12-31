using System;
using System.Collections.Generic;
using TownOfHostL.Roles.Core;
using UnityEngine;

namespace TownOfHostL.Modules.GuestMods;

/// 読み込む DLL の「型.関数」を、下の関数へ差し替える印。引数は前から順に合う分だけ渡る。
/// 先頭の引数の名前が mod なら、どの MOD から呼ばれたか (GuestHub.Mods の番号) が入る。MOD の enum は int で受ける。
[AttributeUsage(AttributeTargets.Method, AllowMultiple = true)]
public sealed class WireAttribute : Attribute
{
    public readonly string Target;
    public WireAttribute(string target) => Target = target;
}

/// MOD の役職が使う「ゲームへ手を出す関数」の行き先。ゲームへ送るのは L だけなので、同じ意味の L の関数へつなぐ。
public static class Wire
{
    private static bool Live => GuestHub.Live;
    private static bool Ok(PlayerControl pc) => Live && pc && pc.Data;

    // ---- 名前の表示 ----
    [Wire("Utils.NotifyRoles")]
    public static void Notify(bool isForMeeting, PlayerControl seer) { if (Live) Utils.NotifyRoles(isForMeeting, seer); }
    [Wire("Utils.NotifyRoles")]
    public static void Notify(PlayerControl seer, PlayerControl target) { if (Live) Utils.NotifyRoles(SpecifySeer: seer); }

    // ---- 設定 (キルのクール・速度・視界) ----
    [Wire("ExtendedPlayerControl.SyncSettings")]
    public static void SyncSettings(int mod, PlayerControl player)
    {
        if (!Ok(player)) return;
        GuestHub.Mods[mod].PullSettings(player);
        player.SyncSettings();
    }
    [Wire("ExtendedPlayerControl.MarkDirtySettings")]
    public static void MarkDirtySettings(int mod, PlayerControl player)
    {
        if (!Ok(player)) return;
        GuestHub.Mods[mod].PullSettings(player);
        player.MarkDirtySettings();
    }
    [Wire("Utils.SyncAllSettings"), Wire("Utils.MarkEveryoneDirtySettings")]
    public static void SyncAll(int mod)
    {
        if (!Live) return;
        foreach (var pc in Main.AllPlayerControls) GuestHub.Mods[mod].PullSettings(pc);
        Utils.MarkEveryoneDirtySettings();
    }
    [Wire("PlayerGameOptionsSender.SetDirty")]
    public static void SetDirty(int mod, byte playerId) => MarkDirtySettings(mod, Utils.GetPlayerById(playerId));

    // ---- クールダウン ----
    [Wire("ExtendedPlayerControl.SetKillCooldown")]
    public static void SetKillCooldown(int mod, PlayerControl player, float time)
    {
        if (!Ok(player)) return;
        GuestHub.Mods[mod].PullSettings(player);
        GuestHub.Mods[mod].KillTimerSet(player.PlayerId, time);
        player.SetKillCooldown(time);
    }
    [Wire("ExtendedPlayerControl.ResetKillCooldown")]
    public static void ResetKillCooldown(PlayerControl player) { if (Ok(player)) player.ResetKillCooldown(); }
    [Wire("ExtendedPlayerControl.RpcResetAbilityCooldown")]
    public static void ResetAbility(PlayerControl player) { if (Ok(player)) player.RpcResetAbilityCooldown(); }

    // ---- キル ----
    [Wire("ExtendedPlayerControl.RpcMurderPlayer"), Wire("ExtendedPlayerControl.RpcMurderPlayerV2"), Wire("ExtendedPlayerControl.Kill")]
    public static void Murder(int mod, PlayerControl killer, PlayerControl target)
    {
        if (!Ok(killer) || !Ok(target)) return;
        GuestHub.Mods[mod].PullDeathReason(target);
        GuestHub.Said($"{GuestHub.Mods[mod].Id}: kill {killer.PlayerId} -> {target.PlayerId}");
        Kill.Force(killer, target);
    }
    [Wire("CustomRoleManager.OnCheckMurder")]
    public static bool CheckMurder(int mod, PlayerControl killer, PlayerControl target, PlayerControl shownKiller, PlayerControl shownTarget, bool byKillerSelf)
    {
        if (!Ok(killer) || !Ok(target)) return false;
        GuestHub.Mods[mod].PullDeathReason(target);
        return CustomRoleManager.OnCheckMurder(killer, target, shownKiller, shownTarget, byKillerSelf);
    }
    [Wire("CheckMurderPatch.PassesGate")]
    public static bool PassesGate(PlayerControl killer, PlayerControl target, bool check)
        => Ok(killer) && target && target.IsAlive() && (check || GuestHub.PassesGuards(killer, target));
    [Wire("CheckMurderPatch.RpcCheckAndMurder")]
    public static bool CheckAndMurder(int mod, PlayerControl killer, PlayerControl target, bool check)
    {
        if (!Ok(killer) || !target || !target.IsAlive()) return false;
        if (check) return true;
        GuestHub.Mods[mod].PullDeathReason(target);
        return Kill.Attempt(killer, target);
    }
    [Wire("ExtendedPlayerControl.Suicide")]
    public static void Suicide(int mod, PlayerControl player, int reason, PlayerControl realKiller)
    {
        if (!Ok(player) || !player.IsAlive()) return;
        var state = PlayerState.GetByPlayerId(player.PlayerId);
        if (state != null) state.DeathReason = GuestHub.Mods[mod].ReasonOf(reason);
        if (realKiller) player.SetRealKiller(realKiller);
        Kill.Suicide(player);
    }
    [Wire("ExtendedPlayerControl.RpcProtectedMurderPlayer"), Wire("ExtendedPlayerControl.RpcGuardAndKill")]
    public static void Guarded(PlayerControl killer, PlayerControl target) { if (Ok(killer)) killer.RpcProtectedMurderPlayer(target ? target : killer); }
    [Wire("Utils.KillFlash"), Wire("ExtendedPlayerControl.KillFlash")]
    public static void KillFlash(PlayerControl player) { if (Ok(player)) player.KillFlash(); }

    // ---- 移動 ----
    [Wire("ExtendedPlayerControl.RpcSnapTo"), Wire("ExtendedPlayerControl.TP")]
    public static bool SnapTo(PlayerControl player, Vector2 position) => Ok(player) && player.RpcSnapTo(position);
    [Wire("ExtendedPlayerControl.TP")]
    public static bool SnapTo(PlayerControl player, PlayerControl target) => Ok(target) && SnapTo(player, (Vector2)target.transform.position);
    [Wire("ExtendedPlayerControl.SnapToTeleport")]
    public static void Teleport(PlayerControl player, Vector2 position) { if (Ok(player)) player.SnapToTeleport(position); }

    // ---- 役職の変更 ----
    [Wire("ExtendedPlayerControl.SetCustomRole"), Wire("ExtendedPlayerControl.RpcSetCustomRole")]
    public static void ChangeRole(int mod, PlayerControl player, int role)
    {
        if (!Ok(player)) return;
        if (GuestHub.Mods[mod].ToHub(role) is { } to) player.RpcChangeRole(to);
        else GuestHub.Said($"{GuestHub.Mods[mod].Id}: 役職 {GuestHub.Mods[mod].NameOf(role)} へは変えられません (L に登録していません)");
    }

    // ---- 会議・文字 ----
    [Wire("ExtendedPlayerControl.NoCheckStartMeeting")]
    public static void StartMeeting(PlayerControl reporter, NetworkedPlayerInfo target) { if (Ok(reporter)) reporter.NoCheckStartMeeting(target); }
    [Wire("Utils.SendMessage")]
    public static void SendMessage(string text, byte to, string title) { if (Live) Utils.SendMessage(text, to, title); }
    [Wire("Utils.GetTaskCount")]
    public static string TaskCount(byte playerId, bool comms) => ""; // タスクの数は L が書く

    // ---- 後で走る処理 (試合の外へ持ち越さない) ----
    [Wire("LateTask.New")]
    public static void Later(Action action, float seconds, string name) { if (Live) GuestHub.After(action, seconds, name); }

    // ---- 本編の関数。L のパッチが受けて裁くので、そのまま呼ぶ (名前は「型_関数」) ----
    public static void PlayerControl_CmdReportDeadBody(PlayerControl on, NetworkedPlayerInfo target) { if (Ok(on)) on.CmdReportDeadBody(target); }
    public static void PlayerControl_RpcShapeshift(PlayerControl on, PlayerControl target, bool animate) { if (Ok(on)) on.RpcShapeshift(target, animate); }
    public static void PlayerControl_RpcRejectShapeshift(PlayerControl on) { if (Ok(on)) on.RpcRejectShapeshift(); }
    public static void PlayerControl_RpcMurderPlayer(PlayerControl on, PlayerControl target, bool done) { if (Ok(on) && Ok(target)) Kill.Force(on, target); }
    public static void PlayerPhysics_RpcBootFromVent(PlayerPhysics on, int vent) { if (Live) on.RpcBootFromVent(vent); }
    public static void PlayerPhysics_RpcExitVent(PlayerPhysics on, int vent) { if (Live) on.RpcExitVent(vent); }
    public static void NetworkedPlayerInfo_RpcSetTasks(NetworkedPlayerInfo on, Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppStructArray<byte> tasks) { if (Live) on.RpcSetTasks(tasks); }
    public static void ShipStatus_RpcUpdateSystem(ShipStatus on, SystemTypes system, byte amount) { if (Live) on.RpcUpdateSystem(system, amount); }

    // ---- ほかの MOD 入りクライアントへの同期。L が自分の同期を持つので送らない ----
    [Wire("Utils.SendRPC")]
    public static void NoSync() { }
}
