using System.Collections.Generic;
using AmongUs.GameOptions;
using HarmonyLib;
using TownOfHostL.Attributes;
using TownOfHostL.Roles.Core;
using UnityEngine;

namespace TownOfHostL.Modules;

/// <summary>
/// 本当に死んだプレイヤーを生き返らせる (ホストのみ)。
///
/// 死ぬと全員の画面でその人の役職が幽霊の役職に替わるので、見る人ごとに生きている時の役職を SetRole で送り直し、
/// PlayerInfo の IsDead を戻して送る。他の人の画面とホストでは、その場で生きている体に戻る。
/// 生き返った本人の画面も SetRole で生きた役職のボタンに戻るが、タスクの一覧の「死亡した」の見出しは次の会議まで残る
/// (2026-11-27 実機で確認)。本編の客は canOverride の無い SetRole を受けた人への幽霊でない SetRole を捨てるので、
/// 死んだ時の幽霊の役職は canOverride 付きで送っておく (PlayerControlSetRolePatch)。
///
/// 会議・追放の演出の間と会議明けの直後は行わず、予約しておいて安全になった所で行う
/// (会議中の SetRole は会議明けの配り直しに上書きされ、PlayerInfo も会議中は送らない)。
/// 同じ宛先へ SetRole を続けて送らないよう、1 回に 1 人ずつ、間を空けて行う。
/// 復活の直後 (SetRole の処理が落ち着く前) に会議を開くと本編の客の会議の画面が壊れるので、
/// その間の通報は 1 件だけ預かり、落ち着いてから通す (ReportDeadBodyPatch)。
///
/// 死体は本編に消す RPC が無いので、ホストの手元で消して客の画面は床の色で覆う (DeadBodyEraser.HideLeftover)。
/// 戻さない物: 死んだ時に終えたことにしたホストのタスク。役職の「一度きり」の旗は、本人の役職は RoleBase.OnRevived、
/// 他の人の死を見る側は CustomRoleManager.OnPlayerRevivedOthers で戻す。
/// </summary>
public static class Revive
{
    // 会議・追放が終わってから、復活を行うまでに空ける時間 (会議明けの役職の配り直しが 0.5 秒後に走る)
    private const float AfterMeetingGap = 3f;
    // 続けて復活させる時に空ける時間 (同じ宛先へ同じ種類の SetRole を続けて送らない)
    private const float BetweenRevives = 1f;
    /// <summary>SetRole を送ってから会議を開くまでに空ける時間。本編の客は SetRole の直後に会議が来ると会議の画面が壊れる</summary>
    public const float SettleTime = 2.5f;

    private static readonly List<byte> pending = new();
    private static readonly HashSet<byte> revived = new();
    private static float lastMeetingAt = float.NegativeInfinity;
    private static float nextReviveAt;
    private static float settlingUntil;
    // 試合ごとに増やす。遅れて走る処理が前の試合の人に触らないように比べる
    private static int generation;
    // 落ち着くまで預かっている通報 (1 件だけ。後から来た物は捨てる)
    private static PlayerControl heldReporter;
    private static NetworkedPlayerInfo heldTarget;
    private static bool hasHeldReport;
    private static bool heldForce;
    private static float heldAt;
    // 預かった通報をこれ以上待たせない秒数 (会議明けの印が下りないまま残っても、通報とボタンが止まり続けないように)
    private const float MaxHoldSeconds = 15f;
    // 画面の戻しの演出中も、この秒数を過ぎたら通す (演出は時間で終わるが、戻しが続けて始まっても会議が止まり続けないように)
    private const float MaxHoldWithRescueSeconds = 30f;
    // エアシップの湧き位置の選択の制限時間 (10 秒) に、届くまでの遅れの分を足した物。
    // 選んでいる途中の本編の客に会議が届くと、会議の画面にタスクの一覧やスティックが重なって残る
    private const float SpawnSelectSeconds = 11f;
    // 全員が湧き位置を選び終えた後に待つ秒数。選んだ客は SnapTo を送ってから選ぶ画面を閉じるので、閉じ終わるまでの分
    private const float SpawnChosenMargin = 1f;
    private static float spawnSelectUntil;
    // 湧き位置の SnapTo を待つのは、試合の始まりと会議の後のこの秒数の間だけ (選ばずに生き返った人などで、預かりが続かないように)
    private const float ChooseAfterStartSeconds = 60f;
    private const float ChooseAfterMeetingSeconds = 30f;
    private static float gameStartedAt = float.NegativeInfinity;
    // 預かった通報を通している間 (通した通報をもう一度預からない)
    private static bool releasing;
    /// <summary>
    /// 次の通報 1 件は、湧き位置を選んでいる人がいても預からない。初手会議が湧くのを待ちきれずに開く時に使う
    /// (湧けないまま画面が暗い人は会議でしか戻らないので、さらに待たせない。2026-12-06 の暗転で 40 秒待たせて 4 人が抜けた)
    /// </summary>
    public static bool IgnoreSpawnSelectOnce;

    /// <summary>生き返った人の記録だけを消す。試合ごとの初期化 (Init) が走らない本編のかくれんぼの開始で呼ぶ</summary>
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

    /// <summary>復活を予約する。安全な時になったら、予約した順に 1 人ずつ行う。</summary>
    public static void Request(byte playerId)
    {
        if (!AmongUsClient.Instance.AmHost || pending.Contains(playerId)) return;
        // 観戦者 (GM) は試合に加わっていない幽霊なので、生き返らせない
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
    /// <summary>この試合で一度でも生き返った人か (残った死体の通報を止めるのに使う)。</summary>
    public static bool WasRevived(byte playerId) => revived.Contains(playerId);
    /// <summary>復活の SetRole が落ち着くまでの間か。この間に会議を開かない。</summary>
    public static bool IsSettling => Time.realtimeSinceStartup < settlingUntil;
    /// <summary>
    /// 会議が閉じてから、追放の演出と暗転対策の戻しが終わるまでの間か (ホストのみ)。
    /// 本編のホストは追放の演出の間の通報も通すが、この間に会議を開くと、暗転対策の予約 (死の送り・役職の戻し) が次の会議の中で走る
    /// </summary>
    public static bool InAfterMeetingWindow
        => !MeetingHud.Instance
        && (ExileController.Instance || GameStates.ExiledAnimate || AntiBlackout.IsCached || AntiBlackout.IsRevertPending);
    /// <summary>落ち着くまで預かっている通報があるか</summary>
    public static bool HasHeldReport => hasHeldReport;
    /// <summary>最後に会議・追放の画面が出ていた時刻 (Time.realtimeSinceStartup)</summary>
    public static float LastMeetingAt => lastMeetingAt;

    /// <summary>復活以外で生きている人の役職を SetRole で替えた時に呼ぶ。落ち着くまでの間の通報を預かる</summary>
    public static void BeginSettling()
        => settlingUntil = Mathf.Max(settlingUntil, Time.realtimeSinceStartup + SettleTime);

    /// <summary>
    /// 落ち着くまでの間に来た通報を預かる。預かれた (この通報は今は通さない) なら true。
    /// 既に 1 件預かっている時は、後の通報は捨てる (同じ死体への重ねた通報で会議が 2 度開かないように)。
    /// </summary>
    public static bool HoldReport(PlayerControl reporter, NetworkedPlayerInfo target)
    {
        // 待ちきれずに通している通報は預かり直さない (預かり直すと、湧けない人がいる間ずっと会議が開かない)
        if (releasing) return false;
        bool ignoreSelecting = IgnoreSpawnSelectOnce;
        IgnoreSpawnSelectOnce = false;
        bool window = InAfterMeetingWindow;
        // 役職の能力で開く会議は、湧き位置を選んでいる間に来た物も預かる
        bool selecting = !ignoreSelecting && ReportDeadBodyPatch.ForceReport && SpawnSelecting(Time.realtimeSinceStartup);
        // 誰かの画面で、画面の戻しの見えない会議を閉じた後の演出が走っている間も預かる (その途中の客に会議が届くと、会議の画面に入れない)
        bool rescue = Net.ScreenRescue.InCutscene;
        // 暗転対策で客の画面に足した見えない人数は、会議の前に消す
        if (Net.HeadcountFiller.FlushForMeeting()) BeginSettling();
        if (!IsSettling && !window && !selecting && !rescue) return false;
        // 役職の能力で確認なしに開く会議の旗は、預かった通報と一緒に預かる (立てたままにすると次の通報が素通りする)
        bool force = ReportDeadBodyPatch.ForceReport;
        ReportDeadBodyPatch.ForceReport = false;
        // 役職の能力で開く会議は、先に預かった普通の通報より優先する (捨てると能力が空振りし、普通の会議が代わりに開く)
        if (!hasHeldReport || (force && !heldForce))
        {
            heldReporter = reporter;
            heldTarget = target;
            heldForce = force;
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
    }

    private static void FlushHeldReport()
    {
        var reporter = heldReporter;
        var target = heldTarget;
        bool force = heldForce;
        ClearHeldReport();
        // 預かっている間に死体の主が生き返った・抜けた時は通さない
        // (自分自身を対象にする会議と、役職の能力で開く会議 (天秤会議など) は、生きている人を対象にするので生死は見ない)
        bool targetGone = target != null && target.PlayerId != reporter?.PlayerId
            && (target.Disconnected || (!force && !(PlayerState.GetByPlayerId(target.PlayerId)?.IsDead ?? false)));
        // 役職の能力で開く会議と自分を対象にする会議は、通報者の生死を見ない (GM のホストの初手会議は死んだホストが開く)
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
        // 前置きが途中で捨てても例外でも、旗を次の通報へ残さない
        try { reporter.ReportDeadBody(target); }
        finally { ReportDeadBodyPatch.ForceReport = false; }
        // 前置きが捨てた時は、役職が立てた旗と見出しも下ろす (残すと次の会議に古い見出しが出る)。
        // 自分を対象にする会議は前置きの判定を通らずに後で開き、落ち着き待ちで預かり直された物もまだ開くので残す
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
        // 預かっている間に別の経路で会議が開いたら、預かった通報は捨てる (追放の演出の間に預かった物は残す)
        if (MeetingHud.Instance && hasHeldReport) ClearHeldReport();
        if (hasHeldReport && !IsSettling && !InAfterMeetingWindow && !Net.ScreenRescue.InCutscene && GameStates.IsInTask && !GameStates.IsMeeting
            // 役職の能力で開く会議は、湧き位置を選んでいる人がいなくなるまで待つ (ふつうの通報は本編と同じく待たせない)
            && !(heldForce && SpawnSelecting(now))) FlushHeldReport();
        // 画面の戻しの演出中は、逃げ道も MaxHoldWithRescueSeconds まで待つ
        else if (hasHeldReport && now - heldAt >= MaxHoldSeconds && GameStates.IsInTask && !GameStates.IsMeeting
            && !MeetingHud.Instance && !ExileController.Instance
            && (!Net.ScreenRescue.InCutscene || now - heldAt >= MaxHoldWithRescueSeconds))
        {
            Logger.Warn($"預かった通報が {MaxHoldSeconds} 秒たっても通せないので通す (ExiledAnimate={GameStates.ExiledAnimate}, Cached={AntiBlackout.IsCached}, RevertPending={AntiBlackout.IsRevertPending})", "Revive");
            // 残った印も下ろす (次の通報も止めない)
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
            // MOD の上で死んでいる人だけ (梯子の途中など、PlayerInfo だけ先に死んだ人は戻さない)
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

        // 見る人ごとに、死ぬ前の見え方を送る (宛先ごとに 1 本ずつ)
        RoleView.Replay(pc);
        settlingUntil = Time.realtimeSinceStartup + SettleTime;
        // 手元の IsDead はすぐ戻す (この後すぐに会議が始まっても、AntiBlackout が生きている人として覚えるように)
        pc.Data.IsDead = false;
        Net.SoloExile.OnHeadcountChanged();
        int gen = generation;

        // 残った死体はホストの手元で消す (死体を探す役職・アドミン・矢印に拾われないように)。
        // 客の画面は SetRole が落ち着いてから床の色で覆う (覆いは CNO の spawn なので、SetRole と重ねない)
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

        // PlayerInfo は SetRole の後に届ける (宛先指定の RPC と全員宛ての PlayerInfo は順が保たれない)
        _ = new LateTask(() =>
        {
            if (gen != generation || pc == null || pc.Data == null || state.IsDead || !GameStates.IsInGame) return;
            pc.Data.IsDead = false;
            // 会議・追放の間は送らない (会議明けに AntiBlackout が全員の PlayerInfo を送り直す)
            if (!MeetingHud.Instance && !ExileController.Instance && !AntiBlackout.IsCached) pc.Data.MarkDirty();
            // ホストの手元の体を生きている見た目へ戻す (客は SetRole で戻る)
            // ここで失敗しても、この後の役職の戻しと知らせは行う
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
            // 生き返った本人の画面は、幽霊の間に見えていた他人の役職を消すため全員の名前を送り直す
            // (生きている人には他人の名前を回さない時があり、幽霊の間の名前が残る)
            Utils.NotifyRoles(SpecifySeer: pc, ForceLoop: true);
        }, 0.2f, "Revive_Data", true);
    }

    // 湧き位置の選択は全員の追放の画面の終わりに始まるので、ホストの画面で始まった時から数える
    [HarmonyPatch(typeof(SpawnInMinigame), nameof(SpawnInMinigame.Begin))]
    [TownOfHostL.Core.Modes.PatchBundle(TownOfHostL.Core.Modes.PatchBundles.Standard)]
    private static class SpawnSelectPatch
    {
        public static void Postfix() => spawnSelectUntil = Time.realtimeSinceStartup + SpawnSelectSeconds;
    }

    /// <summary>
    /// エアシップで誰かが湧き位置を選んだ (選んだ場所への最初の SnapTo が届いた) 時に呼ぶ。
    /// 生きている全員が選び終えたら、制限時間まで待たずに預かった能力の会議を通せるようにする
    /// </summary>
    public static void OnSpawnChosen()
    {
        float now = Time.realtimeSinceStartup;
        if (AnyAliveChoosingSpawn()) return;
        // ホストが湧かない時 (GM など) は窓が始まっていないので、選んだ客が画面を閉じ終える分だけ窓を作る
        spawnSelectUntil = now < spawnSelectUntil ? Mathf.Min(spawnSelectUntil, now + SpawnChosenMargin) : now + SpawnChosenMargin;
        Logger.Info("全員が湧き位置を選んだ", "Revive");
    }

    /// <summary>
    /// 湧き位置を選んでいる人がいるか。ホストの画面で選ぶ画面が始まってからの窓に加えて、エアシップで生きている人の誰かの
    /// 選んだ場所への最初の SnapTo がまだ届いていない間も、選んでいるとみなす。
    /// ホストが湧かない時 (GM など) はホストの画面に選ぶ画面が出ず、窓が始まらない。GM のホストはイントロも客より先に終わるので、
    /// 窓だけを見ると、イントロや選ぶ画面の途中の客に会議が届いて画面が暗いまま残る
    /// </summary>
    static bool SpawnSelecting(float now) => now < spawnSelectUntil || AnyAliveChoosingSpawn();

    static bool AnyAliveChoosingSpawn()
    {
        foreach (var pc in Main.AllAlivePlayerControls)
            if (IsChoosingSpawn(pc)) return true;
        return false;
    }

    /// <summary>エアシップで、この人がまだ湧き位置を選んでいる (イントロか追放の画面の後で、選んだ場所への最初の SnapTo が届いていない) か</summary>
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
