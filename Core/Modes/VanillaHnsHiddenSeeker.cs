using System;
using System.Collections.Generic;
using System.Linq;
using AmongUs.GameOptions;
using HarmonyLib;

namespace TownOfHostL.Core.Modes;

[PatchBundle(PatchBundles.VanillaHideAndSeek)]
public static class VanillaHnsHiddenSeeker
{
    private static readonly List<byte> seekers = new();
    private static readonly List<(PlayerControl seeker, RoleTypes role, bool canOverride)> pending = new();

    public static bool Enabled => Options.VanillaHnsHiddenSeeker.GetBool();

    public static IEnumerable<string> SeekerNames
        => seekers.Select(id => Players.ById(id)?.Data?.PlayerName).Where(n => n != null);

    internal static void OnTurned(PlayerControl pc)
    {
        if (!Enabled) return;
        if (!pc.Data.Role.IsImpostor) seekers.Remove(pc.PlayerId);
        else if (!seekers.Contains(pc.PlayerId)) seekers.Add(pc.PlayerId);
    }

    public static void Reset()
    {
        seekers.Clear();
        pending.Clear();
        ventOf.Clear();
        sentSid.Clear();
    }

    public static void Flush()
    {
        try
        {
            foreach (var (seeker, role, canOverride) in pending)
            {
                if (seeker == null || seeker.Data == null) continue;
                foreach (var pc in Players.All)
                {
                    if (pc == null || pc.Data == null || pc.Data.Disconnected) continue;
                    if (pc.AmOwner) continue;
                    var shown = seekers.Contains(pc.PlayerId) ? role : RoleTypes.Engineer;
                    int clientId = pc.GetClientId();
                    if (clientId < 0) continue;
                    var writer = AmongUsClient.Instance.StartRpcImmediately(seeker.NetId, (byte)RpcCalls.SetRole, Hazel.SendOption.Reliable, clientId);
                    writer.Write((ushort)shown);
                    writer.Write(canOverride);
                    AmongUsClient.Instance.FinishRpcImmediately(writer);
                    TownOfHostL.Modules.RoleView.Note(pc, seeker, shown, transient: true);
                }
                Logger.Info($"{seeker.Data.PlayerName}: 鬼 ({role}) を隠れる側にはエンジニアとして配った", nameof(VanillaHnsHiddenSeeker));
            }
        }
        catch (Exception ex) { Logger.Exception(ex, nameof(VanillaHnsHiddenSeeker)); }
        finally { pending.Clear(); }
    }

    [HarmonyPatch(typeof(PlayerControl), nameof(PlayerControl.RpcSetRole))]
    private static class RpcSetRolePatch
    {
        [HarmonyPriority(Priority.Low)]
        public static bool Prefix(PlayerControl __instance, [HarmonyArgument(0)] RoleTypes roleType, [HarmonyArgument(1)] bool canOverrideRole, bool __runOriginal)
        {
            if (!__runOriginal) return true;
            try
            {
                if (!VanillaHnsRules.Assigning || !Enabled || !RoleManager.IsImpostorRole(roleType)) return true;
                var seeker = __instance;
                if (VanillaHnsRoleSwap.Active)
                {
                    if (!seekers.Contains(seeker.PlayerId)) seekers.Add(seeker.PlayerId);
                    return true;
                }
                seeker.StartCoroutine(seeker.CoSetRole(roleType, canOverrideRole));
                if (!seekers.Contains(seeker.PlayerId)) seekers.Add(seeker.PlayerId);
                pending.Add((seeker, roleType, canOverrideRole));
                return false;
            }
            catch (Exception ex)
            {
                Logger.Exception(ex, nameof(VanillaHnsHiddenSeeker));
                return true;
            }
        }
    }

    [HarmonyPatch(typeof(PlayerControl), nameof(PlayerControl.CheckVanish))]
    private static class VanishPatch
    {
        public static void Postfix(PlayerControl __instance, bool __runOriginal)
        {
            if (__runOriginal) SendVent(__instance, RpcCalls.EnterVent);
        }
    }

    [HarmonyPatch(typeof(PlayerControl), nameof(PlayerControl.CheckAppear))]
    private static class AppearPatch
    {
        public static void Postfix(PlayerControl __instance, bool __runOriginal)
        {
            if (__runOriginal) SendVent(__instance, RpcCalls.ExitVent);
        }
    }

    private static readonly Dictionary<byte, int> ventOf = new();

    private static void SendVent(PlayerControl seeker, RpcCalls call)
    {
        try
        {
            if (!AmongUsClient.Instance || !AmongUsClient.Instance.AmHost || !seeker || !seekers.Contains(seeker.PlayerId)) return;
            int ventId;
            if (call == RpcCalls.EnterVent)
            {
                var vent = NearestVent(seeker.GetTruePosition());
                if (vent == null) return;
                ventId = vent.Id;
                ventOf[seeker.PlayerId] = ventId;
                SendSnap(seeker, (UnityEngine.Vector2)vent.transform.position - seeker.Collider.offset);
            }
            else if (!ventOf.Remove(seeker.PlayerId, out ventId)) return;
            foreach (var pc in Players.All)
            {
                if (pc == null || pc.Data == null || pc.Data.Disconnected || pc.AmOwner || seekers.Contains(pc.PlayerId)) continue;
                int clientId = pc.GetClientId();
                if (clientId < 0) continue;
                var writer = AmongUsClient.Instance.StartRpcImmediately(seeker.MyPhysics.NetId, (byte)call, Hazel.SendOption.Reliable, clientId);
                writer.WritePacked(ventId);
                AmongUsClient.Instance.FinishRpcImmediately(writer);
            }
            if (call == RpcCalls.ExitVent)
            {
                var target = seeker;
                _ = new LateTask(() =>
                {
                    if (target && target.Data != null && !target.Data.Disconnected) SendSnap(target, (UnityEngine.Vector2)target.transform.position);
                }, 0.25f, "VanillaHnsHiddenSeeker.SnapBack");
            }
            Logger.Info($"{seeker.Data?.PlayerName}: 隠れる側へ {call} (ベント {ventId})", nameof(VanillaHnsHiddenSeeker));
        }
        catch (Exception ex) { Logger.Exception(ex, nameof(VanillaHnsHiddenSeeker)); }
    }

    private static readonly Dictionary<byte, ushort> sentSid = new();

    private static void SendSnap(PlayerControl seeker, UnityEngine.Vector2 pos)
    {
        try
        {
            if (!AmongUsClient.Instance || !AmongUsClient.Instance.AmHost) return;
            var net = seeker.NetTransform;
            ushort sid = (ushort)(net.lastSequenceId + 3);
            if (sentSid.TryGetValue(seeker.PlayerId, out var prev) && NetHelpers.SidGreaterThan((ushort)(prev + 3), sid)) sid = (ushort)(prev + 3);
            sentSid[seeker.PlayerId] = sid;
            foreach (var pc in Players.All)
            {
                if (pc == null || pc.Data == null || pc.Data.Disconnected || pc.AmOwner || seekers.Contains(pc.PlayerId)) continue;
                int clientId = pc.GetClientId();
                if (clientId < 0) continue;
                var writer = AmongUsClient.Instance.StartRpcImmediately(net.NetId, (byte)RpcCalls.SnapTo, Hazel.SendOption.Reliable, clientId);
                NetHelpers.WriteVector2(pos, writer);
                writer.Write(sid);
                AmongUsClient.Instance.FinishRpcImmediately(writer);
            }
        }
        catch (Exception ex) { Logger.Exception(ex, nameof(VanillaHnsHiddenSeeker)); }
    }

    private static Vent NearestVent(UnityEngine.Vector2 pos)
    {
        Vent best = null;
        float bestDist = float.MaxValue;
        if (!ShipStatus.Instance) return null;
        foreach (var v in ShipStatus.Instance.AllVents)
        {
            if (v == null) continue;
            float d = UnityEngine.Vector2.Distance(pos, v.transform.position);
            if (d < bestDist) { bestDist = d; best = v; }
        }
        return best;
    }

    [HarmonyPatch(typeof(PlayerControl), nameof(PlayerControl.CheckMurder))]
    private static class MurderPatch
    {
        [HarmonyPriority(Priority.First)]
        public static bool Prefix(PlayerControl __instance, [HarmonyArgument(0)] PlayerControl target)
        {
            if (!AmongUsClient.Instance || !AmongUsClient.Instance.AmHost || !__instance || !target) return true;
            if (GameOptionsManager.Instance == null || GameOptionsManager.Instance.currentGameMode != GameModes.HideNSeek) return true;
            if (__instance.Data?.Role == null || target.Data?.Role == null) return true;
            if (!__instance.Data.Role.IsImpostor || !target.Data.Role.IsImpostor || __instance == target) return true;
            Logger.Info($"{__instance.Data.PlayerName} が鬼の {target.Data.PlayerName} を狙ったキルを断りました", nameof(VanillaHnsHiddenSeeker));
            __instance.RpcFailedMurderPlayer(target);
            return false;
        }
    }
}
