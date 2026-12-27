using System;
using System.Collections.Generic;
using System.Linq;
using AmongUs.GameOptions;
using TownOfHostL.Attributes;
using TownOfHostL.Roles.Core;
using UnityEngine;

namespace TownOfHostL.Modules.Net;

/// <summary>
/// 1 人だけが追放の演出を見ている間 (会議を抜けた人 <see cref="MeetingEscape"/>・画面の戻し <see cref="ScreenRescue"/>)、
/// 本人の画面の頭数を演出の終わりまで保つ。
/// 本編は演出の終わりに、本人の手元の生きたキル役が 0 人か、生きたクルー以上なら、試合が終わったとみなして画面を黒いままにする。
/// 閉じる時に頭数をそろえても、演出の間 (約 10 秒) に誰かが死ぬ・抜けると崩れるので (身代わりのインポスターに見せた人が撃たれるなど)、
/// 頭数が動くたびにそろえ直す。会議が締まった後は、暗転対策 (AntiBlackout) が全員の画面をそろえるので触らない
/// </summary>
internal static class SoloExile
{
    private const string Tag = nameof(SoloExile);
    // 死の PlayerInfo の配りが終わってからそろえ直す。続いた死は 1 回にまとめる
    private const float RefreshDelay = 0.1f;

    private sealed class Watch
    {
        public PlayerControl Seer;
        // 会議を抜けた人 (本物の会議の最中に見張る)。画面の戻しの人へは、会議の間は送らない
        public bool InMeeting;
        // 本人の画面で一時的に役職を変えて見せた人 (呼び出し元が後で戻す)
        public List<PlayerControl> Dummies;
        // 頭数を足すために、本人の画面でだけ生きていることにした死者
        public List<NetworkedPlayerInfo> Ghosts;
    }

    private static readonly Dictionary<byte, Watch> watches = new();
    // LateTask は試合が閉じると捨てられるので、旗でなく時刻で見る
    private static float refreshAt = -1f;

    [GameModuleInitializer]
    public static void Init()
    {
        watches.Clear();
        refreshAt = -1f;
    }

    /// <summary>
    /// 本人の画面の頭数をそろえる。生きている人だけで足りなければ、死んだクルーを何人生きていることにすれば足りるかを ghosts で返す
    /// (送るのは呼び出し元)。それでも足りなければ false
    /// </summary>
    internal static bool Prepare(PlayerControl pc, List<PlayerControl> dummies, out List<NetworkedPlayerInfo> ghosts)
    {
        ghosts = new();
        // もう足してある見えない人数の分
        int clientId = pc.GetClientId(), extra = HeadcountFiller.CrewOf(clientId);
        if (HeadcountFiller.HasImpostor(clientId)) return true;
        if (MeetingEscape.PrepareView(pc, dummies, extra)) return true;
        var dead = Main.AllPlayerControls
            .Where(t => t != null && t.PlayerId != pc.PlayerId && t.Data != null && !t.Data.Disconnected && t.Data.IsDead
                        && !TownOfHostL.Core.CustomNetObject.Is(t) && LooksCrewGhost(t, pc))
            .Select(t => t.Data).ToList();
        for (int n = 1; n <= dead.Count; n++)
        {
            if (!MeetingEscape.PrepareView(pc, dummies, extra + n)) continue;
            ghosts = dead.Take(n).ToList();
            return true;
        }
        return false;
    }

    /// <summary>
    /// 残りが少なすぎて <see cref="Prepare"/> でそろえられない時に、本人の画面にだけ見えない人数を足してそろえる (<see cref="HeadcountFiller"/>)。
    /// 本人の会議の画面が閉じてから呼ぶ。足した物は <see cref="End"/> で消える
    /// </summary>
    internal static bool Fill(PlayerControl pc, List<PlayerControl> dummies)
    {
        for (int n = 1; n <= 2; n++)
            if (MeetingEscape.PrepareView(pc, dummies, n)) return HeadcountFiller.Add(pc, n);
        // 身代わりにできる人がいない: キル役 1 人とクルー 2 人を足せば、本人がどう見えていても足りる
        return HeadcountFiller.Add(pc, 2, impostor: true);
    }

    // 本人の画面で、クルーの幽霊に見えている (生きていることにした時にクルーとして数えられる)
    private static bool LooksCrewGhost(PlayerControl t, PlayerControl seer)
    {
        var role = RoleView.Screen(t, seer);
        return role != RoleTypes.ImpostorGhost && !RoleView.IsKillerRole(role) && !t.Is(CustomRoleTypes.Impostor);
    }

    /// <summary>本人の演出が始まった。<see cref="End"/> まで頭数を見張る</summary>
    public static void Begin(PlayerControl pc, List<PlayerControl> dummies, List<NetworkedPlayerInfo> ghosts, bool inMeeting)
        => watches[pc.PlayerId] = new Watch { Seer = pc, InMeeting = inMeeting, Dummies = dummies, Ghosts = ghosts };

    /// <summary>本人の演出が終わった。生きていることにした死者を、本人の画面で本当の生死へ戻す</summary>
    public static void End(byte playerId)
    {
        if (!watches.Remove(playerId, out var w)) return;
        if (w.Seer != null) HeadcountFiller.Clear(w.Seer.GetClientId());
        if (w.Ghosts.Count == 0) return;
        if (CanSend(w)) SendGhosts(w.Seer, w.Ghosts, asAlive: false);
    }

    /// <summary>生きていることにした死者の PlayerInfo が、ほかの所から書き出された (タスクの完了の配りなど。本人の画面で死亡へ戻る)</summary>
    public static void OnSerialized(NetworkedPlayerInfo info)
    {
        // 生きている形で書かれた物 (バイタルの嘘など) は頭数を崩さない。反応すると、嘘の送り直しと互いに呼び合って止まらない
        if (watches.Count == 0 || sending || info == null || !info.IsDead) return;
        foreach (var w in watches.Values)
            if (w.Ghosts.Exists(g => g != null && g.PlayerId == info.PlayerId)) { OnHeadcountChanged(); return; }
    }

    private static bool sending;
    private static void SendGhosts(PlayerControl seer, List<NetworkedPlayerInfo> ghosts, bool asAlive)
    {
        sending = true;
        try { ScreenRescue.SendPlayers(seer, ghosts, asAlive); }
        finally { sending = false; }
    }

    /// <summary>誰かが死んだ・抜けた・生き返った・一時の幽霊になった・全員の画面へ役職を送り直した (本人の画面の頭数が動きうる)</summary>
    public static void OnHeadcountChanged()
    {
        if (watches.Count == 0) return;
        float now = Time.realtimeSinceStartup;
        if (refreshAt >= 0f && now < refreshAt + 0.5f) return;
        refreshAt = now + RefreshDelay;
        _ = new LateTask(() =>
        {
            refreshAt = -1f;
            RefreshAll();
        }, RefreshDelay, "SoloExile.Refresh");
    }

    // 会議が締まった後の生死と役職は暗転対策の持ち場 (控えと食い違う物を送らない)
    private static bool CanSend(Watch w)
        => AmongUsClient.Instance && AmongUsClient.Instance.AmHost && GameStates.IsInGame && !GameEndChecker.BlocksRoleSend
           && !AntiBlackout.IsCached && !AntiBlackout.IsRevertPending
           && (w.InMeeting || !MeetingHud.Instance && !MeetingStates.MeetingCalled && !ExileController.Instance)
           && w.Seer != null && w.Seer.Data != null && !w.Seer.Data.Disconnected && w.Seer.GetClientId() >= 0;

    private static void RefreshAll()
    {
        if (watches.Count == 0) return;
        // PlayerInfo を送れない間は中身の無い物が飛ぶので、送れるようになるまで待つ
        if (GameDataSerializePatch.DontTouch || GameManagerWindow.InWindow)
        {
            OnHeadcountChanged();
            return;
        }
        foreach (var w in watches.Values.ToArray())
        {
            if (!CanSend(w)) continue;
            try
            {
                bool ok = Prepare(w.Seer, w.Dummies, out var ghosts);
                // もう要らない分は死亡へ戻し、要る分は (全員への配りで死亡へ戻っていることがあるので) 送り直す
                var stale = w.Ghosts.Where(g => g != null && !ghosts.Exists(x => x.PlayerId == g.PlayerId)).ToList();
                w.Ghosts = ghosts;
                if (stale.Count > 0) SendGhosts(w.Seer, stale, asAlive: false);
                if (ghosts.Count > 0) SendGhosts(w.Seer, ghosts, asAlive: true);
                var name = w.Seer.GetNameWithRole().RemoveHtmlTags();
                if (ok) Logger.Info($"{name} の演出の間に人数が動いたので、頭数をそろえ直した (生かして見せた死者 {ghosts.Count})", Tag);
                else Logger.Warn($"{name} の画面の頭数をそろえ直せない (演出の後で画面が黒いままになる)", Tag);
            }
            catch (Exception ex) { Logger.Exception(ex, Tag); }
        }
    }
}
