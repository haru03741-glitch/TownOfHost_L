using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using Hazel;
using InnerNet;
using TownOfHostL.Core.Modes;
using UnityEngine;
using static TownOfHostL.Translator;

namespace TownOfHostL.Modules;

public static class LobbyShapeshift
{
    private const string Tag = "LobbyShapeshift";
    private const float PressCooldown = 1.5f;
    private const float PetFixDelay = 1.3f;
    private const float SendInterval = 0.2f;
    private const float JoinResendDelay = 3f;

    public static readonly string[] TargetModes = { "LobbyShapeshiftTarget.Nearest", "LobbyShapeshiftTarget.Random", "LobbyShapeshiftTarget.InOrder" };
    private const int TargetNearest = 0, TargetRandom = 1;

    private static readonly Dictionary<byte, (byte target, float at)> shifted = new();
    // 演出だけを流している途中の人。値は元の姿を送る時刻 (演出をまだ送っていない間は無限大)
    private static readonly Dictionary<byte, float> restoreAt = new();
    private static readonly Dictionary<byte, float> lastPressAt = new();
    private static readonly List<(byte pc, byte target, bool animate, bool shift)> queue = new();
    private static float nextSendAt;
    private static float joinResendAt = -1f;

    private static bool Enabled => Options.LobbyShapeshift != null && Options.LobbyShapeshift.GetBool()
        && AmongUsClient.Instance && AmongUsClient.Instance.AmHost
        && GameStates.IsLobby && !GameStates.IsFreePlay && !AmongUsClient.Instance.IsGameStarted
        && (!GameStartManager.InstanceExists || GameStartManager.Instance.startState == GameStartManager.StartingStates.NotStarting);

    public static bool IsShifted(byte playerId) => shifted.ContainsKey(playerId);

    public static void OnGameJoined()
    {
        shifted.Clear();
        restoreAt.Clear();
        lastPressAt.Clear();
        queue.Clear();
        joinResendAt = -1f;
    }

    public static void OnPlayerJoined()
    {
        if (shifted.Count > 0) joinResendAt = Time.realtimeSinceStartup + JoinResendDelay;
    }

    public static void OnPlayerLeft(byte playerId)
    {
        shifted.Remove(playerId);
        restoreAt.Remove(playerId);
        lastPressAt.Remove(playerId);
        foreach (var id in shifted.Where(kv => kv.Value.target == playerId).Select(kv => kv.Key).ToList())
            Revert(Utils.GetPlayerById(id), false);
    }

    public static void OnPet(PlayerControl pc)
    {
        if (HostLobbyExit.Pending) return;
        if (!Enabled || !CanUse(pc)) return;
        Toggle(pc, null);
    }

    public static void Command(ChatCommandContext c)
    {
        var pc = c.Player;
        if (pc == null) return;
        void Reply(string text)
        {
            if (pc.AmOwner) HostNote.Post(text);
            else Utils.SendMessage(text, pc.PlayerId, GetString("LobbyShapeshift.Header"));
        }
        if (!GameStates.IsLobby) { Reply(GetString("LobbyShapeshift.LobbyOnly")); return; }
        if (!Enabled) { Reply(GetString("LobbyShapeshift.Disabled")); return; }
        if (!CanUse(pc)) return;
        var arg = string.Join(" ", c.Args.Skip(1)).Trim();
        PlayerControl target = null;
        if (arg.Length > 0)
        {
            if (arg is "off" or "戻る" or "解除")
            {
                if (shifted.ContainsKey(pc.PlayerId)) Revert(pc, true);
                return;
            }
            target = FindTarget(arg);
            if (target == null || target == pc) { Reply(string.Format(GetString("LobbyShapeshift.NotFound"), arg)); return; }
        }
        Toggle(pc, target);
    }

    private static bool CanUse(PlayerControl pc)
    {
        if (pc == null || pc.Data == null || pc.Data.Disconnected || Core.CustomNetObject.Is(pc)) return false;
        float now = Time.realtimeSinceStartup;
        if (lastPressAt.TryGetValue(pc.PlayerId, out var last) && now - last < PressCooldown) return false;
        lastPressAt[pc.PlayerId] = now;
        return true;
    }

    private static void Toggle(PlayerControl pc, PlayerControl target)
    {
        if (target == null && shifted.ContainsKey(pc.PlayerId))
        {
            Revert(pc, true);
            return;
        }
        target ??= PickTarget(pc);
        if (target == null) return;
        Shift(pc, target);
    }

    private static IEnumerable<PlayerControl> Candidates(PlayerControl pc)
        => Main.AllPlayerControls.Where(p => p != null && p != pc && p.Data != null && !p.Data.Disconnected && !Core.CustomNetObject.Is(p));

    private static PlayerControl PickTarget(PlayerControl pc)
    {
        var list = Candidates(pc).OrderBy(p => p.PlayerId).ToList();
        if (list.Count == 0) return null;
        switch (Options.LobbyShapeshiftTarget.GetValue())
        {
            case TargetNearest:
                {
                    var from = pc.GetTruePosition();
                    return list.OrderBy(p => Vector2.Distance(p.GetTruePosition(), from)).First();
                }
            case TargetRandom:
                return list[IRandom.Instance.Next(list.Count)];
            default:
                {
                    byte after = shifted.TryGetValue(pc.PlayerId, out var s) ? s.target : pc.PlayerId;
                    return list.FirstOrDefault(p => p.PlayerId > after) ?? list[0];
                }
        }
    }

    private static PlayerControl FindTarget(string arg)
    {
        if (byte.TryParse(arg, out var id)) return Utils.GetPlayerById(id);
        var byColor = Main.AllPlayerControls.Where(p => p?.Data != null && !Core.CustomNetObject.Is(p)
            && string.Equals(Palette.GetColorName(p.Data.DefaultOutfit.ColorId), arg, StringComparison.OrdinalIgnoreCase)).ToList();
        if (byColor.Count == 1) return byColor[0];
        return ChatCommands.FindPlayer(arg);
    }

    private static void Shift(PlayerControl pc, PlayerControl target)
    {
        restoreAt.Remove(pc.PlayerId);
        Enqueue(pc.PlayerId, target.PlayerId, true, true);
        shifted[pc.PlayerId] = (target.PlayerId, Time.realtimeSinceStartup);
        Logger.Info($"{pc.GetPlainName()} が {target.GetPlainName()} に変身した", Tag);
        var ownPet = pc.Data.DefaultOutfit.PetId;
        if (PetAbility.IsPet(ownPet) && !PetAbility.IsPet(target.Data.DefaultOutfit.PetId))
        {
            byte pid = pc.PlayerId, tid = target.PlayerId;
            _ = new LateTask(() =>
            {
                var p = Utils.GetPlayerById(pid);
                if (p == null || p.Data == null || !GameStates.IsLobby) return;
                if (!shifted.TryGetValue(pid, out var s) || s.target != tid) return;
                Enqueue(pid, pid, false, false);
            }, PetFixDelay, "LobbyShapeshiftPet");
        }
    }

    // 自分の姿への Shapeshift を演出つきで送ると、本人の画面では本編が能力のボタンを作り直そうとして例外になり
    // (ロビーの役職には能力が無い)、縮めた体の大きさが戻らない。演出は今の変身先のまま流し、元の姿は演出なしで送る
    private static void Revert(PlayerControl pc, bool animate)
    {
        if (pc == null) return;
        if (animate && pc.Data != null && !pc.Data.Disconnected && shifted.TryGetValue(pc.PlayerId, out var now)
            && Utils.GetPlayerById(now.target) is { } look && look.Data != null && !look.Data.Disconnected)
        {
            if (restoreAt.ContainsKey(pc.PlayerId)) return;
            restoreAt[pc.PlayerId] = float.PositiveInfinity;
            Enqueue(pc.PlayerId, now.target, true, true);
            return;
        }
        restoreAt.Remove(pc.PlayerId);
        var shiftedAt = shifted.TryGetValue(pc.PlayerId, out var s) ? s.at : -1f;
        shifted.Remove(pc.PlayerId);
        if (pc.Data == null || pc.Data.Disconnected) return;
        Enqueue(pc.PlayerId, pc.PlayerId, false, true);
        Logger.Info($"{pc.GetPlainName()} が元の姿に戻った", Tag);
        if (shiftedAt >= 0f)
        {
            float left = ShiftAnimationTime - (Time.realtimeSinceStartup - shiftedAt);
            if (left > 0f)
            {
                byte id = pc.PlayerId;
                _ = new LateTask(() =>
                {
                    var p = Utils.GetPlayerById(id);
                    if (p == null || p.Data == null || p.Data.Disconnected || shifted.ContainsKey(id)) return;
                    if (!GameStates.IsLobby || !AmongUsClient.Instance || AmongUsClient.Instance.IsGameStarted) return;
                    Enqueue(id, id, false, true);
                    Logger.Info($"{p.GetPlainName()} の変身の演出が終わったので、もう一度戻す", Tag);
                }, left + 0.2f, "LobbyShapeshiftRevertAgain");
            }
        }
    }

    private const float ShiftAnimationTime = 1.5f;
    private const float RestoreDelay = 1.1f;

    public static void RevertAll(string why)
    {
        if (shifted.Count == 0) return;
        foreach (var id in shifted.Keys.ToList()) Revert(Utils.GetPlayerById(id), false);
        Logger.Info($"全員を元の姿に戻した ({why})", Tag);
    }

    internal static bool RevertAllForExit(bool wait, out float seconds)
    {
        seconds = 0f;
        if (shifted.Count == 0 || !AmongUsClient.Instance || !AmongUsClient.Instance.AmHost || !GameStates.IsLobby) return false;
        RevertAll("exit");
        if (wait) seconds = queue.Count * SendInterval + 0.3f;
        else Flush(int.MaxValue);
        return true;
    }

    internal static bool HasPending => queue.Count > 0;

    private static void Enqueue(byte pc, byte target, bool animate, bool shift)
    {
        if (shift) queue.RemoveAll(q => q.shift && q.pc == pc);
        queue.Add((pc, target, animate, shift));
        Flush(1);
    }

    private static void Flush(int max)
    {
        float now = Time.realtimeSinceStartup;
        while (queue.Count > 0 && max > 0)
        {
            if (max != int.MaxValue && now < nextSendAt) return;
            var q = queue[0];
            queue.RemoveAt(0);
            var pc = Utils.GetPlayerById(q.pc);
            var target = Utils.GetPlayerById(q.target);
            if (pc == null || target == null || pc.Data == null || pc.Data.Disconnected || pc.GetClientId() < 0 || target.GetClientId() < 0)
            {
                // 演出を流せなくても、元の姿へは戻す
                if (q.shift && q.animate && restoreAt.ContainsKey(q.pc)) restoreAt[q.pc] = now;
                continue;
            }
            if (q.shift)
            {
                Send(pc, target, q.animate);
                if (q.animate && restoreAt.ContainsKey(q.pc))
                {
                    restoreAt[q.pc] = now + RestoreDelay;
                    shifted[q.pc] = (q.target, now);
                }
            }
            else if (PetAbility.IsPet(pc.Data.DefaultOutfit.PetId)) Core.Modes.VanillaHideAndSeekRoles.SetPet(pc, pc.Data.DefaultOutfit.PetId);
            nextSendAt = now + SendInterval;
            max--;
        }
    }

    private static void Send(PlayerControl pc, PlayerControl target, bool animate)
    {
        pc.Shapeshift(target, animate);
        var writer = AmongUsClient.Instance.StartRpcImmediately(pc.NetId, (byte)RpcCalls.Shapeshift, SendOption.Reliable);
        writer.WriteNetObject(target);
        writer.Write(animate);
        AmongUsClient.Instance.FinishRpcImmediately(writer);
        Net.ChatShield.RelayLobbyShapeshift(pc, target);
    }

    private static void RestoreDue()
    {
        float now = Time.realtimeSinceStartup;
        foreach (var id in restoreAt.Where(kv => now >= kv.Value).Select(kv => kv.Key).ToList())
        {
            restoreAt.Remove(id);
            Revert(Utils.GetPlayerById(id), false);
        }
    }

    public static void Update()
    {
        if (shifted.Count == 0 || !AmongUsClient.Instance || !AmongUsClient.Instance.AmHost) return;
        if (!GameStates.IsLobby) { shifted.Clear(); restoreAt.Clear(); queue.Clear(); return; }
        if (!Enabled) { RevertAll("off"); return; }
        if (joinResendAt >= 0f && Time.realtimeSinceStartup >= joinResendAt)
        {
            joinResendAt = -1f;
            foreach (var (id, s) in shifted.ToList())
                if (!restoreAt.ContainsKey(id) && !queue.Exists(q => q.shift && q.pc == id)) Enqueue(id, s.target, false, true);
        }
        float limit = Options.LobbyShapeshiftDuration.GetFloat();
        if (limit <= 0f) return;
        float now = Time.realtimeSinceStartup;
        foreach (var (id, s) in shifted.ToList())
            if (now - s.at >= limit) Revert(Utils.GetPlayerById(id), true);
    }

    [PatchBundle(PatchBundles.Core)]
    [HarmonyPatch(typeof(GameStartManager), nameof(GameStartManager.ReallyBegin))]
    static class BeginPatch
    {
        public static void Postfix()
        {
            if (AmongUsClient.Instance && AmongUsClient.Instance.AmHost) RevertAll("countdown");
        }
    }

    [PatchBundle(PatchBundles.Core)]
    [HarmonyPatch(typeof(AmongUsClient), nameof(AmongUsClient.StartGame))]
    static class StartGamePatch
    {
        public static void Prefix()
        {
            if (!AmongUsClient.Instance || !AmongUsClient.Instance.AmHost) return;
            RevertAll("start");
            Flush(int.MaxValue);
        }
    }

    [PatchBundle(PatchBundles.Core)]
    [HarmonyPatch(typeof(LobbyBehaviour), nameof(LobbyBehaviour.Update))]
    static class LobbyUpdatePatch
    {
        public static void Postfix()
        {
            if (restoreAt.Count > 0) RestoreDue();
            if (queue.Count > 0 && AmongUsClient.Instance && AmongUsClient.Instance.AmHost) Flush(1);
        }
    }
}
