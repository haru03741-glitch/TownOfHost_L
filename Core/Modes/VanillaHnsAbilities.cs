using System;
using System.Collections.Generic;
using AmongUs.GameOptions;
using HarmonyLib;
using UnityEngine;

namespace TownOfHostL.Core.Modes;

[PatchBundle(PatchBundles.VanillaHideAndSeek)]
public static class VanillaHnsAbilities
{
    private static readonly Dictionary<byte, float> usedAt = new();
    private static readonly Dictionary<byte, float> readyAt = new();
    private static readonly Dictionary<byte, float> guardReadyAt = new();
    private static readonly Dictionary<byte, float> protectedUntil = new();
    private static readonly Dictionary<byte, float> lastBlockedAt = new();
    private const float BlockedNoticeInterval = 1f;
    private static readonly HashSet<byte> pendingRevert = new();
    private static readonly HashSet<byte> pendingAppear = new();
    private static readonly HashSet<byte> cancelling = new();
    private static readonly Dictionary<byte, float> lastStrayAppearAt = new();
    private static readonly Dictionary<byte, int> cancelSerial = new();
    private const float CancelFallbackSeconds = 6f;
    private static bool hostCall;

    private static float Now => Time.realtimeSinceStartup;
    private static float Duration => Options.VanillaHnsAbilityDuration.GetInt();
    private static float Cooldown => Options.VanillaHnsAbilityCooldown.GetInt();

    private static bool Active
        => AmongUsClient.Instance && AmongUsClient.Instance.AmHost && AmongUsClient.Instance.IsGameStarted
           && GameOptionsManager.Instance != null && GameOptionsManager.Instance.currentGameMode == GameModes.HideNSeek;

    public static void Reset()
    {
        usedAt.Clear();
        readyAt.Clear();
        guardReadyAt.Clear();
        protectedUntil.Clear();
        lastBlockedAt.Clear();
        pendingRevert.Clear();
        pendingAppear.Clear();
        cancelling.Clear();
        lastStrayAppearAt.Clear();
    }

    private static void Finished(byte id)
    {
        usedAt.Remove(id);
        readyAt[id] = Now + Cooldown;
    }

    internal static bool InUse(byte id) => usedAt.ContainsKey(id);

    internal static void End(PlayerControl pc)
    {
        byte id = pc.PlayerId;
        if (pc.Data?.Role?.Role != RoleTypes.Shapeshifter || !usedAt.ContainsKey(id)) return;
        pendingRevert.Remove(id);
        Finished(id);
        hostCall = true;
        try { pc.CheckShapeshift(pc, false); }
        finally { hostCall = false; }
    }

    internal static void OnPet(PlayerControl pc)
    {
        if (!Active || !pc || pc.Data?.Role?.Role != RoleTypes.Phantom) return;
        byte id = pc.PlayerId;
        if (!usedAt.ContainsKey(id)) return;
        pendingAppear.Remove(id);
        Finished(id);
        Logger.Info($"{pc.Data.PlayerName}: ペットで姿を出します", nameof(VanillaHnsAbilities));
        hostCall = true;
        try { pc.CheckAppear(true); }
        finally { hostCall = false; }
    }

    internal static bool IsGuarded(byte id) => protectedUntil.TryGetValue(id, out var t) && Now < t;

    private static bool CanUse(byte id) => !usedAt.ContainsKey(id) && !(readyAt.TryGetValue(id, out var r) && Now < r);

    private static bool Hold(byte id, HashSet<byte> pending)
    {
        if (!usedAt.TryGetValue(id, out var t) || Now - t >= Duration) return false;
        if (pending.Add(id)) Logger.Info($"{id}: 戻しを {Duration - (Now - t):0.0} 秒待たせます", nameof(VanillaHnsAbilities));
        return true;
    }

    [HarmonyPatch(typeof(PlayerControl), nameof(PlayerControl.CheckShapeshift))]
    private static class ShapeshiftPatch
    {
        [HarmonyPriority(Priority.First)]
        public static bool Prefix(PlayerControl __instance, [HarmonyArgument(0)] PlayerControl target)
        {
            if (!Active || hostCall || !__instance || !target) return true;
            byte id = __instance.PlayerId;
            if (target == __instance)
            {
                if (Hold(id, pendingRevert))
                {
                    if (!__instance.AmOwner) SendToSelf(__instance, RpcCalls.RejectShapeshift, null);
                    return false;
                }
                if (usedAt.ContainsKey(id)) Finished(id);
                return true;
            }
            if (!CanUse(id))
            {
                __instance.RpcRejectShapeshift();
                return false;
            }
            usedAt[id] = Now;
            return true;
        }
    }

    [HarmonyPatch(typeof(PlayerControl), nameof(PlayerControl.CheckVanish))]
    private static class VanishPatch
    {
        [HarmonyPriority(Priority.First)]
        public static bool Prefix(PlayerControl __instance)
        {
            if (!Active || !__instance) return true;
            byte id = __instance.PlayerId;
            if (!CanUse(id))
            {
                Logger.Info($"{__instance.Data?.PlayerName}: 待ち時間の間の透明化を取り消します", nameof(VanillaHnsAbilities));
                var phantom = __instance;
                cancelling.Add(id);
                int serial = cancelSerial[id] = cancelSerial.GetValueOrDefault(id) + 1;
                if (phantom.AmOwner) phantom.HandleServerVanish();
                else SendToSelf(phantom, RpcCalls.StartVanish, null);
                _ = new LateTask(() =>
                {
                    if (cancelSerial.GetValueOrDefault(id) != serial) return;
                    if (!cancelling.Remove(id) || !phantom || phantom.Data == null || phantom.Data.Disconnected || !Active) return;
                    Logger.Info($"{phantom.Data.PlayerName}: 取り消しの後の「現れる」が来ないので、本人にだけ返します", nameof(VanillaHnsAbilities));
                    AppearToSelf(phantom, true);
                }, CancelFallbackSeconds, "VanillaHnsAbilities.CancelVanish");
                return false;
            }
            usedAt[id] = Now;
            return true;
        }
    }

    [HarmonyPatch(typeof(PlayerControl), nameof(PlayerControl.CheckAppear))]
    private static class AppearPatch
    {
        [HarmonyPriority(Priority.First)]
        public static bool Prefix(PlayerControl __instance)
        {
            if (!Active || hostCall || !__instance) return true;
            byte id = __instance.PlayerId;
            if (cancelling.Remove(id))
            {
                AppearToSelf(__instance, true);
                return false;
            }
            if (!usedAt.ContainsKey(id))
            {
                if (__instance.AmOwner) return true;
                if (lastStrayAppearAt.TryGetValue(id, out var last) && Now - last < 1f) return false;
                lastStrayAppearAt[id] = Now;
                Logger.Info($"{__instance.Data?.PlayerName}: 消えていない人の「現れる」を本人にだけ返します", nameof(VanillaHnsAbilities));
                AppearToSelf(__instance, true);
                return false;
            }
            if (Hold(id, pendingAppear)) return false;
            Finished(id);
            return true;
        }
    }

    [HarmonyPatch(typeof(PlayerControl), nameof(PlayerControl.CheckProtect))]
    private static class ProtectPatch
    {
        [HarmonyPriority(Priority.First)]
        public static bool Prefix(PlayerControl __instance, [HarmonyArgument(0)] PlayerControl target)
        {
            if (!Active || !__instance) return true;
            if (!target || target.Data == null || target.Data.IsDead || target.Data.Role == null || target.Data.Role.IsImpostor) return false;
            byte id = __instance.PlayerId;
            if (guardReadyAt.TryGetValue(id, out var r) && Now < r) return false;
            guardReadyAt[id] = Now + Options.VanillaHnsGuardCooldown.GetInt();
            protectedUntil[target.PlayerId] = Now + Options.VanillaHnsGuardDuration.GetInt();
            Logger.Info($"{__instance.Data?.PlayerName} が {target.Data.PlayerName} を守りました", nameof(VanillaHnsAbilities));
            return true;
        }
    }

    [HarmonyPatch(typeof(PlayerControl), nameof(PlayerControl.CheckMurder))]
    private static class MurderPatch
    {
        [HarmonyPriority(Priority.First)]
        public static bool Prefix(PlayerControl __instance, [HarmonyArgument(0)] PlayerControl target)
        {
            if (!Active || !__instance || !target || __instance == target) return true;
            if (!protectedUntil.TryGetValue(target.PlayerId, out var until) || Now >= until) return true;
            if (__instance.Data == null || __instance.Data.IsDead || __instance.Data.Role == null || !__instance.Data.Role.IsImpostor) return true;
            if (target.Data == null || target.Data.IsDead) return true;
            if (__instance.Data.Role.Role == RoleTypes.Phantom && usedAt.ContainsKey(__instance.PlayerId)) return true;
            if (lastBlockedAt.TryGetValue(__instance.PlayerId, out var last) && Now - last < BlockedNoticeInterval) return false;
            lastBlockedAt[__instance.PlayerId] = Now;
            __instance.RpcFailedMurderPlayer(target);
            Logger.Info($"{__instance.Data?.PlayerName} のキルを {target.Data?.PlayerName} の護衛が防ぎました", nameof(VanillaHnsAbilities));
            return false;
        }
    }

    [HarmonyPatch(typeof(PlayerControl), nameof(PlayerControl.FixedUpdate))]
    private static class TickPatch
    {
        public static void Postfix(PlayerControl __instance)
        {
            if (__instance == PlayerControl.LocalPlayer && Active) WatchOwnFading(__instance);
            if (__instance != PlayerControl.LocalPlayer || (pendingRevert.Count == 0 && pendingAppear.Count == 0 && !usedAt.ContainsKey(__instance.PlayerId)) || !Active) return;
            try
            {
                var role = __instance.Data?.Role?.Role;
                if (usedAt.ContainsKey(__instance.PlayerId))
                {
                    if (role == RoleTypes.Phantom) pendingAppear.Add(__instance.PlayerId);
                    else if (role == RoleTypes.Shapeshifter) pendingRevert.Add(__instance.PlayerId);
                }
                Release(pendingRevert, pc => pc.CheckShapeshift(pc, true));
                Release(pendingAppear, pc => pc.CheckAppear(true));
            }
            catch (Exception ex) { Logger.Exception(ex, nameof(VanillaHnsAbilities)); }
        }
    }

    private static float fadingStuckSince = -1f;
    private const float FadingStuckSeconds = 2f;
    private static void WatchOwnFading(PlayerControl me)
    {
        try
        {
            var phantom = me.Data?.Role?.TryCast<PhantomRole>();
            if (phantom == null || !phantom.fading || phantom.isInvisible || usedAt.ContainsKey(me.PlayerId)
                || cancelling.Contains(me.PlayerId))
            {
                fadingStuckSince = -1f;
                return;
            }
            if (fadingStuckSince < 0f) { fadingStuckSince = Now; return; }
            if (Now - fadingStuckSince < FadingStuckSeconds) return;
            fadingStuckSince = -1f;
            var anims = new System.Text.StringBuilder();
            if (me.currentRoleAnimations != null)
                foreach (var a in me.currentRoleAnimations) if (a) anims.Append(a.effectType).Append(' ');
            Logger.Warn($"{me.Data.PlayerName}: 姿を出し終えたのに fading が残っていたので下ろします (serverApproved={phantom.serverApproved} invisibleAlpha={me.invisibilityAlpha:0.00} 動き=[{anims.ToString().Trim()}])", nameof(VanillaHnsAbilities));
            phantom.SetFading(false);
            me.SetInvisibility(false);
        }
        catch (Exception ex) { Logger.Exception(ex, nameof(VanillaHnsAbilities)); fadingStuckSince = -1f; }
    }

    private static void AppearToSelf(PlayerControl pc, bool animate)
    {
        if (pc.AmOwner) pc.HandleServerAppear(animate);
        else SendToSelf(pc, RpcCalls.StartAppear, animate);
    }

    private static void SendToSelf(PlayerControl pc, RpcCalls call, bool? arg)
    {
        if (pc.LacksClient(call.ToString())) return;
        var writer = AmongUsClient.Instance.StartRpcImmediately(pc.NetId, (byte)call, Hazel.SendOption.Reliable, pc.OwnerId);
        if (arg is bool b) writer.Write(b);
        AmongUsClient.Instance.FinishRpcImmediately(writer);
    }

    private static void Release(HashSet<byte> pending, Action<PlayerControl> pass)
    {
        if (pending.Count == 0) return;
        foreach (var id in new List<byte>(pending))
        {
            if (usedAt.TryGetValue(id, out var t) && Now - t < Duration) continue;
            pending.Remove(id);
            Finished(id);
            var pc = Players.ById(id);
            if (pc == null || pc.Data == null || pc.Data.Disconnected) continue;
            Logger.Info($"{pc.Data.PlayerName}: 長さが過ぎたので戻します", nameof(VanillaHnsAbilities));
            hostCall = true;
            try { pass(pc); }
            finally { hostCall = false; }
        }
    }
}
