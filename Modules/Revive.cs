using System.Collections.Generic;
using AmongUs.GameOptions;
using HarmonyLib;
using TownOfHostL.Attributes;
using TownOfHostL.Roles.Core;
using UnityEngine;

namespace TownOfHostL.Modules;

public static class Revive
{
    private const float AfterMeetingGap = 3f;
    private const float BetweenRevives = 1f;
    public const float SettleTime = 2.5f;

    private static readonly List<byte> pending = new();
    private static readonly HashSet<byte> revived = new();
    private static float lastMeetingAt = float.NegativeInfinity;
    private static float nextReviveAt;
    private static float settlingUntil;
    private static int generation;
    private static PlayerControl heldReporter;
    private static NetworkedPlayerInfo heldTarget;
    private static bool hasHeldReport;
    private static bool heldForce;
    private static bool heldIgnoresSelecting;
    private static float heldAt;
    private const float MaxHoldSeconds = 15f;
    private const float MaxHoldWithRescueSeconds = 30f;
    private const float SpawnSelectSeconds = 11f;
    private const float SpawnChosenMargin = 1f;
    private static float spawnSelectUntil;
    private const float ChooseAfterStartSeconds = 60f;
    private const float ChooseAfterMeetingSeconds = 30f;
    private static float gameStartedAt = float.NegativeInfinity;
    private static bool releasing;
    /// (湧けないまま画面が暗い人は会議でしか戻らないので、さらに待たせない。2026-12-06 の暗転で 40 秒待たせて 4 人が抜けた)
    public static bool IgnoreSpawnSelectOnce;

    public static void ClearRevived() => revived.Clear();

    [GameModuleInitializer]
    public static void Init()
    {
        pending.Clear();
        revived.Clear();
        lastMeetingAt = float.NegativeInfinity;
        nextReviveAt = 0f;
        settlingUntil = 0f;
        spawnSelectUntil = 0f;
        gameStartedAt = Time.realtimeSinceStartup;
        generation++;
        ClearHeldReport();
    }

    public static void Request(byte playerId)
    {
        if (!AmongUsClient.Instance.AmHost || pending.Contains(playerId)) return;
        if (PlayerState.GetByPlayerId(playerId)?.GetNowMainRole().IsSpectator() == true)
        {
            Logger.Info($"観戦者なので復活させない: {playerId}", "Revive");
            return;
        }
        pending.Add(playerId);
        Logger.Info($"復活を予約: {Utils.GetPlayerById(playerId)?.GetNameWithRole()}", "Revive");
    }

    public static void Cancel(byte playerId) => pending.Remove(playerId);
    public static bool IsPending(byte playerId) => pending.Contains(playerId);
    public static bool WasRevived(byte playerId) => revived.Contains(playerId);
    public static bool IsSettling => Time.realtimeSinceStartup < settlingUntil;
    /// 会議が閉じてから、追放の演出と暗転対策の戻しが終わるまでの間か (ホストのみ)。
    /// 本編のホストは追放の演出の間の通報も通すが、この間に会議を開くと、暗転対策の予約 (死の送り・役職の戻し) が次の会議の中で走る
    public static bool InAfterMeetingWindow
        => !MeetingHud.Instance
        && (ExileController.Instance || GameStates.ExiledAnimate || AntiBlackout.IsCached || AntiBlackout.IsRevertPending || Net.SpawnGate.Waiting);
    public static bool HasHeldReport => hasHeldReport;
    public static float LastMeetingAt => lastMeetingAt;

    public static void BeginSettling()
        => settlingUntil = Mathf.Max(settlingUntil, Time.realtimeSinceStartup + SettleTime);

    public static bool HoldReport(PlayerControl reporter, NetworkedPlayerInfo target)
    {
        if (releasing)
        {
            Net.HeadcountFiller.ClearAll();
            return false;
        }
        bool ignoreSelecting = IgnoreSpawnSelectOnce;
        IgnoreSpawnSelectOnce = false;
        bool window = InAfterMeetingWindow;
        bool selecting = !ignoreSelecting && ReportDeadBodyPatch.ForceReport && SpawnSelecting(Time.realtimeSinceStartup);
        bool rescue = Net.ScreenRescue.InCutscene;
        // 暗転対策で客の画面に足した見えない人数は、会議の前に消す。客の追放の演出の締めより前に消すと暗転する
        if (!window && !rescue && Net.HeadcountFiller.FlushForMeeting()) BeginSettling();
        if (!IsSettling && !window && !selecting && !rescue) return false;
        bool force = ReportDeadBodyPatch.ForceReport;
        ReportDeadBodyPatch.ForceReport = false;
        if (!hasHeldReport || (force && !heldForce))
        {
            heldReporter = reporter;
            heldTarget = target;
            heldForce = force;
            heldIgnoresSelecting = ignoreSelecting;
            hasHeldReport = true;
            heldAt = Time.realtimeSinceStartup;
            string why = window ? "会議明けの暗転対策の戻しの前" : rescue ? "画面の戻しの演出中" : "役職の SetRole の直後";
            Logger.Info($"{why}なので通報を預かる: {reporter?.GetNameWithRole()} => {target?.PlayerName ?? "ボタン"}", "Revive");
        }
        return true;
    }

    private static void ClearHeldReport()
    {
        heldReporter = null;
        heldTarget = null;
        hasHeldReport = false;
        heldForce = false;
        heldIgnoresSelecting = false;
    }

    private static void FlushHeldReport()
    {
        var reporter = heldReporter;
        var target = heldTarget;
        bool force = heldForce;
        bool ignoresSelecting = heldIgnoresSelecting;
        ClearHeldReport();
        bool targetGone = target != null && target.PlayerId != reporter?.PlayerId
            && (target.Disconnected || (!force && !(PlayerState.GetByPlayerId(target.PlayerId)?.IsDead ?? false)));
        bool selfMeeting = target != null && target.PlayerId == reporter?.PlayerId;
        bool reporterGone = reporter == null || reporter.Data == null || (reporter.Data.IsDead && !force && !selfMeeting);
        if (reporterGone || targetGone)
        {
            Logger.Info($"預かった通報を捨てる: {reporter?.GetNameWithRole()} => {target?.PlayerName ?? "ボタン"}", "Revive");
            if (!MeetingStates.MeetingCalled && !GameStates.IsMeeting) ReportDeadBodyPatch.ClearCalledMeeting();
            return;
        }
        Logger.Info($"預かった通報を通す: {reporter.GetNameWithRole()}", "Revive");
        ReportDeadBodyPatch.ForceReport = force;
        IgnoreSpawnSelectOnce = ignoresSelecting;
        try { reporter.ReportDeadBody(target); }
        finally { ReportDeadBodyPatch.ForceReport = false; IgnoreSpawnSelectOnce = false; }
        if (!MeetingStates.MeetingCalled && !GameStates.IsMeeting && !hasHeldReport && target?.PlayerId != reporter.PlayerId)
            ReportDeadBodyPatch.ClearCalledMeeting();
    }

    private static bool CanRunNow(float now)
    {
        if (!GameStates.IsInTask || MeetingHud.Instance || ExileController.Instance || AntiBlackout.IsCached) return false;
        return now - lastMeetingAt >= AfterMeetingGap;
    }

    private static void Update()
    {
        var client = AmongUsClient.Instance;
        if (!client || !client.AmHost || !GameStates.IsInGame) return;
        float now = Time.realtimeSinceStartup;
        if (MeetingHud.Instance || ExileController.Instance) lastMeetingAt = now;
        if (MeetingHud.Instance && hasHeldReport) ClearHeldReport();
        if (hasHeldReport && !IsSettling && !InAfterMeetingWindow && !Net.ScreenRescue.InCutscene && GameStates.IsInTask && !GameStates.IsMeeting
            && !(heldForce && !heldIgnoresSelecting && SpawnSelecting(now))) FlushHeldReport();
        else if (hasHeldReport && now - heldAt >= MaxHoldSeconds && !Net.SpawnGate.Waiting && GameStates.IsInTask && !GameStates.IsMeeting
            && !MeetingHud.Instance && !ExileController.Instance
            && (!Net.ScreenRescue.InCutscene || now - heldAt >= MaxHoldWithRescueSeconds))
        {
            Logger.Warn($"預かった通報が {MaxHoldSeconds} 秒たっても通せないので通す (ExiledAnimate={GameStates.ExiledAnimate}, Cached={AntiBlackout.IsCached}, RevertPending={AntiBlackout.IsRevertPending})", "Revive");
            GameStates.ExiledAnimate = false;
            releasing = true;
            try { FlushHeldReport(); }
            finally { releasing = false; }
        }

        if (pending.Count == 0 || now < nextReviveAt || !CanRunNow(now)) return;
        while (pending.Count > 0)
        {
            byte id = pending[0];
            pending.RemoveAt(0);
            var pc = Utils.GetPlayerById(id);
            if (pc == null || pc.Data == null || pc.Data.Disconnected) continue;
            var state = PlayerState.GetByPlayerId(id);
            if (state == null || !state.IsDead) continue;
            nextReviveAt = now + BetweenRevives;
            try { Execute(pc, state); }
            catch (System.Exception ex) { Logger.Exception(ex, "Revive"); }
            return;
        }
    }

    private static void Execute(PlayerControl pc, PlayerState state)
    {
        Logger.Info($"復活: {pc.GetNameWithRole()}", "Revive");
        state.SetAlive();
        Main.AfterMeetingDeathPlayers.Remove(pc.PlayerId);
        revived.Add(pc.PlayerId);

        RoleView.Replay(pc);
        settlingUntil = Time.realtimeSinceStartup + SettleTime;
        pc.Data.IsDead = false;
        Net.SoloExile.OnHeadcountChanged();
        int gen = generation;

        Vector2? bodyPos = null;
        try
        {
            TargetDeadArrow.RemoveBodiesOf(pc.PlayerId);
            bodyPos = DeadBodyEraser.HideLeftover(pc.PlayerId);
        }
        catch (System.Exception ex) { Logger.Exception(ex, "Revive"); }
        if (bodyPos.HasValue)
        {
            var pos = bodyPos.Value;
            _ = new LateTask(() =>
            {
                if (gen != generation || !GameStates.IsInTask || MeetingHud.Instance || state.IsDead) return;
                DeadBodyEraser.CoverLeftover(pc.PlayerId, pos);
            }, SettleTime, "Revive_CoverBody", true);
        }

        _ = new LateTask(() =>
        {
            if (gen != generation || pc == null || pc.Data == null || state.IsDead || !GameStates.IsInGame) return;
            pc.Data.IsDead = false;
            if (!MeetingHud.Instance && !ExileController.Instance && !AntiBlackout.IsCached) pc.Data.MarkDirty();
            try
            {
                pc.Revive();
                pc.ResetKillCooldown();
                pc.SetKillCooldown();
                pc.RpcResetAbilityCooldown();
                pc.MarkDirtySettings();
            }
            catch (System.Exception ex) { Logger.Exception(ex, "Revive"); }
            try { pc.GetRoleClass()?.OnRevived(); }
            catch (System.Exception ex) { Logger.Exception(ex, "Revive"); }
            CustomRoleManager.NotifyPlayerRevived(pc.PlayerId);
            PetAbility.EnsurePet(pc);
            Utils.NotifyRoles();
            Utils.NotifyRoles(SpecifySeer: pc, ForceLoop: true);
        }, 0.2f, "Revive_Data", true);
    }

    [HarmonyPatch(typeof(SpawnInMinigame), nameof(SpawnInMinigame.Begin))]
    [TownOfHostL.Core.Modes.PatchBundle(TownOfHostL.Core.Modes.PatchBundles.Standard)]
    private static class SpawnSelectPatch
    {
        public static void Postfix() => spawnSelectUntil = Time.realtimeSinceStartup + SpawnSelectSeconds;
    }

    public static void OnSpawnChosen()
    {
        float now = Time.realtimeSinceStartup;
        if (AnyAliveChoosingSpawn()) return;
        spawnSelectUntil = now < spawnSelectUntil ? Mathf.Min(spawnSelectUntil, now + SpawnChosenMargin) : now + SpawnChosenMargin;
        Logger.Info("全員が湧き位置を選んだ", "Revive");
    }

    static bool SpawnSelecting(float now) => now < spawnSelectUntil || AnyAliveChoosingSpawn();

    static bool AnyAliveChoosingSpawn()
    {
        foreach (var pc in Main.AllAlivePlayerControls)
            if (IsChoosingSpawn(pc)) return true;
        return false;
    }

    public static bool IsChoosingSpawn(PlayerControl pc)
    {
        if (!GameMap.IsAirship) return false;
        if (pc == null || pc.Data == null || pc.Data.Disconnected || pc.Data.IsDead || pc.GetCustomRole().IsSpectator()) return false;
        float now = Time.realtimeSinceStartup;
        if (now - gameStartedAt >= ChooseAfterStartSeconds && now - lastMeetingAt >= ChooseAfterMeetingSeconds) return false;
        return RandomSpawn.CustomNetworkTransformPatch.FirstTP.TryGetValue(pc.PlayerId, out var waiting) && waiting;
    }

    [HarmonyPatch(typeof(ModManager), nameof(ModManager.LateUpdate))]
    [TownOfHostL.Core.Modes.PatchBundle(TownOfHostL.Core.Modes.PatchBundles.Standard)]
    private static class DrivePatch
    {
        public static void Postfix() => Update();
    }
}
