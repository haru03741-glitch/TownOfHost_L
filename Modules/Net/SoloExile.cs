using System;
using System.Collections.Generic;
using System.Linq;
using AmongUs.GameOptions;
using TownOfHostL.Attributes;
using TownOfHostL.Roles.Core;
using UnityEngine;

namespace TownOfHostL.Modules.Net;

/// 頭数が動くたびにそろえ直す。会議が締まった後は、暗転対策 (AntiBlackout) が全員の画面をそろえるので触らない
internal static class SoloExile
{
    private const string Tag = nameof(SoloExile);
    private const float RefreshDelay = 0.1f;

    private sealed class Watch
    {
        public PlayerControl Seer;
        public bool InMeeting;
        public List<PlayerControl> Dummies;
        public List<NetworkedPlayerInfo> Ghosts;
    }

    private static readonly Dictionary<byte, Watch> watches = new();
    private static float refreshAt = -1f;

    [GameModuleInitializer]
    public static void Init()
    {
        watches.Clear();
        refreshAt = -1f;
    }

    internal static bool Prepare(PlayerControl pc, List<PlayerControl> dummies, out List<NetworkedPlayerInfo> ghosts)
    {
        ghosts = new();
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

    internal static bool Fill(PlayerControl pc, List<PlayerControl> dummies)
    {
        for (int n = 1; n <= 2; n++)
            if (MeetingEscape.PrepareView(pc, dummies, n)) return HeadcountFiller.Add(pc, n);
        return HeadcountFiller.Add(pc, 2, impostor: true);
    }

    private static bool LooksCrewGhost(PlayerControl t, PlayerControl seer)
    {
        var role = RoleView.Screen(t, seer);
        return role != RoleTypes.ImpostorGhost && !RoleView.IsKillerRole(role) && !t.Is(CustomRoleTypes.Impostor);
    }

    public static void Begin(PlayerControl pc, List<PlayerControl> dummies, List<NetworkedPlayerInfo> ghosts, bool inMeeting)
        => watches[pc.PlayerId] = new Watch { Seer = pc, InMeeting = inMeeting, Dummies = dummies, Ghosts = ghosts };

    public static void End(byte playerId)
    {
        if (!watches.Remove(playerId, out var w)) return;
        if (w.Seer != null) HeadcountFiller.Clear(w.Seer.GetClientId());
        if (w.Ghosts.Count == 0) return;
        if (CanSend(w)) SendGhosts(w.Seer, w.Ghosts, asAlive: false);
    }

    public static void OnSerialized(NetworkedPlayerInfo info)
    {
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
