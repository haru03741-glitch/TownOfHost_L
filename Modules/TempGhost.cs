using System;
using System.Collections.Generic;
using AmongUs.GameOptions;
using HarmonyLib;
using TownOfHostL.Attributes;
using UnityEngine;

namespace TownOfHostL.Modules;

public static class TempGhost
{
    private sealed class Entry
    {
        public float EndAt;
        public int ShownSeconds;
        public Action<PlayerControl> OnReturned;
        public bool HideFromSelf;
        public Action OnInterrupt;
    }

    private const float AfterMeetingReplayDelay = 1f;
    private const float AfterMeetingGap = 1.5f;
    public const float LockedGuardianAngelCooldown = 900f;

    private static readonly Dictionary<byte, Entry> ghosts = new();
    private static readonly List<byte> returnAfterMeeting = new();
    private static readonly HashSet<byte> hiddenFromSelfAfterMeeting = new();
    private static readonly List<byte> scratch = new();
    private static bool wasInMeeting;
    private static int generation;

    [GameModuleInitializer]
    public static void Init()
    {
        foreach (var (id, e) in ghosts)
            if (e.HideFromSelf) RestoreHostVisibility(Utils.GetPlayerById(id));
        foreach (var id in hiddenFromSelfAfterMeeting) RestoreHostVisibility(Utils.GetPlayerById(id));
        ghosts.Clear();
        returnAfterMeeting.Clear();
        hiddenFromSelfAfterMeeting.Clear();
        wasInMeeting = false;
        generation++;
    }

    public static bool IsGhost(byte playerId) => ghosts.Count != 0 && ghosts.ContainsKey(playerId);
    public static bool IsGhost(PlayerControl pc) => pc != null && IsGhost(pc.PlayerId);

    public static bool TryInterrupt(PlayerControl pc)
    {
        if (pc == null || !ghosts.TryGetValue(pc.PlayerId, out var e) || e.OnInterrupt == null) return false;
        try { e.OnInterrupt(); }
        catch (Exception ex) { Logger.Exception(ex, "TempGhost"); }
        return true;
    }

    public static void End(PlayerControl pc)
    {
        if (pc != null) Return(pc.PlayerId, forMeeting: false);
    }

    public static void Forget(PlayerControl pc)
    {
        if (pc == null || !ghosts.Remove(pc.PlayerId, out var e)) return;
        if (e.HideFromSelf) RestoreHostVisibility(pc);
    }

    public static int RemainingSeconds(byte playerId)
        => ghosts.TryGetValue(playerId, out var e) ? Math.Max(0, CeilSeconds(e.EndAt - Time.realtimeSinceStartup)) : 0;

    private static int CeilSeconds(float seconds) => (int)Math.Ceiling(seconds);

    public static bool CanBeginIgnoringVent(PlayerControl pc) => BlockReason(pc, false) == null;

    private static string BlockReason(PlayerControl pc, bool checkVent)
    {
        if (pc == null || !AmongUsClient.Instance.AmHost) return "host";
        if (!GameStates.IsInTask || AmongUsClient.Instance.IsGameOver) return "not in task";
        if (GameStates.InMeetingUntilRevert) return "meeting";
        if (Revive.IsSettling) return "settling";
        if (Time.realtimeSinceStartup - Revive.LastMeetingAt < AfterMeetingGap || returnAfterMeeting.Count != 0) return "after meeting";
        if (!pc.IsAlive()) return "dead";
        if (IsGhost(pc.PlayerId)) return "already ghost";
        if (pc.inMovingPlat || pc.onLadder) return "moving";
        if (checkVent && pc.inVent) return "in vent";
        return null;
    }

    public static bool Begin(PlayerControl pc, float duration, Action<PlayerControl> onReturned = null, bool ignoreVent = false,
        bool hideFromSelf = false, Action onInterrupt = null)
    {
        if (BlockReason(pc, !ignoreVent) is { } reason)
        {
            Logger.Info($"幽霊になれない ({reason}): {pc?.GetNameWithRole()}", "TempGhost");
            return false;
        }
        Logger.Info($"幽霊になる: {pc.GetNameWithRole()} {duration}s", "TempGhost");

        ghosts[pc.PlayerId] = new Entry
        {
            EndAt = Time.realtimeSinceStartup + duration,
            ShownSeconds = -1,
            OnReturned = onReturned,
            HideFromSelf = hideFromSelf,
            OnInterrupt = onInterrupt,
        };
        foreach (var seer in Main.AllPlayerControls)
        {
            if (hideFromSelf && (seer == pc || seer.AmOwner)) continue;
            try { RoleView.Send(pc, seer, RoleTypes.GuardianAngel); }
            catch (Exception ex) { Logger.Exception(ex, "TempGhost"); }
        }
        Revive.BeginSettling();
        Net.SoloExile.OnHeadcountChanged();
        if (hideFromSelf)
        {
            HideOnHost(pc, true);
            Utils.NotifyRoles(SpecifySeer: pc);
            return true;
        }

        int gen = generation;
        _ = new LateTask(() =>
        {
            if (gen == generation && IsGhost(pc)) pc.RpcResetAbilityCooldown();
        }, 0.2f, "TempGhost_LockProtect");
        Utils.NotifyRoles(SpecifySeer: pc);
        return true;
    }

    public static bool ReturnAllForMeeting()
    {
        if (ghosts.Count == 0) return false;
        scratch.Clear();
        scratch.AddRange(ghosts.Keys);
        foreach (var id in scratch) Return(id, forMeeting: true);
        return true;
    }

    private static void Return(byte playerId, bool forMeeting)
    {
        if (!ghosts.Remove(playerId, out var entry)) return;
        var pc = Utils.GetPlayerById(playerId);
        if (pc == null || pc.Data == null || pc.Data.Disconnected || !pc.IsAlive())
        {
            if (entry.HideFromSelf) RestoreHostVisibility(pc);
            return;
        }
        Logger.Info($"幽霊から戻る: {pc.GetNameWithRole()}{(forMeeting ? " (会議の前)" : "")}", "TempGhost");

        if (pc.inVent) pc.inVent = false;
        ReplayLiving(pc, entry.HideFromSelf);
        RestoreHostView(pc);
        Revive.BeginSettling();
        Net.SoloExile.OnHeadcountChanged();
        if (entry.HideFromSelf)
        {
            if (forMeeting) return;
            try { entry.OnReturned?.Invoke(pc); }
            catch (Exception ex) { Logger.Exception(ex, "TempGhost"); }
            Utils.NotifyRoles(SpecifySeer: pc);
            return;
        }
        if (forMeeting) return;

        if (!SafeGround.BringBack(pc)) BringInside(pc);
        foreach (var delay in GroundCheckDelays) CheckGroundLater(pc, generation, delay);
        AfterReturn(pc, entry, generation, AfterReturnPolls);
    }

    private static void ReplayLiving(PlayerControl pc, bool hideFromSelf)
    {
        if (!hideFromSelf)
        {
            RoleView.Replay(pc);
            return;
        }
        RestoreHostVisibility(pc);
        foreach (var seer in Main.AllPlayerControls)
        {
            if (seer == pc || seer.AmOwner) continue;
            try { RoleView.Send(pc, seer, RoleView.Living(pc, seer)); }
            catch (Exception ex) { Logger.Exception(ex, "TempGhost"); }
        }
    }

    private static void HideOnHost(PlayerControl pc, bool hide)
    {
        if (!hide)
        {
            RestoreHostVisibility(pc);
            return;
        }
        if (pc == null || pc.AmOwner) return;
        try { pc.Visible = false; }
        catch (Exception ex) { Logger.Exception(ex, "TempGhost"); }
    }

    private static void RestoreHostVisibility(PlayerControl pc)
    {
        if (pc == null || pc.AmOwner || pc.Data == null) return;
        try
        {
            bool dead = pc.Data.IsDead || !pc.IsAlive();
            pc.Visible = dead ? PlayerControl.LocalPlayer?.Data?.IsDead == true : !pc.inVent;
        }
        catch (Exception ex) { Logger.Exception(ex, "TempGhost"); }
    }

    private static void RestoreHostView(PlayerControl pc)
    {
        var host = PlayerControl.LocalPlayer;
        if (host == null || pc.Data?.Role == null || !RoleManager.IsGhostRole(pc.Data.Role.Role)) return;
        try { pc.SetRoleEx(RoleView.Living(pc, host)); }
        catch (Exception ex) { Logger.Exception(ex, "TempGhost"); }
    }

    private const float AfterReturnPoll = 0.2f;
    private const int AfterReturnPolls = 10;

    private static void AfterReturn(PlayerControl pc, Entry entry, int gen, int pollsLeft)
    {
        _ = new LateTask(() =>
        {
            if (gen != generation || pc == null || !pc.IsAlive() || IsGhost(pc) || !GameStates.IsInTask) return;
            if (pc.Data?.Role?.Role == RoleTypes.GuardianAngel && pollsLeft > 0)
            {
                AfterReturn(pc, entry, gen, pollsLeft - 1);
                return;
            }
            pc.ResetKillCooldown();
            pc.SetKillCooldown();
            pc.RpcResetAbilityCooldown();
            try { entry.OnReturned?.Invoke(pc); }
            catch (Exception ex) { Logger.Exception(ex, "TempGhost"); }
            PetAbility.EnsurePet(pc);
            Utils.NotifyRoles(SpecifySeer: pc);
        }, AfterReturnPoll, "TempGhost_AfterReturn");
    }

    private static readonly float[] GroundCheckDelays = { 0.7f, 1.6f };

    private static void CheckGroundLater(PlayerControl pc, int gen, float delay)
    {
        _ = new LateTask(() =>
        {
            if (gen != generation || pc == null || !pc.IsAlive() || IsGhost(pc) || !GameStates.IsInTask || GameStates.InMeetingUntilRevert) return;
            SafeGround.BringBack(pc);
        }, delay, "TempGhost_CheckGround");
    }

    private static void BringInside(PlayerControl pc)
    {
        Vector2 pos = pc.GetTruePosition();
        if (IsStandable(pos)) return;
        Vent nearest = null;
        float best = float.MaxValue;
        foreach (var vent in ShipStatus.Instance.AllVents)
        {
            float d = ((Vector2)vent.transform.position - pos).sqrMagnitude;
            if (d < best) { best = d; nearest = vent; }
        }
        if (nearest == null) return;
        Logger.Info($"マップの外にいたのでベントへ戻す: {pc.GetNameWithRole()} {pos} → {nearest.name}", "TempGhost");
        pc.RpcSnapTo((Vector2)nearest.transform.position + new Vector2(0f, 0.3636f), force: true);
    }

    private static readonly Collider2D[] overlapBuffer = new Collider2D[10];

    /// マップごとの分け方と Polus の範囲の値は Endless Host Roles の ExtendedPlayerControl.IsInsideMap
    /// (https://github.com/Gurge44/EndlessHostRoles, GPL-3.0) から取った。
    internal static bool IsStandable(Vector2 pos)
    {
        int floors = Physics2D.OverlapPointNonAlloc(pos, overlapBuffer, Constants.ShipOnlyMask);
        bool inRoom = pos.GetPlainShipRoom() != null;
        return GameMap.Base switch
        {
            MapNames.Skeld => inRoom,
            MapNames.MiraHQ => floors >= 1 || inRoom,
            MapNames.Polus => floors >= 1 || (pos.y is >= -26.11f and <= -6.41f && pos.x is >= 3.56f and <= 32.68f),
            MapNames.Airship => floors >= 1,
            MapNames.Fungle => floors >= 2,
            _ => true,
        };
    }

    private static void Update()
    {
        if (ghosts.Count == 0 && returnAfterMeeting.Count == 0) return;
        var client = AmongUsClient.Instance;
        if (!client || !client.AmHost || !GameStates.IsInGame) return;
        float now = Time.realtimeSinceStartup;

        bool inMeeting = MeetingHud.Instance || ExileController.Instance || AntiBlackout.IsCached;
        if (inMeeting)
        {
            wasInMeeting = true;
            if (ghosts.Count != 0)
            {
                foreach (var (id, e) in ghosts)
                {
                    if (!returnAfterMeeting.Contains(id)) returnAfterMeeting.Add(id);
                    if (e.HideFromSelf) hiddenFromSelfAfterMeeting.Add(id);
                }
                ghosts.Clear();
            }
            return;
        }
        if (wasInMeeting)
        {
            wasInMeeting = false;
            if (returnAfterMeeting.Count != 0) ScheduleReturnAfterMeeting();
        }

        if (ghosts.Count == 0) return;
        scratch.Clear();
        foreach (var (id, entry) in ghosts)
        {
            var pc = Utils.GetPlayerById(id);
            if (pc == null || pc.Data == null || pc.Data.Disconnected || !pc.IsAlive())
            {
                if (entry.HideFromSelf) RestoreHostVisibility(pc);
                scratch.Add(id);
                continue;
            }
            if (now >= entry.EndAt)
            {
                scratch.Add(id);
                continue;
            }
            if (entry.HideFromSelf && !pc.AmOwner) pc.Visible = false;
            int shown = CeilSeconds(entry.EndAt - now);
            if (shown != entry.ShownSeconds)
            {
                entry.ShownSeconds = shown;
                Utils.NotifyRoles(SpecifySeer: pc);
            }
        }
        foreach (var id in scratch)
        {
            if (ghosts.TryGetValue(id, out var entry) && now >= entry.EndAt) Return(id, forMeeting: false);
            else ghosts.Remove(id);
        }
    }

    private static void ScheduleReturnAfterMeeting()
    {
        var ids = returnAfterMeeting.ToArray();
        var hidden = new HashSet<byte>(hiddenFromSelfAfterMeeting);
        int gen = generation;
        _ = new LateTask(() =>
        {
            // 暗転対策が客の画面の役職を戻し終えるまで待つ (先に送ると身代わりを上書きする)
            if (gen == generation && GameStates.IsInTask && AntiBlackout.IsRevertPending) { ScheduleReturnAfterMeeting(); return; }
            returnAfterMeeting.Clear();
            hiddenFromSelfAfterMeeting.Clear();
            if (gen != generation || !GameStates.IsInTask) return;
            foreach (var id in ids)
            {
                var pc = Utils.GetPlayerById(id);
                if (pc == null || pc.Data == null || pc.Data.Disconnected || !pc.IsAlive())
                {
                    if (hidden.Contains(id)) RestoreHostVisibility(pc);
                    continue;
                }
                Logger.Info($"会議を持ち越した幽霊を戻す: {pc.GetNameWithRole()}", "TempGhost");
                ReplayLiving(pc, hidden.Contains(id));
                RestoreHostView(pc);
                _ = new LateTask(() => PetAbility.EnsurePet(pc), AfterReturnPoll, "TempGhost_AfterMeetingPet");
            }
            Revive.BeginSettling();
        }, AfterMeetingReplayDelay, "TempGhost_AfterMeeting");
    }

    [HarmonyPatch(typeof(ModManager), nameof(ModManager.LateUpdate))]
    [TownOfHostL.Core.Modes.PatchBundle(TownOfHostL.Core.Modes.PatchBundles.Standard)]
    private static class DrivePatch
    {
        public static void Postfix() => Update();
    }
}
