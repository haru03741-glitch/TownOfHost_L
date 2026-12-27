using System;
using System.Collections.Generic;
using Hazel;
using HarmonyLib;
using TownOfHostL.Attributes;
using UnityEngine;

namespace TownOfHostL.Modules;

public static class VentCage
{
    private sealed class Entry
    {
        public int VentId;
        public float ReleaseAt;
        public Action<PlayerControl> OnReleased;
    }

    private const int MaxCaged = 4;

    private static readonly Dictionary<byte, Entry> caged = new();
    private static readonly List<byte> scratch = new();

    public static bool Forcing { get; private set; }

    [GameModuleInitializer]
    public static void Init() => caged.Clear();

    public static bool IsCaged(byte playerId) => caged.Count != 0 && caged.ContainsKey(playerId);
    public static bool IsCaged(PlayerControl pc) => pc != null && IsCaged(pc.PlayerId);

    public static string BlockReason(PlayerControl pc)
    {
        if (pc == null || !AmongUsClient.Instance.AmHost) return "host";
        if (ShipStatus.Instance == null || !GameStates.IsInTask || !Main.IsSetRoleFinished) return "not in task";
        if (AmongUsClient.Instance.IsGameOver || GameEndChecker.EndingStarted) return "game over";
        if (GameStates.InMeetingUntilRevert) return "meeting";
        if (!pc.IsAlive() || pc.Data == null || pc.Data.Disconnected) return "dead";
        if (IsCaged(pc)) return "already caged";
        if (caged.Count >= MaxCaged) return "too many";
        if (TempGhost.IsGhost(pc)) return "ghost";
        if (pc.inVent || pc.walkingToVent || pc.MyPhysics.Animations.IsPlayingEnterVentAnimation()) return "in vent";
        if (pc.onLadder || pc.inMovingPlat || pc.MyPhysics.Animations.IsPlayingAnyLadderAnimation()) return "moving";
        return null;
    }

    public static bool Trap(PlayerControl pc, float seconds, Action<PlayerControl> onReleased = null)
    {
        if (BlockReason(pc) is { } reason)
        {
            Logger.Info($"閉じ込められない ({reason}): {pc?.GetNameWithRole()}", nameof(VentCage));
            return false;
        }
        var vent = NearestVent(pc.GetTruePosition());
        if (vent == null) return false;
        DecoyClone.ReleaseOwner(pc.PlayerId);
        if (!pc.RpcSnapTo((Vector2)vent.transform.position + new Vector2(0f, 0.3636f))) return false;

        caged[pc.PlayerId] = new Entry { VentId = vent.Id, ReleaseAt = Time.time + seconds, OnReleased = onReleased };
        Logger.Info($"閉じ込める: {pc.GetNameWithRole()} → {vent.name}({vent.Id}) {seconds}s", nameof(VentCage));

        var writer = AmongUsClient.Instance.StartRpcImmediately(pc.MyPhysics.NetId, (byte)RpcCalls.EnterVent, SendOption.Reliable, -1);
        writer.WritePacked(vent.Id);
        AmongUsClient.Instance.FinishRpcImmediately(writer);
        Forcing = true;
        try { pc.MyPhysics.StartCoroutine(pc.MyPhysics.CoEnterVent(vent.Id)); }
        finally { Forcing = false; }
        return true;
    }

    public static void Release(PlayerControl pc)
    {
        if (pc == null || !caged.Remove(pc.PlayerId, out var entry)) return;
        var exit = PickExitVent(entry.VentId);
        Logger.Info($"出す: {pc.GetNameWithRole()} → {exit}", nameof(VentCage));
        pc.MyPhysics.RpcBootFromVent(exit);
        InvokeReleased(pc, entry);
    }

    public static void ReleaseAllForMeeting()
    {
        if (caged.Count == 0) return;
        scratch.Clear();
        scratch.AddRange(caged.Keys);
        foreach (var id in scratch)
        {
            var pc = Utils.GetPlayerById(id);
            if (pc == null || pc.Data == null || pc.Data.Disconnected) caged.Remove(id);
            else Release(pc);
        }
    }

    public static bool BootToNearestVent(PlayerControl pc)
    {
        if (pc == null || !AmongUsClient.Instance.AmHost || ShipStatus.Instance == null || !GameStates.IsInTask) return false;
        if (GameStates.InMeetingUntilRevert) return false;
        if (!pc.IsAlive() || pc.Data == null || pc.Data.Disconnected) return false;
        if (pc.onLadder || pc.inMovingPlat || pc.MyPhysics.Animations.IsPlayingAnyLadderAnimation()) return false;
        var vent = NearestVent(pc.GetTruePosition());
        if (vent == null) return false;
        caged.Remove(pc.PlayerId, out var entry);
        Logger.Info($"一番近いベントから出す: {pc.GetNameWithRole()} → {vent.name}({vent.Id})", nameof(VentCage));
        pc.MyPhysics.RpcBootFromVent(vent.Id);
        if (entry != null) InvokeReleased(pc, entry);
        return true;
    }

    private static void InvokeReleased(PlayerControl pc, Entry entry)
    {
        try { entry.OnReleased?.Invoke(pc); }
        catch (Exception ex) { Logger.Exception(ex, nameof(VentCage)); }
    }

    private static Vent NearestVent(Vector2 pos)
    {
        Vent nearest = null;
        float best = float.MaxValue;
        foreach (var vent in ShipStatus.Instance.AllVents)
        {
            float d = ((Vector2)vent.transform.position - pos).sqrMagnitude;
            if (d < best) { best = d; nearest = vent; }
        }
        return nearest;
    }

    private static int PickExitVent(int entryId)
    {
        var vents = ShipStatus.Instance?.AllVents;
        if (vents == null || vents.Length < 2) return entryId;
        int pick = IRandom.Instance.Next(vents.Length - 1);
        foreach (var vent in vents)
        {
            if (vent.Id == entryId) continue;
            if (pick-- == 0) return vent.Id;
        }
        return entryId;
    }

    private static void Update()
    {
        if (caged.Count == 0 || !AmongUsClient.Instance.AmHost) return;
        if (!GameStates.IsInGame || AmongUsClient.Instance.IsGameOver || GameEndChecker.EndingStarted) { caged.Clear(); return; }
        scratch.Clear();
        scratch.AddRange(caged.Keys);
        foreach (var id in scratch)
        {
            if (!caged.TryGetValue(id, out var entry)) continue;
            var pc = Utils.GetPlayerById(id);
            if (pc == null || pc.Data == null || pc.Data.Disconnected)
            {
                caged.Remove(id);
                continue;
            }
            if (!pc.IsAlive())
            {
                caged.Remove(id);
                pc.MyPhysics.RpcBootFromVent(entry.VentId);
                InvokeReleased(pc, entry);
                continue;
            }
            if (MeetingHud.Instance || ExileController.Instance || MeetingStates.MeetingCalled)
            {
                caged.Remove(id);
                InvokeReleased(pc, entry);
                continue;
            }
            if (Time.time >= entry.ReleaseAt) Release(pc);
        }
    }

    public static void OnExitVent(PlayerPhysics physics)
    {
        if (caged.Count == 0 || physics?.myPlayer == null) return;
        if (!caged.Remove(physics.myPlayer.PlayerId, out var entry)) return;
        Logger.Info($"ベントから出た: {physics.myPlayer.GetNameWithRole()}", nameof(VentCage));
        InvokeReleased(physics.myPlayer, entry);
    }

    [HarmonyPatch(typeof(ModManager), nameof(ModManager.LateUpdate))]
    [TownOfHostL.Core.Modes.PatchBundle(TownOfHostL.Core.Modes.PatchBundles.Standard)]
    private static class DrivePatch
    {
        public static void Postfix() => Update();
    }
}
