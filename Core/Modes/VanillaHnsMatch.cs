using System;
using AmongUs.GameOptions;
using HarmonyLib;
using TownOfHostL.Modules;
using TownOfHostL.Roles.Core;

namespace TownOfHostL.Core.Modes;

/// 試合の始まり・結果の処理は全部のモードで同じ物を通る。ここは、役職の仕組みが無い本編のかくれんぼで、
/// プレイヤーの状態 (役職・生死・キルの相手・タスク) を本編の動きから写す所だけを持つ。
[PatchBundle(PatchBundles.VanillaHideAndSeek)]
public static class VanillaHnsMatch
{
    private static byte murdered = byte.MaxValue;
    private static bool Tracking => AmongUsClient.Instance && AmongUsClient.Instance.AmHost && GameStates.IsInGame;

    internal static void ReadRoles()
    {
        foreach (var pc in Main.AllPlayerControls) ReadRole(pc);
        Main.IsSetRoleFinished = true;
    }

    internal static void ReadRole(PlayerControl pc)
    {
        if (!pc || pc.Data == null || pc.Data.Role == null || PlayerState.GetByPlayerId(pc.PlayerId) is not { } state) return;
        var role = RoleNow(pc);
        if (state.GetNowMainRole() != role) state.SetMainRole(role, resetList: true);
    }

    /// ホストが観戦 (GM) で試合に入るか。配役では隠れる側として扱い、イントロの後に幽霊にする。
    internal static bool IsGM(PlayerControl pc) => pc && pc.AmOwner && Options.EnableGM.GetBool();

    internal static void StartGM()
    {
        var gm = PlayerControl.LocalPlayer;
        if (!IsGM(gm)) return;
        _ = new LateTask(() =>
        {
            if (!Tracking || !gm || gm.Data == null || gm.Data.IsDead) return;
            gm.RpcExileV2();
        }, GmDelay, "VanillaHnsMatch.GM");
    }
    // 本編の客のイントロはホストより遅れて終わることがある
    private const float GmDelay = 3f;

    private static CustomRoles RoleNow(PlayerControl pc)
    {
        if (IsGM(pc)) return CustomRoles.GM;
        if (pc.Data.Role.IsImpostor)
            return pc.Data.RoleType switch
            {
                RoleTypes.Shapeshifter => CustomRoles.Shapeshifter,
                RoleTypes.Phantom => CustomRoles.Phantom,
                _ => CustomRoles.Impostor,
            };
        var added = VanillaHideAndSeekRoles.RoleOf(pc.PlayerId);
        return added != CustomRoles.NotAssigned ? added : CustomRoles.Crewmate;
    }

    // 死ぬと本編の役職は幽霊の物に変わるので、状態の側に残っている役職から戻す
    internal static RoleTypes RoleBeforeDeath(PlayerControl pc) => PlayerState.GetByPlayerId(pc.PlayerId)?.GetNowMainRole() switch
    {
        CustomRoles.Impostor => RoleTypes.Impostor,
        CustomRoles.Shapeshifter => RoleTypes.Shapeshifter,
        CustomRoles.Phantom => RoleTypes.Phantom,
        _ => RoleTypes.Engineer,
    };

    /// ホストのかくれんぼの試合か (結果を TOHL を入れた参加者へ送る時に見る)
    internal static bool Ending => Tracking && PatchBundleSet.Live.HasFlag(PatchBundles.VanillaHideAndSeek);

    /// 勝敗は本編が試合を終えた後に決めるが、参加者へは終わる前に送るので、先に決めておく
    internal static void OnEnding(GameOverReason reason)
    {
        if (Ending) SetWinners(reason);
    }

    internal static void SetWinners(GameOverReason reason)
    {
        if (VanillaHnsGameEnd.Aborted)
        {
            CustomWinnerHolder.ResetAndSetWinner(CustomWinner.Draw);
            return;
        }
        bool seekers = VanillaHideAndSeekRoles.SeekersWon(reason);
        CustomWinnerHolder.ResetAndSetWinner(seekers ? CustomWinner.Impostor : CustomWinner.Crewmate);
        foreach (var pc in Main.AllPlayerControls)
            if (VanillaHideAndSeekRoles.Won(pc, seekers)) CustomWinnerHolder.WinnerIds.Add(pc.PlayerId);
    }

    internal static void OnLeft(byte playerId, PlayerState state)
    {
        if (state.IsDead) return;
        GameLog.OnDisconnected(playerId);
        state.SetDead(CustomDeathReason.Disconnected);
        AutoAbort.OnAliveDisconnected();
    }

    [HarmonyPatch(typeof(PlayerControl), nameof(PlayerControl.MurderPlayer))]
    private static class MurderPatch
    {
        public static void Prefix([HarmonyArgument(0)] PlayerControl target, out bool __state)
        {
            __state = target && target.Data != null && PlayerState.GetByPlayerId(target.PlayerId) is { IsDead: false };
            murdered = __state ? target.PlayerId : byte.MaxValue;
        }

        public static void Postfix(PlayerControl __instance, [HarmonyArgument(0)] PlayerControl target, bool __state)
        {
            murdered = byte.MaxValue;
            if (!__state || !Tracking || !target || !target.Data.IsDead || PlayerState.GetByPlayerId(target.PlayerId) is not { } state) return;
            state.RealKiller = (DateTime.Now, __instance.PlayerId);
            state.SetDead(__instance.PlayerId == target.PlayerId ? CustomDeathReason.Suicide : CustomDeathReason.Kill);
            GameLog.OnDeath(target);
            if (__instance.PlayerId != target.PlayerId) AddonRules.Fire("kill", __instance, target);
            foreach (var seer in Main.AllPlayerControls)
                if (seer != target && (GmOptions.IsGM(seer) ? GmOptions.Get(GmOptions.CanSeeKillFlash) : Utils.CheckKillFlashAfterDead(seer) || HamoGhost.SeesKillFlash(seer, target)))
                    Utils.ShowKillFlash(seer);
        }
    }

    [HarmonyPatch(typeof(PlayerControl), nameof(PlayerControl.Die))]
    private static class DiePatch
    {
        public static void Postfix(PlayerControl __instance)
        {
            // キルの死は、殺した人と死因を添えて MurderPatch が書く
            if (__instance.PlayerId == murdered) return;
            if (Tracking && PlayerState.GetByPlayerId(__instance.PlayerId) is { IsDead: false } state) state.SetDead(VanillaHnsMeeting.Active ? CustomDeathReason.Vote : CustomDeathReason.etc);
        }
    }

    [HarmonyPatch(typeof(PlayerControl), nameof(PlayerControl.Revive))]
    private static class RevivePatch
    {
        public static void Postfix(PlayerControl __instance)
        {
            if (Tracking && PlayerState.GetByPlayerId(__instance.PlayerId) is { IsDead: true } state) state.SetAlive();
        }
    }

    [HarmonyPatch(typeof(PlayerControl), nameof(PlayerControl.FixedUpdate))]
    private static class TickPatch
    {
        public static void Postfix(PlayerControl __instance)
        {
            if (!Tracking || !__instance || CustomNetObject.Is(__instance) || __instance.Data == null) return;
            if (__instance.AmOwner)
            {
                DisableDevice.FixedUpdate();
                VanillaHnsNames.Tick();
            }
            if (Options.LadderDeath.GetBool() && !__instance.Data.IsDead) FallFromLadder.FixedUpdate(__instance);
        }
    }

    [HarmonyPatch(typeof(PlayerControl), nameof(PlayerControl.HandleRpc))]
    private static class ReceivePatch
    {
        public static bool Prefix(PlayerControl __instance, [HarmonyArgument(0)] byte callId, [HarmonyArgument(1)] Hazel.MessageReader reader)
        {
            if (RpcGuard.ShouldDrop(__instance, (RpcCalls)callId, reader)) return false;
            if ((RpcCalls)callId != RpcCalls.SendChat) return true;
            var sub = Hazel.MessageReader.Get(reader);
            try { TrollReport.OnChat(__instance, sub.ReadString()); }
            catch (Exception ex) { Logger.Exception(ex, nameof(VanillaHnsMatch)); }
            finally { sub.Recycle(); }
            return true;
        }
    }

    [HarmonyPatch(typeof(PlayerPhysics), nameof(PlayerPhysics.CoEnterVent))]
    private static class EnterVentPatch
    {
        public static void Prefix(PlayerPhysics __instance, [HarmonyArgument(0)] int id)
        {
            if (!Tracking || !__instance.myPlayer) return;
            RoleHooks.NowVentId[__instance.myPlayer.PlayerId] = (byte)id;
            if (!VentLimit.OnEnterVent(__instance, id)) AddonRules.Fire("vent", __instance.myPlayer, vent: id);
        }
    }

    [HarmonyPatch(typeof(PlayerPhysics), nameof(PlayerPhysics.CoExitVent))]
    private static class ExitVentPatch
    {
        public static void Prefix(PlayerPhysics __instance)
        {
            if (__instance.myPlayer) RoleHooks.NowVentId.Remove(__instance.myPlayer.PlayerId);
        }
    }

    [HarmonyPatch(typeof(HudManager), nameof(HudManager.Update))]
    private static class HudPatch
    {
        public static void Postfix(HudManager __instance)
        {
            if (!PlayerControl.LocalPlayer) return;
            HudManagerPatch.EnsureOptionShower(__instance);
            HudManagerPatch.LobbyTick(PlayerControl.LocalPlayer);
        }
    }

    // かくれんぼに会議は無い。通報の入口 (キー・アドオンなど) がどれでも、ここで止める
    [HarmonyPatch(typeof(PlayerControl), nameof(PlayerControl.ReportDeadBody))]
    private static class ReportPatch
    {
        public static bool Prefix(PlayerControl __instance)
        {
            if (!AmongUsClient.Instance.AmHost) return true;
            if (GameStates.IsInTask && Main.IsSetRoleFinished) Logger.Info($"かくれんぼの通報を止めた: {__instance.GetPlainName()}", nameof(VanillaHnsMatch));
            return false;
        }
    }

    [HarmonyPatch(typeof(GameStartManager), nameof(GameStartManager.BeginGame))]
    private static class BeginPatch
    {
        public static void Prefix()
        {
            if (!AmongUsClient.Instance.AmHost || GameStates.IsCountDown) return;
            SettingRewind.Take();
            if (MapPoll.Decided) return;
            var before = GameMap.Current;
            if (!Modules.Streaming.MapVote.Decided) GameStartManagerPatch.GameStartManagerBeginGamePatch.SelectRandomMap();
            Modules.Streaming.MapVote.ApplyAtGameStart();
            Modules.Streaming.MapVote.EndStart();
            if (GameMap.Current != before && GameManager.Instance) GameManager.Instance.LogicOptions?.SyncOptions();
        }
    }

    [HarmonyPatch(typeof(PlayerControl), nameof(PlayerControl.CompleteTask))]
    private static class TaskPatch
    {
        public static void Prefix(PlayerControl __instance, [HarmonyArgument(0)] uint idx)
        {
            if (!Tracking || __instance.Data?.FindTaskById(idx) is not { Complete: false }) return;
            if (PlayerState.GetByPlayerId(__instance.PlayerId)?.taskState is not { } tasks) return;
            tasks.Update(__instance);
            AddonRules.Fire("task", __instance);
            if (tasks.IsTaskFinished) AddonRules.Fire("alltask", __instance);
        }
    }
}
