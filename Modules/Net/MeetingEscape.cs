using System;
using System.Collections.Generic;
using HarmonyLib;
using Hazel;
using InnerNet;
using TownOfHostL.Attributes;
using AmongUs.GameOptions;
using TownOfHostL.Roles.Core;
using UnityEngine;

namespace TownOfHostL.Modules.Net;

///  - 通報の暗転 (視界 0) を本人だけ解く。演出が終わってから送る
public static class MeetingEscape
{
    private const float CutsceneSeconds = 11f;

    private sealed class Escaper
    {
        public Vector2 LastPos;
        public ushort LastSeq;
        public bool HasPos;
        public List<PlayerControl> Dummies = new();
    }

    private static readonly Dictionary<byte, Escaper> escapers = new();
    private static int escapeSerial = -1;

    [GameModuleInitializer]
    public static void Init()
    {
        escapers.Clear();
        escapeSerial = -1;
    }

    public static bool HasEscaped(byte playerId) => escapeSerial == MeetingStates.Serial && escapers.ContainsKey(playerId);

    public static bool CanEscape(PlayerControl pc)
        => AmongUsClient.Instance.AmHost && MeetingHud.Instance && pc && !pc.AmOwner && pc.Data != null && !pc.Data.Disconnected
           && !TownOfHostL.Core.CustomNetObject.Is(pc) && pc.GetClientId() >= 0 && !escapers.ContainsKey(pc.PlayerId);

    public static bool Escape(PlayerControl pc)
    {
        if (escapeSerial != MeetingStates.Serial)
        {
            escapers.Clear();
            escapeSerial = MeetingStates.Serial;
        }
        if (!CanEscape(pc)) return false;
        var escaper = new Escaper();
        if (!PrepareView(pc, escaper.Dummies)) return false;
        var meeting = MeetingHud.Instance;
        int clientId = pc.GetClientId();
        var client = AmongUsClient.Instance;
        escapers[pc.PlayerId] = escaper;
        ChatShield.ReleaseForEscape(pc);
        FirstMeetingChatBlock.ReleaseForEscape(pc);
        var w = client.StartRpcImmediately(meeting.NetId, (byte)RpcCalls.CloseMeeting, SendOption.Reliable, clientId);
        client.FinishRpcImmediately(w);
        Logger.Info($"{pc.GetNameWithRole()} を会議から抜けさせる", nameof(MeetingEscape));

        byte id = pc.PlayerId;
        SoloExile.Begin(pc, escaper.Dummies, new(), inMeeting: true);
        _ = new LateTask(() =>
        {
            SoloExile.End(id);
            if (!escapers.ContainsKey(id) || !GameStates.IsMeeting) return;
            var p = Utils.GetPlayerById(id);
            if (p == null || !p.IsAlive()) return;
            PlayerState.GetByPlayerId(id).IsBlackOut = false;
            p.MarkDirtySettings();
        }, CutsceneSeconds, "MeetingEscape.Vision");
        return true;
    }

    /// 会議の終わりなら暗転対策が身代わりを配るが、抜ける時は本人だけが先に演出を終えるので、本人の画面の頭数をここでそろえる。
    internal static bool PrepareView(PlayerControl pc, List<PlayerControl> dummies, int extraCrew = 0)
    {
        var alive = new List<PlayerControl>();
        foreach (var t in Main.AllAlivePlayerControls)
            if (t != null && t.Data != null && !t.Data.Disconnected && !TempGhost.IsGhost(t)) alive.Add(t);
        var killers = alive.FindAll(t => RoleView.IsKillerRole(RoleView.Screen(t, pc)));
        int crew = alive.Count - killers.Count + extraCrew;

        var plan = new List<(PlayerControl target, RoleTypes role)>();
        if (killers.Count == 0)
        {
            // 本当のインポスター陣営の人を優先して身代わりにする (会議の終わりの暗転対策と同じ選び方)
            var dummy = alive.Find(t => t.PlayerId != pc.PlayerId && t.Is(CustomRoleTypes.Impostor))
                        ?? alive.Find(t => t.PlayerId != pc.PlayerId);
            if (dummy == null) return false;
            plan.Add((dummy, RoleTypes.Impostor));
            killers.Add(dummy);
            crew--;
        }
        foreach (var k in killers.ToArray())
        {
            if (killers.Count < crew) break;
            if (k.PlayerId == pc.PlayerId || killers.Count <= 1) continue;
            plan.Add((k, RoleTypes.Crewmate));
            killers.Remove(k);
            crew++;
        }
        if (killers.Count == 0 || killers.Count >= crew) return false;
        if (plan.Count == 0) return true;

        var sender = CustomRpcSender.Create("MeetingEscape.View", SendOption.Reliable);
        sender.StartMessage(pc.GetClientId());
        foreach (var (target, role) in plan)
        {
            sender.WriteSetRole(target, pc, role, transient: true);
            if (!dummies.Contains(target)) dummies.Add(target);
        }
        sender.EndMessage();
        sender.SendMessage();
        return true;
    }

    [HarmonyPatch(typeof(MeetingHud), nameof(MeetingHud.Update))]
    [TownOfHostL.Core.Modes.PatchBundle(TownOfHostL.Core.Modes.PatchBundles.Standard)]
    private static class TrackPatch
    {
        public static void Postfix()
        {
            if (escapers.Count == 0 || !AmongUsClient.Instance.AmHost) return;
            foreach (var (id, e) in escapers)
            {
                var pc = Utils.GetPlayerById(id);
                if (pc == null || pc.NetTransform == null) continue;
                e.LastPos = pc.transform.position;
                e.LastSeq = pc.NetTransform.lastSequenceId;
                e.HasPos = true;
            }
        }
    }

    private const float AfterExileDelay = 1.5f;

    /// <summary>追放の演出の終わり (ホストの会議明けの配置の後) に呼ぶ。exiled は暗転対策で伏せる前の本当の追放者</summary>
    public static void AfterExile(NetworkedPlayerInfo exiled)
    {
        if (!AmongUsClient.Instance.AmHost) return;
        if (escapers.Count == 0) return;
        var list = new List<(byte id, Escaper e)>();
        foreach (var (id, e) in escapers) list.Add((id, e));
        escapers.Clear();
        // 暗転対策で追放者を伏せた会議では、追放の締めで追放者の死を全員へ送り直すので、ここでは送らない
        if (AntiBlackout.OverrideExiledPlayer) exiled = null;

        // 追放の死の書き換え (暗転対策の身代わり) を戻した後に送る
        _ = new LateTask(() => AntiBlackout.RunAfterRevert(() =>
        {
            foreach (var (id, e) in list)
            {
                try { Fix(id, e, exiled); }
                catch (Exception ex) { Logger.Exception(ex, nameof(MeetingEscape)); }
            }
        }), AfterExileDelay, "MeetingEscape.AfterExile");
    }

    private static void Fix(byte id, Escaper e, NetworkedPlayerInfo exiled)
    {
        var pc = Utils.GetPlayerById(id);
        if (pc == null || pc.Data == null || pc.Data.Disconnected || GameEndChecker.BlocksRoleSend) return;
        int clientId = pc.GetClientId();
        if (clientId < 0) return;
        var client = AmongUsClient.Instance;

        var exiledPc = exiled != null ? exiled.Object : null;
        if (exiledPc != null)
        {
            var w = client.StartRpcImmediately(exiledPc.NetId, (byte)RpcCalls.Exiled, SendOption.Reliable, clientId);
            client.FinishRpcImmediately(w);
        }

        foreach (var t in e.Dummies)
        {
            if (t == null || t.Data == null || t.Data.Disconnected || !t.IsAlive()) continue;
            RoleView.SendIfChanged(t, pc, RoleView.Living(t, pc));
        }

        bool snap = e.HasPos && pc.IsAlive() && pc.NetTransform != null && pc.NetTransform.lastSequenceId == e.LastSeq;
        if (snap) ExtendedPlayerControl.SendSnapTo(pc.NetTransform, e.LastPos);
        Logger.Info($"{pc.GetNameWithRole()} の会議明けを合わせる (追放: {exiledPc?.GetNameWithRole() ?? "なし"}・位置の戻し: {snap})", nameof(MeetingEscape));
    }
}
