using System;
using System.Collections.Generic;
using AmongUs.GameOptions;
using HarmonyLib;
using TownOfHostL.Attributes;
using UnityEngine;

namespace TownOfHostL.Modules;

///   暗転対策の数え方にも入る)。自分の画面でキルを持つ客 (デシンクのキル役) には送らない。仲間に見えてキルできなくなるため。
/// - 後で対象の SetRole がその客へ届くと、通常の GameManager の下で体が決め直されて外れる (暗転対策のキル後の送り直しなど)。
public static class SeekerBody
{
    private sealed class Entry
    {
        public Action OnApplied;
        public Action OnReleased;
        public readonly Dictionary<byte, RoleTypes> Original = new();
    }

    private static readonly Dictionary<byte, Entry> masked = new();
    private static readonly Dictionary<byte, float> applyAt = new();
    private static readonly HashSet<byte> releaseAfterWindow = new();
    private static readonly List<byte> sending = new();
    private static readonly List<byte> work = new();
    private static bool selfSending;

    public static bool IsMasked(byte playerId) => masked.ContainsKey(playerId);
    public static bool Active => GameManagerWindow.InWindow || masked.Count > 0;

    [GameModuleInitializer]
    public static void Init()
    {
        masked.Clear();
        applyAt.Clear();
        releaseAfterWindow.Clear();
        sending.Clear();
        selfSending = false;
    }

    public static void Apply(PlayerControl pc, Action onApplied = null, Action onReleased = null)
    {
        if (pc == null || !AmongUsClient.Instance.AmHost) return;
        if (!masked.TryGetValue(pc.PlayerId, out var entry)) masked[pc.PlayerId] = entry = new();
        entry.OnApplied = onApplied;
        entry.OnReleased = onReleased;
        releaseAfterWindow.Remove(pc.PlayerId);
        RequestApply(pc.PlayerId, 0f);
        Logger.Info($"鬼の体を付ける: {pc.GetNameWithRole()}", nameof(SeekerBody));
    }

    /// <summary>pc の鬼の体を外す (見え方を元に戻す)。窓の最中なら窓の後で外す</summary>
    public static void Release(PlayerControl pc)
    {
        if (pc == null || !masked.ContainsKey(pc.PlayerId)) return;
        applyAt.Remove(pc.PlayerId);
        if (GameManagerWindow.InWindow)
        {
            releaseAfterWindow.Add(pc.PlayerId);
            return;
        }
        Restore(pc.PlayerId, notify: false);
    }

    public static void ReleaseAllForMeeting()
    {
        if (masked.Count == 0) return;
        applyAt.Clear();
        work.Clear();
        work.AddRange(masked.Keys);
        foreach (var id in work)
        {
            if (GameManagerWindow.InWindow) releaseAfterWindow.Add(id);
            else Restore(id, notify: true);
        }
        Revive.BeginSettling();
    }

    internal static void OnRoleSent(PlayerControl target, PlayerControl seer)
    {
        if (selfSending || target == null || !masked.TryGetValue(target.PlayerId, out var entry)) return;
        if (seer != null && !seer.AmOwner && !entry.Original.ContainsKey(seer.PlayerId)) return;
        RequestApply(target.PlayerId, 0.5f);
    }

    private static void RequestApply(byte id, float delay)
    {
        float at = Time.realtimeSinceStartup + delay;
        if (!applyAt.TryGetValue(id, out var cur) || cur < at) applyAt[id] = at;
    }

    private static void Update()
    {
        var client = AmongUsClient.Instance;
        if (!client || !client.AmHost || !GameStates.IsInGame || GameManagerWindow.InWindow) return;
        DropDead();
        if (releaseAfterWindow.Count > 0) RestorePendingReleases();
        if (applyAt.Count == 0 || !GameManagerWindow.CanOpen()) return;
        float now = Time.realtimeSinceStartup;
        sending.Clear();
        foreach (var (id, at) in applyAt) if (now >= at) sending.Add(id);
        if (sending.Count == 0) return;
        foreach (var id in sending) applyAt.Remove(id);
        Logger.Info($"窓を開ける: [{string.Join(",", sending)}]", nameof(SeekerBody));
        GameManagerWindow.Open(GameModes.HideNSeek, SendAll, OnWindowClosed);
    }

    private static void SendAll()
    {
        foreach (var id in sending) SendMask(id);
    }

    private static void OnWindowClosed()
    {
        foreach (var id in sending)
        {
            if (releaseAfterWindow.Contains(id)) continue;
            if (masked.TryGetValue(id, out var entry))
            {
                try { entry.OnApplied?.Invoke(); }
                catch (Exception ex) { Logger.Exception(ex, nameof(SeekerBody)); }
            }
        }
        sending.Clear();
        if (releaseAfterWindow.Count > 0) RestorePendingReleases();
    }

    private static void RestorePendingReleases()
    {
        work.Clear();
        work.AddRange(releaseAfterWindow);
        releaseAfterWindow.Clear();
        foreach (var id in work) Restore(id, notify: true);
    }

    private static void DropDead()
    {
        if (masked.Count == 0) return;
        work.Clear();
        foreach (var id in masked.Keys)
        {
            var pc = Utils.GetPlayerById(id);
            if (pc == null || pc.Data == null || pc.Data.Disconnected || !pc.IsAlive()) work.Add(id);
        }
        foreach (var id in work)
        {
            var entry = masked[id];
            masked.Remove(id);
            applyAt.Remove(id);
            try { entry.OnReleased?.Invoke(); }
            catch (Exception ex) { Logger.Exception(ex, nameof(SeekerBody)); }
        }
    }

    private static void SendMask(byte id)
    {
        var target = Utils.GetPlayerById(id);
        if (target == null || !target.IsAlive() || !masked.TryGetValue(id, out var entry)) return;
        selfSending = true;
        try
        {
            foreach (var seer in Main.AllPlayerControls)
            {
                if (seer.Data == null || seer.Data.Disconnected) continue;
                if (seer.AmOwner)
                {
                    target.MyPhysics.SetBodyType(PlayerBodyTypes.Seeker);
                    continue;
                }
                if (seer.GetClientId() == -1) continue;
                var current = RoleView.Living(target, seer);
                RoleTypes send;
                if (seer.PlayerId == target.PlayerId || RoleView.IsKillerRole(current)) send = current;
                else if (seer.IsAlive() && RoleView.IsKillerRole(RoleView.Living(seer, seer))) continue;
                else send = RoleTypes.Impostor;
                entry.Original.TryAdd(seer.PlayerId, current);
                RoleView.Send(target, seer, send);
            }
        }
        finally { selfSending = false; }
    }

    private static void Restore(byte id, bool notify)
    {
        if (!masked.Remove(id, out var entry)) return;
        applyAt.Remove(id);
        var target = Utils.GetPlayerById(id);
        if (target != null && target.IsAlive() && target.Data != null && !target.Data.Disconnected)
        {
            selfSending = true;
            try
            {
                if (GameManager.Instance) target.MyPhysics.SetBodyType(GameManager.Instance.GetBodyType(target));
                foreach (var (seerId, role) in entry.Original)
                {
                    var seer = Utils.GetPlayerById(seerId);
                    if (seer == null) continue;
                    RoleView.Send(target, seer, role);
                }
            }
            finally { selfSending = false; }
            Revive.BeginSettling();
        }
        Logger.Info($"鬼の体を外す: {target?.GetNameWithRole() ?? id.ToString()}", nameof(SeekerBody));
        if (!notify) return;
        try { entry.OnReleased?.Invoke(); }
        catch (Exception ex) { Logger.Exception(ex, nameof(SeekerBody)); }
    }

    [HarmonyPatch(typeof(ShipStatus), nameof(ShipStatus.FixedUpdate))]
    [TownOfHostL.Core.Modes.PatchBundle(TownOfHostL.Core.Modes.PatchBundles.Standard)]
    private static class TickPatch
    {
        public static void Postfix() => Update();
    }
}
