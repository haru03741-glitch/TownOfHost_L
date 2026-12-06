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

/// <summary>
/// 本編のかくれんぼで、試合中に鬼と隠れる側を入れ替える部品。誰を鬼にするかは使う側 (増え鬼・鬼ごっこ・百鬼夜行・鬼まね) が決める。
/// 本編の客は、上書き不可の SetRole を受けた人 (roleAssigned) への後の SetRole を捨てる。そこで開始の配役を上書き可で送り、印を立てさせない。
/// 客のイントロは「全員に役職が付いたか、切断しているか」で始まるので、配役に Disconnected=true の PlayerInfo を添え、後で戻す。
/// 上書き可の配役と Disconnected の往復でイントロを始めるのは、通常モード (StandardIntroHelper) と同じ型。
/// 客は SetRole のたびに同じ条件を見直すので、試合中に全員の印が立つとイントロがもう一度始まる。幽霊の役職も上書き可で送る。
/// </summary>
[PatchBundle(PatchBundles.VanillaHideAndSeek)]
public static class VanillaHnsRoleSwap
{
    // 1 つのパケットの長さ。公式鯖は 1 通 1200 バイト前後で切断する
    private static int ChunkBytes = 800;
    private static int AtomicBytes = 1000;
    // 配役が 1 パケットに収まらない時、全部のパケットが客に届いてから PlayerInfo を戻すまで
    private const float RestoreDelay = 1f;

    // (見る人, 対象) の画面に今ある役職
    private static readonly Dictionary<(byte Viewer, byte Target), RoleTypes> shown = new();
    private static readonly HashSet<byte> disguised = new();
    private static bool starting;
    private static bool writing;
    // 試合の終わりに、全員の画面へ本当の役職を見せた後
    private static bool revealed;

    /// <summary>この試合で役職を入れ替えられるか。</summary>
    public static bool Active { get; private set; }

    /// <summary>配役を分けて送った時に、名前を書き換えた PlayerInfo を送ってよくなるまでの遅れ。</summary>
    internal static float IntroDataDelay => starting ? 0.2f : 0f;

    /// <summary>役職を配る前に呼ぶ。</summary>
    internal static void Begin()
    {
        shown.Clear();
        disguised.Clear();
        starting = revealed = false;
        heldTasks.Clear();
        Active = VanillaHnsCatch.Enabled || VanillaHnsRise.Enabled || CustomRoles.HASMimic.IsEnable();
    }

    private static bool Here(PlayerControl pc) => pc && pc.Data != null && !pc.Data.Disconnected && pc.Data.Role != null;

    public static bool IsSeeker(PlayerControl pc) => Here(pc) && pc.Data.Role.IsImpostor;
    public static bool IsLivingHider(PlayerControl pc) => Here(pc) && !pc.Data.IsDead && !pc.Data.Role.IsImpostor;

    // 見る人の画面で、対象をどの役職に見せるか
    private static RoleTypes Desired(PlayerControl viewer, PlayerControl target)
    {
        var role = target.Data.RoleType;
        if (viewer == target || revealed) return role;
        bool hidden = VanillaHnsHiddenSeeker.Enabled && !viewer.Data.Role.IsImpostor;
        if (hidden && target.Data.Role.IsImpostor) role = RoleTypes.Engineer;
        else if (!hidden && disguised.Contains(target.PlayerId)) return RoleTypes.Impostor;
        // 他の人をエンジニアにすると、本編のかくれんぼでは見る人の能力のボタン (鬼の変身・透明化・幽霊の守り) の字と回数が書き換わる
        if (role == RoleTypes.Engineer && VanillaHnsSeekerButton.HasAbility(viewer.Data.RoleType)) return RoleTypes.Crewmate;
        return role;
    }

    // ---- 開始 ----

    /// <summary>配役の終わりに呼ぶ。役職をまとめて送り、客のイントロを始めさせる。</summary>
    internal static void SendStart()
    {
        if (!Active) return;
        var targets = PlayerControl.AllPlayerControls.ToArray().Where(Here).ToList();
        // 能力を持つ鬼には隠れる側をクルーとして見せるので、見る人ごとに送る
        if (VanillaHnsHiddenSeeker.Enabled || VanillaHnsRules.SeekerHasAbility)
        {
            foreach (var viewer in targets)
                if (!viewer.AmOwner) TrySendStart(viewer, targets);
        }
        else TrySendStart(null, targets);

        if (!starting) return;
        _ = new LateTask(() =>
        {
            // 試合がすぐ閉じても、Disconnected=true のまま送り続けない
            if (!starting) return;
            starting = false;
            SendData(targets);
            if (AmongUsClient.Instance.IsGameStarted) Resume(targets);
        }, RestoreDelay, "VanillaHnsRoleSwap.Restore", outlivesSession: true);
    }

    // 客は切断した人にタスクを配らず、湧く場所も切断していない人数で決める。戻した後でタスクを配り、湧く場所へ置き直す
    private static void Resume(List<PlayerControl> targets)
    {
        foreach (var (data, tasks) in heldTasks)
            if (data && !data.Disconnected) data.RpcSetTasks(tasks);
        heldTasks.Clear();
        // エアシップは湧く場所を本人が選ぶ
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
        // 収まるなら、戻しまで 1 つのパケットに入れる (途中の状態が客に残らない)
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
            // どのパケットにも「その人の PlayerInfo と役職」を対で入れる。どの順で届いても、最後に届いた物がイントロを始める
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

    // ---- 試合中 ----

    /// <summary>役職を替え、替わった画面にだけ送る。鬼が 0 人になる瞬間があると本編が試合を終えるので、交代では新しい鬼を先に呼ぶ。</summary>
    public static void Turn(PlayerControl pc, RoleTypes role)
    {
        if (!Active || !Here(pc)) return;
        disguised.Remove(pc.PlayerId);
        SetLocal(pc, role);
        // 陣営が替わった人の画面では、他の人の見え方も変わることがある (鬼を隠す・鬼まね)
        Sync(Players.All.Where(other => other == pc || (Here(other) && !other.Data.IsDead)).ToArray());
        VanillaHnsHiddenSeeker.OnTurned(pc);
        Logger.Info($"{pc.Data.PlayerName} → {role}", nameof(VanillaHnsRoleSwap));
    }

    private static void SetLocal(PlayerControl pc, RoleTypes role)
    {
        // ホストの手元では全員の印が立っているので、一瞬だけ下ろす。下ろしている間は全員が配役済みにならず、イントロはやり直されない
        bool was = pc.roleAssigned;
        pc.roleAssigned = false;
        try { pc.StartCoroutine(pc.CoSetRole(role, true)); }
        finally { pc.roleAssigned = was; }
    }

    /// <summary>隠れる側の人を、他の人の画面でだけ鬼に見せる (本人の画面は変わらない)。</summary>
    public static void Disguise(PlayerControl pc, bool on)
    {
        if (!Active || !Here(pc)) return;
        if (on ? !disguised.Add(pc.PlayerId) : !disguised.Remove(pc.PlayerId)) return;
        Sync(pc);
        // ホストの画面では役職を替えず、体だけ替える
        if (pc.AmOwner || !pc.MyPhysics || pc.Data.IsDead || !GameManager.Instance) return;
        bool mask = on && (!VanillaHnsHiddenSeeker.Enabled || IsSeeker(PlayerControl.LocalPlayer));
        SetHostBody(pc, mask);
    }

    private static void SetHostBody(PlayerControl pc, bool mask)
        => pc.MyPhysics.SetBodyType(mask ? PlayerBodyTypes.Seeker : GameManager.Instance.GetBodyType(pc));

    public static bool IsDisguised(byte id) => disguised.Contains(id);

    // 見え方が変わった画面にだけ送る。全員に同じ物を送る対象は 1 本にし、残りは見る人ごとに 1 つのパケットにまとめる
    // (同じ相手へ同じ RPC のパケットを何本も続けない)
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

    /// <summary>死んだ人を生き返らせて鬼にする。役職 → IsDead=false の PlayerInfo の順に届ける。</summary>
    public static void Rise(PlayerControl pc, RoleTypes role, Vector2 position)
    {
        if (!Active || !Here(pc) || !pc.Data.IsDead) return;
        pc.Data.IsDead = false;
        pc.Revive();
        Turn(pc, role);
        var msg = Open(null);
        WriteData(msg, pc.Data, false);
        Close(msg);
        ExtendedPlayerControl.SendSnapTo(pc.NetTransform, position);
        Modules.Net.SnapToBudget.Record();
    }

    [HarmonyPatch(typeof(PlayerControl), nameof(PlayerControl.RpcSetRole))]
    private static class RpcSetRolePatch
    {
        // 鬼の指名・役職の差し替え・鬼を隠す処理の後
        [HarmonyPriority(Priority.Last)]
        public static bool Prefix(PlayerControl __instance, [HarmonyArgument(0)] RoleTypes roleType, bool __runOriginal)
        {
            if (!__runOriginal || !Active || !AmongUsClient.Instance || !AmongUsClient.Instance.AmHost) return true;
            if (GameOptionsManager.Instance == null || GameOptionsManager.Instance.currentGameMode != GameModes.HideNSeek) return true;
            if (VanillaHnsRules.Assigning)
            {
                // ホストの手元は本編と同じく上書き不可で付ける (上書き可だとホストのイントロと時計が始まらない)。送るのは SendStart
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

    // 配役を分けて送った後、戻すまでの間に本編が送る PlayerInfo も Disconnected=true のままにする。
    // 先に false が届くと、遅れて届いた配役のパケットでイントロの条件が揃わず、客の画面が暗いまま止まる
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

    // 試合が終わる前に、変装を解き、隠した鬼も本当の役職で見せる (客の結果画面は手元の役職で勝者を並べる)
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
                // 幽霊の役職は死んだ時に全員へ届いている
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
