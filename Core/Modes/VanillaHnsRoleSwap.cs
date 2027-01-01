using System;
using System.Collections.Generic;
using System.Linq;
using AmongUs.GameOptions;
using HarmonyLib;
using Hazel;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using TownOfHostL.Modules;
using TownOfHostL.Roles.Core;
using UnityEngine;

namespace TownOfHostL.Core.Modes;

[PatchBundle(PatchBundles.VanillaHideAndSeek)]
public static class VanillaHnsRoleSwap
{
    private static int ChunkBytes = 800;
    private static int AtomicBytes = 1000;
    private const float RestoreDelay = 1f;

    private static readonly Dictionary<(byte Viewer, byte Target), RoleTypes> shown = new();
    private static readonly HashSet<byte> disguised = new();
    private static bool starting;
    private static bool writing;
    private static bool revealed;
    private static bool exposed;

    public static bool Active { get; private set; }

    internal static float IntroDataDelay => starting ? 0.2f : 0f;

    internal static void Begin()
    {
        shown.Clear();
        disguised.Clear();
        starting = revealed = exposed = false;
        heldTasks.Clear();
        Active = VanillaHnsCatch.Enabled || VanillaHnsRise.Enabled || Options.VanillaHnsAllowRevive.GetBool() || CustomRoles.HASMimic.IsEnable();
    }

    private static bool Here(PlayerControl pc) => pc && pc.Data != null && !pc.Data.Disconnected && pc.Data.Role != null;

    public static bool IsSeeker(PlayerControl pc) => Here(pc) && pc.Data.Role.IsImpostor;
    public static bool IsLivingHider(PlayerControl pc) => Here(pc) && !pc.Data.IsDead && !pc.Data.Role.IsImpostor;

    private static RoleTypes Desired(PlayerControl viewer, PlayerControl target)
    {
        var role = target.Data.RoleType;
        if (viewer == target || revealed) return role;
        if (!exposed)
        {
            bool hidden = VanillaHnsHiddenSeeker.Enabled && !viewer.Data.Role.IsImpostor;
            if (hidden && target.Data.Role.IsImpostor) role = RoleTypes.Engineer;
            else if (!hidden && disguised.Contains(target.PlayerId)) return RoleTypes.Impostor;
        }
        if (role == RoleTypes.Engineer && VanillaHnsSeekerButton.HasAbility(viewer.Data.RoleType)) return RoleTypes.Crewmate;
        return role;
    }

    internal static void SendStart()
    {
        if (!Active) return;
        var targets = PlayerControl.AllPlayerControls.ToArray().Where(Here).ToList();
        if (VanillaHnsHiddenSeeker.Enabled || VanillaHnsRules.SeekerHasAbility)
        {
            foreach (var viewer in targets)
                if (!viewer.AmOwner) TrySendStart(viewer, targets);
        }
        else TrySendStart(null, targets);

        if (!starting) return;
        _ = new LateTask(() =>
        {
            if (!starting) return;
            starting = false;
            SendData(targets);
            if (AmongUsClient.Instance.IsGameStarted) Resume(targets);
        }, RestoreDelay, "VanillaHnsRoleSwap.Restore", outlivesSession: true);
    }

    /// 会議の間だけ、伏せた鬼と鬼に化けた人を、全員の画面で本当の役職にする。
    /// 本編のクライアントは追放の画面の終わりに手元の鬼と隠れる側を数え、どちらかが 0 人だと決着と見て、カメラと操作を戻さない。
    internal static void Expose(bool on)
    {
        if (exposed == on) return;
        exposed = on;
        Sync(Players.All.Where(pc => Here(pc) && !pc.Data.IsDead).ToArray());
    }

    /// 全員の Data を切断扱いにした瞬間に生きている人の役職が届くと、本編のクライアントはイントロを始める。
    /// only を渡すと、その人の画面だけでやり直す。
    internal static void ReplayIntro(PlayerControl only = null)
    {
        var all = PlayerControl.AllPlayerControls.ToArray().Where(pc => pc && pc.Data != null).ToList();
        bool perViewer = VanillaHnsHiddenSeeker.Enabled || VanillaHnsRules.SeekerHasAbility;
        foreach (var viewer in only ? new[] { only } : perViewer ? all.Where(pc => Here(pc) && !pc.AmOwner) : new PlayerControl[] { null })
        {
            var target = all.Where(pc => Here(pc) && !pc.Data.IsDead).OrderBy(pc => pc == viewer).ThenBy(pc => !pc.Data.Role.IsImpostor).First();
            var msg = Open(viewer);
            void Send(NetworkedPlayerInfo data, bool disconnected)
            {
                if (msg.Length > ChunkBytes) { Close(msg); msg = Open(viewer); }
                WriteData(msg, data, disconnected);
            }
            foreach (var pc in all) Send(pc.Data, true);
            var role = viewer ? Desired(viewer, target) : target.Data.RoleType;
            WriteRole(msg, target, role);
            foreach (var v in viewer ? new() { viewer } : Players.All.Where(v => Here(v) && !v.AmOwner).ToList()) Remember(v, target, role);
            foreach (var pc in all) Send(pc.Data, false);
            Close(msg);
        }
        foreach (var pc in all) VanillaHnsNames.Forget(pc);
    }

    private static void Resume(List<PlayerControl> targets)
    {
        foreach (var (data, tasks) in heldTasks)
            if (data && !data.Disconnected) data.RpcSetTasks(tasks);
        heldTasks.Clear();
        if (!ShipStatus.Instance || ShipStatus.Instance.TryCast<AirshipStatus>() != null) return;
        foreach (var t in targets)
        {
            if (!Here(t)) continue;
            ShipStatus.Instance.SpawnPlayer(t, GameData.Instance.PlayerCount, true);
            ExtendedPlayerControl.SendSnapTo(t.NetTransform, t.transform.position);
            Modules.Net.SnapToBudget.Record();
        }
    }

    private static readonly List<(NetworkedPlayerInfo Data, Il2CppStructArray<byte> Tasks)> heldTasks = new();

    [HarmonyPatch(typeof(NetworkedPlayerInfo), nameof(NetworkedPlayerInfo.RpcSetTasks))]
    private static class SetTasksPatch
    {
        public static bool Prefix(NetworkedPlayerInfo __instance, [HarmonyArgument(0)] Il2CppStructArray<byte> taskTypeIds)
        {
            if (!starting) return true;
            heldTasks.Add((__instance, taskTypeIds));
            return false;
        }
    }

    private static void TrySendStart(PlayerControl viewer, List<PlayerControl> targets)
    {
        try { SendStart(viewer, targets); }
        catch (Exception ex) { Logger.Exception(ex, nameof(VanillaHnsRoleSwap)); }
    }

    private static void SendStart(PlayerControl viewer, List<PlayerControl> targets)
    {
        var all = Open(viewer);
        foreach (var t in targets) WriteStart(all, viewer, t);
        foreach (var t in targets) WriteData(all, t.Data, false);
        int length = all.Length;
        bool split = length > AtomicBytes;
        if (!split) Close(all);
        else
        {
            all.Recycle();
            starting = true;
            var msg = Open(viewer);
            foreach (var t in targets)
            {
                if (msg.Length > ChunkBytes) { Close(msg); msg = Open(viewer); }
                WriteStart(msg, viewer, t);
            }
            Close(msg);
        }
        Logger.Info($"配役を上書き可で送りました ({targets.Count} 人・{length} バイト・{(split ? "分割" : "1 つ")})", nameof(VanillaHnsRoleSwap));
    }

    private static void WriteStart(MessageWriter msg, PlayerControl viewer, PlayerControl target)
    {
        var role = viewer ? Desired(viewer, target) : target.Data.RoleType;
        WriteData(msg, target.Data, true);
        WriteRole(msg, target, role);
        if (viewer) Remember(viewer, target, role);
        else
            foreach (var v in Players.All)
                if (Here(v) && !v.AmOwner) Remember(v, target, role);
    }

    private static MessageWriter Open(PlayerControl viewer)
    {
        var msg = MessageWriter.Get(SendOption.Reliable);
        msg.StartMessage(viewer ? (byte)6 : (byte)5);
        msg.Write(AmongUsClient.Instance.GameId);
        if (viewer) msg.WritePacked(viewer.OwnerId);
        return msg;
    }

    private static void Close(MessageWriter msg)
    {
        msg.EndMessage();
        AmongUsClient.Instance.SendOrDisconnect(msg);
        msg.Recycle();
    }

    private static void WriteData(MessageWriter msg, NetworkedPlayerInfo data, bool disconnected)
    {
        bool was = data.Disconnected;
        writing = true;
        data.Disconnected = disconnected || was;
        try
        {
            msg.StartMessage(1);
            msg.WritePacked(data.NetId);
            data.Serialize(msg, false);
            msg.EndMessage();
        }
        finally
        {
            data.Disconnected = was;
            writing = false;
        }
    }

    private static void WriteRole(MessageWriter msg, PlayerControl target, RoleTypes role)
    {
        msg.StartMessage(2);
        msg.WritePacked(target.NetId);
        msg.Write((byte)RpcCalls.SetRole); // 画面の表は Remember で覚える
        msg.Write((ushort)role);
        msg.Write(true);
        msg.EndMessage();
    }

    private static void Remember(PlayerControl viewer, PlayerControl target, RoleTypes role)
    {
        shown[(viewer.PlayerId, target.PlayerId)] = role;
        RoleView.Note(viewer, target, role, transient: true);
    }

    private static void SendData(List<PlayerControl> targets)
    {
        MessageWriter msg = null;
        foreach (var t in targets)
        {
            if (!t || t.Data == null) continue;
            msg ??= Open(null);
            WriteData(msg, t.Data, false);
            if (msg.Length > ChunkBytes) { Close(msg); msg = null; }
        }
        if (msg != null) Close(msg);
    }

    public static void Turn(PlayerControl pc, RoleTypes role)
    {
        if (!Active || !Here(pc)) return;
        disguised.Remove(pc.PlayerId);
        SetLocal(pc, role);
        VanillaHnsMatch.ReadRole(pc);
        Sync(Players.All.Where(other => other == pc || (Here(other) && !other.Data.IsDead)).ToArray());
        VanillaHnsHiddenSeeker.OnTurned(pc);
        Logger.Info($"{pc.Data.PlayerName} → {role}", nameof(VanillaHnsRoleSwap));
    }

    private static void SetLocal(PlayerControl pc, RoleTypes role)
    {
        bool was = pc.roleAssigned;
        pc.roleAssigned = false;
        try { pc.StartCoroutine(pc.CoSetRole(role, true)); }
        finally { pc.roleAssigned = was; }
    }

    public static void Disguise(PlayerControl pc, bool on)
    {
        if (!Active || !Here(pc)) return;
        if (on ? !disguised.Add(pc.PlayerId) : !disguised.Remove(pc.PlayerId)) return;
        Sync(pc);
        if (pc.AmOwner || !pc.MyPhysics || pc.Data.IsDead || !GameManager.Instance) return;
        bool mask = on && (!VanillaHnsHiddenSeeker.Enabled || IsSeeker(PlayerControl.LocalPlayer));
        SetHostBody(pc, mask);
    }

    private static void SetHostBody(PlayerControl pc, bool mask)
        => pc.MyPhysics.SetBodyType(mask ? PlayerBodyTypes.Seeker : GameManager.Instance.GetBodyType(pc));

    public static bool IsDisguised(byte id) => disguised.Contains(id);

    private static void Sync(params PlayerControl[] targets)
    {
        var viewers = Players.All.Where(v => Here(v) && !v.AmOwner).ToList();
        var perViewer = new Dictionary<PlayerControl, List<(PlayerControl Target, RoleTypes Role)>>();
        MessageWriter all = null;
        foreach (var target in targets)
        {
            var send = viewers.Select(v => (Viewer: v, Role: Desired(v, target)))
                .Where(x => !shown.TryGetValue((x.Viewer.PlayerId, target.PlayerId), out var now) || now != x.Role).ToList();
            if (send.Count == 0) continue;
            if (send.Count == viewers.Count && send.All(x => x.Role == send[0].Role))
            {
                all ??= Open(null);
                WriteRole(all, target, send[0].Role);
            }
            else
                foreach (var (viewer, role) in send)
                {
                    if (!perViewer.TryGetValue(viewer, out var list)) perViewer[viewer] = list = new();
                    list.Add((target, role));
                }
            foreach (var (viewer, role) in send) Remember(viewer, target, role);
        }
        if (all != null) Close(all);
        foreach (var (viewer, list) in perViewer)
        {
            var msg = Open(viewer);
            foreach (var (target, role) in list) WriteRole(msg, target, role);
            Close(msg);
        }
    }

    public static void Rise(PlayerControl pc, RoleTypes role, Vector2 position)
    {
        if (!Active || !Here(pc) || !pc.Data.IsDead) return;
        pc.Data.IsDead = false;
        pc.Revive();
        Turn(pc, role);
        var msg = Open(null);
        WriteData(msg, pc.Data, false);
        Close(msg);
        VanillaHnsNames.Forget(pc);
        ExtendedPlayerControl.SendSnapTo(pc.NetTransform, position);
        Modules.Net.SnapToBudget.Record();
    }

    [HarmonyPatch(typeof(PlayerControl), nameof(PlayerControl.RpcSetRole))]
    private static class RpcSetRolePatch
    {
        [HarmonyPriority(Priority.Last)]
        public static bool Prefix(PlayerControl __instance, [HarmonyArgument(0)] RoleTypes roleType, bool __runOriginal)
        {
            if (!__runOriginal || !Active || !AmongUsClient.Instance || !AmongUsClient.Instance.AmHost) return true;
            if (!VanillaHnsMeeting.Active && (GameOptionsManager.Instance == null || GameOptionsManager.Instance.currentGameMode != GameModes.HideNSeek)) return true;
            if (VanillaHnsRules.Assigning)
            {
                __instance.StartCoroutine(__instance.CoSetRole(roleType, false));
                return false;
            }
            if (!RoleManager.IsGhostRole(roleType)) return true;
            bool masked = disguised.Remove(__instance.PlayerId);
            __instance.StartCoroutine(__instance.CoSetRole(roleType, true));
            if (masked && !__instance.AmOwner && __instance.MyPhysics && GameManager.Instance) SetHostBody(__instance, false);
            var msg = Open(null);
            WriteRole(msg, __instance, roleType);
            Close(msg);
            foreach (var v in Players.All)
                if (Here(v) && !v.AmOwner) Remember(v, __instance, roleType);
            return false;
        }
    }

    [HarmonyPatch(typeof(NetworkedPlayerInfo), nameof(NetworkedPlayerInfo.Serialize))]
    private static class SerializePatch
    {
        public static void Prefix(NetworkedPlayerInfo __instance, out (bool Changed, bool Was) __state)
        {
            __state = (starting && !writing, __instance.Disconnected);
            if (__state.Changed) __instance.Disconnected = true;
        }
        public static void Finalizer(NetworkedPlayerInfo __instance, (bool Changed, bool Was) __state)
        {
            if (__state.Changed) __instance.Disconnected = __state.Was;
        }
    }

    [HarmonyPatch(typeof(GameManager), nameof(GameManager.RpcEndGame))]
    private static class EndPatch
    {
        public static void Prefix()
        {
            try
            {
                if (!Active || revealed || !AmongUsClient.Instance.AmHost) return;
                revealed = true;
                disguised.Clear();
                Sync(Players.All.Where(pc => Here(pc) && !pc.Data.IsDead).ToArray());
            }
            catch (Exception ex) { Logger.Exception(ex, nameof(VanillaHnsRoleSwap)); }
        }
    }

    [HarmonyPatch(typeof(LobbyBehaviour), nameof(LobbyBehaviour.Start))]
    private static class LobbyPatch
    {
        public static void Postfix()
        {
            Active = false;
            starting = false;
            heldTasks.Clear();
            shown.Clear();
            disguised.Clear();
        }
    }
}
