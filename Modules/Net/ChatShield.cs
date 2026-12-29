using System;
using System.Collections.Generic;
using HarmonyLib;
using Hazel;
using InnerNet;
using TownOfHostL.Core.Modes;
using UnityEngine;

namespace TownOfHostL.Modules.Net;

public static class ChatShield
{
    const string Tag = "ChatShield";
    enum Phase { None, Lobby, Meeting }
    static Phase phase;
    static bool starting;
    static bool writing;
    static readonly List<float> reapplyAt = new();
    static readonly HashSet<int> realSent = new();
    static float nextKeep;
    static readonly List<int> keepQueue = new();
    static float nextKeepStep;
    const int KeepPerStep = 2;
    static readonly HashSet<int> notYetHidden = new();
    static readonly HashSet<int> hidden = new();
    static readonly List<int> restoreQueue = new();
    static float nextRestoreStep, nextGhostCheck;
    const float KeepStepGap = 0.4f;
    static readonly HashSet<byte> leaked = new();
    static float leakAt = -1f;
    static void ClearLeaked() { leaked.Clear(); leakAt = -1f; }
    const int BusyBytes = 12 * 1024;
    static float meetingStartedAt = -1f;
    static bool votingDone;
    public const float MeetingDelay = 5f;
    const ushort NoRole = 200;
    static readonly List<int> showQueue = new();
    static float nextShowStep;
    const float ShowStepGap = 0.15f;
    const int ShowPacketBytes = 600;
    const int ShowTailBytes = 80;
    static readonly HashSet<(int seer, byte target)> cosmeticDirty = new();
    static readonly Dictionary<uint, float> settleAt = new();
    static readonly Dictionary<uint, float> firstSeen = new();
    const float SettleDelay = 2f;
    static readonly Dictionary<int, float> relayAt = new();
    const float SettleFallback = 15f;

    public static bool Active => phase != Phase.None;
    public static bool HidingInMeeting => phase == Phase.Meeting;

    public static bool Configured
    {
        get
        {
            if (GameStates.IsMeeting) return Options.HideMeetingCommands?.GetBool() == true;
            return GameStates.IsLobby && Options.ExperimentalMode?.GetBool() == true && Options.HideLobbyCommands?.GetBool() == true;
        }
    }

    static Phase Wanted()
    {
        if (!AmongUsClient.Instance || !AmongUsClient.Instance.AmHost || !PlayerControl.LocalPlayer || !GameData.Instance) return Phase.None;
        if (Options.ExperimentalMode?.GetBool() == true && Options.HideLobbyCommands?.GetBool() == true
            && AmongUsClient.Instance.GameState == InnerNetClient.GameStates.Joined
            && !VoiceChatTools.Enabled && GameStates.IsLobby && !starting && !HostLobbyExit.Pending && !GameStates.IsFreePlay) return Phase.Lobby;
        if (Options.HideMeetingCommands?.GetBool() == true
            && GameStates.IsMeeting && MeetingHud.Instance && !ExileController.Instance && !votingDone
            && !MeetingStates.FirstMeeting
            && !VoiceChatTools.Enabled
            && meetingStartedAt >= 0f && Time.realtimeSinceStartup - meetingStartedAt >= MeetingDelay
            && !AntiBlackout.IsCached && !AntiBlackout.IsRevertPending && !FirstMeetingChatBlock.HidingForVanilla) return Phase.Meeting;
        return Phase.None;
    }

    static void Tick()
    {
        if (showQueue.Count > 0) ShowStep(Time.realtimeSinceStartup);
        if (restoreQueue.Count > 0) RestoreStep(Time.realtimeSinceStartup);
        var want = Wanted();
        if (phase != Phase.None && want != phase) Restore("off");
        if (want == Phase.None) { reapplyAt.Clear(); keepQueue.Clear(); ClearLeaked(); return; }
        var now = Time.realtimeSinceStartup;
        if (want == Phase.Lobby) TrackSettle(now);
        if (phase == want && keepQueue.Count > 0) KeepStep(want, now);
        if (phase == want && want == Phase.Meeting) ReleaseGhosts(now);
        if (phase == want && leakAt >= 0f && now >= leakAt)
        {
            if (TownOfHostL.Modules.Net.NetTraffic.RecentSecondBytes > BusyBytes) leakAt = now + 0.5f;
            else
            {
                var resent = 0;
                foreach (var target in Main.AllPlayerControls)
                    if (IsClient(target) && !notYetHidden.Contains(target.GetClientId()) && ApplyTo(target, want, leaked)) resent++;
#if DEBUG
                Logger.Info($"コマンド隠し ({want}): 本物が届いた {string.Join(",", leaked)} の分を {resent} 人へ送り直した", Tag);
#endif
                leaked.Clear();
                leakAt = -1f;
            }
        }
        var due = phase == Phase.None || now >= nextKeep;
        for (var i = reapplyAt.Count - 1; i >= 0; i--)
            if (now >= reapplyAt[i]) { due = true; reapplyAt.RemoveAt(i); }
        if (!due) return;
        if (phase == want && TownOfHostL.Modules.Net.NetTraffic.RecentSecondBytes > BusyBytes)
        {
            nextKeep = now + 1f;
            return;
        }
        nextKeep = now + (want == Phase.Lobby ? 20f : 90f);
        if (phase != want)
        {
            keepQueue.Clear();
            ClearLeaked();
            if (want == Phase.Lobby) { Apply(want); return; }
            BeginMeeting();
        }
        foreach (var target in Main.AllPlayerControls)
        {
            if (!IsClient(target)) continue;
            var cid = target.GetClientId();
            if (!keepQueue.Contains(cid)) keepQueue.Add(cid);
        }
        KeepStep(want, now);
    }

    static void KeepStep(Phase p, float now)
    {
        if (now < nextKeepStep) return;
        if (TownOfHostL.Modules.Net.NetTraffic.RecentSecondBytes > BusyBytes) { nextKeepStep = now + KeepStepGap; return; }
        nextKeepStep = now + KeepStepGap;
        var done = 0;
        while (keepQueue.Count > 0 && done < KeepPerStep)
        {
            var cid = keepQueue[0];
            keepQueue.RemoveAt(0);
            PlayerControl target = null;
            foreach (var pc in Main.AllPlayerControls)
                if (pc != null && pc.GetClientId() == cid) { target = pc; break; }
            if (target == null || !IsClient(target)) { notYetHidden.Remove(cid); continue; }
            if (ApplyTo(target, p)) done++;
            notYetHidden.Remove(cid);
        }
    }

    static void BeginMeeting()
    {
        restoreQueue.Clear();
        hidden.Clear();
        notYetHidden.Clear();
        foreach (var target in Main.AllPlayerControls)
            if (IsClient(target)) notYetHidden.Add(target.GetClientId());
        phase = Phase.Meeting;
        Logger.Info($"コマンド隠し (Meeting): {notYetHidden.Count} 人の画面を順に隠す", Tag);
    }

    static void ReleaseGhosts(float now)
    {
        if (now < nextGhostCheck) return;
        nextGhostCheck = now + 2f;
        foreach (var pc in Main.AllPlayerControls)
        {
            if (!IsClient(pc) || !pc.Data.IsDead) continue;
            var cid = pc.GetClientId();
            if (!hidden.Remove(cid)) continue;
            SendReal(pc, Phase.Meeting);
            realSent.Add(cid);
            return;
        }
    }

    static void RestoreStep(float now)
    {
        if (!AntiBlackout.IsCached || !MeetingHud.Instance || ExileController.Instance) { restoreQueue.Clear(); return; }
        if (now < nextRestoreStep) return;
        nextRestoreStep = now + KeepStepGap;
        for (var i = 0; i < KeepPerStep && restoreQueue.Count > 0; i++)
        {
            var cid = restoreQueue[0];
            restoreQueue.RemoveAt(0);
            foreach (var pc in Main.AllPlayerControls)
                if (IsClient(pc) && pc.GetClientId() == cid) { SendReal(pc, Phase.Meeting); break; }
        }
    }

    public static void NoteRealDataSent(NetworkedPlayerInfo data)
    {
        if (writing || phase != Phase.Meeting || data == null || data.IsDead) return;
        if (PlayerControl.LocalPlayer && data.PlayerId == PlayerControl.LocalPlayer.PlayerId) return;
        leaked.Add(data.PlayerId);
        if (leakAt < 0f) leakAt = Time.realtimeSinceStartup + 1f;
    }

    static bool IsTarget(PlayerControl pc, Phase p)
        => IsClient(pc) && !realSent.Contains(pc.GetClientId())
            && (p == Phase.Lobby || pc.Data != null && !pc.Data.IsDead && !MeetingEscape.HasEscaped(pc.PlayerId));

    public static void ReleaseForEscape(PlayerControl pc)
    {
        if (phase != Phase.Meeting || !IsClient(pc) || pc.IsModClient() || realSent.Contains(pc.GetClientId())) return;
        if (notYetHidden.Remove(pc.GetClientId())) { realSent.Add(pc.GetClientId()); return; }
        SendReal(pc, Phase.Meeting);
        Logger.Info($"コマンド隠し (Meeting): 会議を抜ける {pc.GetRealName()} の画面へ本物を送った", Tag);
    }

    static bool Hides(NetworkedPlayerInfo data, PlayerControl target, Phase p)
        => data != null && !data.Disconnected && data.PlayerId != target.PlayerId && data.PlayerId != PlayerControl.LocalPlayer.PlayerId
            && data.Object && (p == Phase.Lobby ? Settled(data.Object) && Settled(target) : !data.IsDead);

    static bool Settled(PlayerControl pc)
    {
        if (pc == null) return false;
        var now = Time.realtimeSinceStartup;
        if (settleAt.TryGetValue(pc.NetId, out var t)) return now >= t;
        return firstSeen.TryGetValue(pc.NetId, out var f) && now >= f + SettleFallback;
    }

    static float nextTrack;
    static void TrackSettle(float now)
    {
        if (now < nextTrack) return;
        nextTrack = now + 0.5f;
        foreach (var pc in Main.AllPlayerControls)
        {
            if (pc == null || pc.AmOwner || firstSeen.ContainsKey(pc.NetId)) continue;
            firstSeen[pc.NetId] = now;
            if (!settleAt.ContainsKey(pc.NetId)) reapplyAt.Add(now + SettleFallback + 0.1f);
        }
    }

    static void Apply(Phase p)
    {
        var sent = 0;
        foreach (var target in Main.AllPlayerControls)
            if (IsClient(target) && ApplyTo(target, p)) sent++;
        if (phase != p) Logger.Info(p == Phase.Lobby ? $"コマンド隠し ({p}): {sent} 人の画面から他の人の PlayerInfo を消した" : $"コマンド隠し ({p}): {sent} 人の画面で他の人を死亡扱いにした", Tag);
        phase = p;
    }

    static bool ApplyTo(PlayerControl target, Phase p, HashSet<byte> only = null)
    {
        if (target.IsModClient())
        {
            if (realSent.Add(target.GetClientId()) && p == Phase.Lobby && InfoAlias.HasHidden(target.GetClientId())) QueueShow(target.GetClientId());
            return false;
        }
        if (!IsTarget(target, p)) return false;
        if (p == Phase.Lobby) return HideLobby(target);
        var writer = Begin(target);
        if (writer == null) return false;
        var written = 0;
        foreach (var data in GameData.Instance.AllPlayers)
        {
            if (!Hides(data, target, p)) continue;
            if (only != null && !only.Contains(data.PlayerId)) continue;
            if (writer.Length > 500)
            {
                Finish(writer);
                writer = Begin(target);
            }
            WriteData(writer, data, dead: true);
            written++;
        }
        if (written == 0) { writer.Recycle(); return false; }
        Finish(writer);
        hidden.Add(target.GetClientId());
        return true;
    }

    static bool HideLobby(PlayerControl target)
    {
        var cid = target.GetClientId();
        showQueue.Remove(cid);
        var writer = InfoAlias.Begin(cid);
        var written = 0;
        var waiting = false;
        foreach (var data in GameData.Instance.AllPlayers)
        {
            if (!Hides(data, target, Phase.Lobby) || InfoAlias.IsHidden(cid, data)) continue;
            if (!InfoAlias.CanChange(cid, data)) { waiting = true; continue; }
            if (InfoAlias.WriteHide(writer, cid, data)) written++;
        }
        if (waiting) reapplyAt.Add(Time.realtimeSinceStartup + InfoAlias.Gap + 0.3f);
        if (written == 0) { writer.Recycle(); return false; }
        InfoAlias.Finish(writer);
        return true;
    }

    static void QueueShow(int cid)
    {
        if (!showQueue.Contains(cid)) showQueue.Add(cid);
    }

    static void ShowStep(float now)
    {
        if (now < nextShowStep) return;
        if (TownOfHostL.Modules.Net.NetTraffic.RecentSecondBytes > BusyBytes) { nextShowStep = now + 0.2f; return; }
        nextShowStep = now + ShowStepGap;
        var cid = showQueue[0];
        showQueue.RemoveAt(0);
        if (relayAt.TryGetValue(cid, out var r) && now - r < InfoAlias.Gap) { showQueue.Add(cid); return; }
        if (!ShowAllFor(cid)) showQueue.Add(cid);
    }

    /// (隠したまま試合に入ると、その客の手元に相手の PlayerInfo が無く、役職の部品も付かずに暗転する)
    static void FlushShows()
    {
        foreach (var cid in showQueue.ToArray()) ShowAllFor(cid, force: true);
        showQueue.Clear();
    }

    static bool ShowAllFor(int cid, bool force = false)
    {
        if (!AmongUsClient.Instance || !AmongUsClient.Instance.AmHost || !GameData.Instance) return true;
        PlayerControl seer = null;
        foreach (var pc in Main.AllPlayerControls)
            if (pc != null && pc.GetClientId() == cid) { seer = pc; break; }
        if (seer == null) return true;
        var all = true;
        MessageWriter writer = null;
        var shown = new List<NetworkedPlayerInfo>();
        void Send()
        {
            if (writer == null) return;
            if (shown.Count == 0) { writer.Recycle(); writer = null; return; }
            InfoAlias.WriteScene(writer);
            foreach (var d in shown)
            {
                InfoAlias.WriteRole(writer, d, seer);
                if (cosmeticDirty.Remove((cid, d.PlayerId))) WriteRedraw(writer, d.Object, seer);
            }
            InfoAlias.Finish(writer);
            writer = null;
            shown.Clear();
        }
        foreach (var data in GameData.Instance.AllPlayers)
        {
            if (data == null || !InfoAlias.IsHidden(cid, data)) continue;
            if (data.Disconnected || !data.Object) continue;
            if (!force && !InfoAlias.CanChange(cid, data)) { all = false; continue; }
            writer ??= InfoAlias.Begin(cid);
            if (InfoAlias.WriteShow(writer, cid, data, force)) shown.Add(data);
            if (writer.Length + shown.Count * ShowTailBytes > ShowPacketBytes) Send();
        }
        Send();
        return all;
    }

    static void NoteCosmetic(PlayerControl pc)
    {
        if (phase != Phase.Lobby || pc == null || pc.Data == null) return;
        foreach (var seer in Main.AllPlayerControls)
        {
            if (seer == null) continue;
            var cid = seer.GetClientId();
            if (cid >= 0 && InfoAlias.IsHidden(cid, pc.Data)) cosmeticDirty.Add((cid, pc.PlayerId));
        }
    }

    static void WriteRedraw(MessageWriter writer, PlayerControl pc, PlayerControl seer)
    {
        if (pc == null || pc.CurrentOutfitType != PlayerOutfitType.Default) return;
        writer.StartMessage(2);
        writer.WritePacked(pc.NetId);
        writer.Write((byte)RpcCalls.Shapeshift);
        writer.WriteNetObject(pc);
        writer.Write(false);
        writer.EndMessage();
        WriteShownName(writer, pc, seer);
    }

    static void RelayLobby(PlayerControl sender, byte callId, Action<MessageWriter> payload)
    {
        foreach (var target in Main.AllPlayerControls)
        {
            if (!IsTarget(target, Phase.Lobby) || target.PlayerId == sender.PlayerId) continue;
            var cid = target.GetClientId();
            if (!InfoAlias.IsHidden(cid, sender.Data)) continue;
            var writer = InfoAlias.Begin(cid);
            try
            {
                var id = InfoAlias.WriteTempSpawn(writer, sender.Data);
                InfoAlias.WriteScene(writer);
                writer.StartMessage(2);
                writer.WritePacked(sender.NetId);
                writer.Write(callId);
                payload(writer);
                writer.EndMessage();
                InfoAlias.WriteDespawn(writer, id);
            }
            catch (Exception ex) { Logger.Exception(ex, Tag); }
            InfoAlias.Finish(writer);
            relayAt[cid] = Time.realtimeSinceStartup;
        }
    }

    public static void RelayLobbyShapeshift(PlayerControl pc, PlayerControl target)
    {
        if (!InfoAlias.Any || !GameStates.IsLobby || pc == null || target == null || pc.Data == null || target.Data == null) return;
        foreach (var seer in Main.AllPlayerControls)
        {
            if (!IsClient(seer) || seer.IsModClient()) continue;
            var cid = seer.GetClientId();
            var hidePc = InfoAlias.IsHidden(cid, pc.Data);
            var hideTarget = target.PlayerId != pc.PlayerId && InfoAlias.IsHidden(cid, target.Data);
            if (!hidePc && !hideTarget) continue;
            var writer = InfoAlias.Begin(cid);
            try
            {
                var a = hidePc ? InfoAlias.WriteTempSpawn(writer, pc.Data) : 0;
                var b = hideTarget ? InfoAlias.WriteTempSpawn(writer, target.Data) : 0;
                InfoAlias.WriteScene(writer);
                writer.StartMessage(2);
                writer.WritePacked(pc.NetId);
                writer.Write((byte)RpcCalls.Shapeshift);
                writer.WriteNetObject(target);
                writer.Write(false);
                writer.EndMessage();
                if (b != 0) InfoAlias.WriteDespawn(writer, b);
                if (a != 0) InfoAlias.WriteDespawn(writer, a);
            }
            catch (Exception ex) { Logger.Exception(ex, Tag); }
            InfoAlias.Finish(writer);
            relayAt[cid] = Time.realtimeSinceStartup;
        }
    }

    static void Restore(string why)
    {
        var p = phase;
        phase = Phase.None;
        reapplyAt.Clear();
        keepQueue.Clear();
        ClearLeaked();
        if (AmongUsClient.Instance && AmongUsClient.Instance.AmHost && GameData.Instance)
            foreach (var target in Main.AllPlayerControls)
            {
                if (!IsClient(target)) continue;
                if (p == Phase.Lobby)
                {
                    if (InfoAlias.HasHidden(target.GetClientId())) QueueShow(target.GetClientId());
                }
                else if (!realSent.Contains(target.GetClientId()) && !notYetHidden.Contains(target.GetClientId()))
                {
                    if (AntiBlackout.IsCached && MeetingHud.Instance) restoreQueue.Add(target.GetClientId());
                    else SendReal(target, p);
                }
            }
        nextRestoreStep = Time.realtimeSinceStartup + KeepStepGap;
        realSent.Clear();
        notYetHidden.Clear();
        hidden.Clear();
        Logger.Info($"コマンド隠し ({p}): 本物へ戻した ({why})", Tag);
    }

    static void SendReal(PlayerControl target, Phase p)
    {
        var writer = Begin(target);
        if (writer == null) return;
        foreach (var data in GameData.Instance.AllPlayers)
        {
            if (data == null || data.Disconnected || data.PlayerId == target.PlayerId) continue;
            if (writer.Length > 500)
            {
                Finish(writer);
                writer = Begin(target);
            }
            WriteData(writer, data, dead: data.IsDead);
            if (data.Object && data.PlayerId != PlayerControl.LocalPlayer.PlayerId && p == Phase.Meeting)
                WriteShownName(writer, data.Object, target);
        }
        Finish(writer);
    }

    public static void Relay(PlayerControl sender, byte callId, Action<MessageWriter> payload)
    {
        var p = phase;
        if (p == Phase.None || sender == null || sender.Data == null || sender.AmOwner) return;
        if (p == Phase.Meeting && sender.Data.IsDead) return;
        if (p == Phase.Lobby)
        {
            RelayLobby(sender, callId, payload);
            return;
        }
        foreach (var target in Main.AllPlayerControls)
        {
            if (!IsTarget(target, p) || target.PlayerId == sender.PlayerId || notYetHidden.Contains(target.GetClientId())) continue;
            var writer = Begin(target);
            if (writer == null) continue;
            try
            {
                WriteData(writer, sender.Data, dead: false);
                if (p == Phase.Meeting) WriteShownName(writer, sender, target);
                writer.StartMessage(2);
                writer.WritePacked(sender.NetId);
                writer.Write(callId);
                payload(writer);
                writer.EndMessage();
                WriteData(writer, sender.Data, dead: true);
            }
            catch (Exception ex) { Logger.Exception(ex, Tag); }
            Finish(writer);
        }
    }

    public static List<byte> UnshieldedViewers(PlayerControl sender)
    {
        var list = new List<byte>();
        if (phase != Phase.Meeting) return list;
        foreach (var pc in Main.AllPlayerControls)
            if (IsClient(pc) && pc != sender && !pc.IsModClient() && pc.Data != null
                && (pc.Data.IsDead || notYetHidden.Contains(pc.GetClientId()) || MeetingEscape.HasEscaped(pc.PlayerId))) list.Add(pc.PlayerId);
        return list;
    }

    public static bool ShouldRelay(string text)
        => phase != Phase.None && !string.IsNullOrWhiteSpace(text) && !text.TrimStart().StartsWith('/');

    static bool IsClient(PlayerControl pc)
        => pc != null && !pc.AmOwner && pc.Data != null && !pc.Data.Disconnected && pc.GetClientId() >= 0;

    static MessageWriter Begin(PlayerControl target)
    {
        var cid = target.GetClientId();
        if (cid < 0) return null;
        var writer = MessageWriter.Get(SendOption.Reliable);
        writer.StartMessage(6);
        writer.Write(AmongUsClient.Instance.GameId);
        writer.WritePacked(cid);
        return writer;
    }

    static void Finish(MessageWriter writer)
    {
        try
        {
            writer.EndMessage();
            AmongUsClient.Instance.SendOrDisconnect(writer);
        }
        finally { writer.Recycle(); }
    }

    static void WriteData(MessageWriter writer, NetworkedPlayerInfo data, bool dead)
    {
        var isDead = data.IsDead;
        var dirty = data.DirtyBits;
        writing = true;
        GameDataSerializePatch.SerializeMessageCount++;
        try
        {
            data.IsDead = dead;
            writer.StartMessage(1);
            writer.WritePacked(data.NetId);
            data.Serialize(writer, false);
            writer.EndMessage();
        }
        finally
        {
            data.IsDead = isDead;
            data.DirtyBits = dirty;
            GameDataSerializePatch.SerializeMessageCount--;
            writing = false;
        }
    }

    static void WriteRole(MessageWriter writer, PlayerControl pc, ushort role)
    {
        writer.StartMessage(2);
        writer.WritePacked(pc.NetId);
        writer.Write((byte)RpcCalls.SetRole); // 画面の表は使わない: ロビーの間だけ役職を空にして見せ、試合の始めに本物の役職を送り直すので、表に残す役職が無い
        writer.Write(role);
        writer.Write(true);
        writer.EndMessage();
    }

    static void WriteShownName(MessageWriter writer, PlayerControl pc, PlayerControl seer)
    {
        string name = null;
        if (Main.LastNotifyNames != null) Main.LastNotifyNames.TryGetValue((pc.PlayerId, seer.PlayerId), out name);
        name ??= TownOfHostL.Core.ChatSenderName.RestoreFor(pc, seer);
        writer.StartMessage(2);
        writer.WritePacked(pc.NetId);
        writer.Write((byte)RpcCalls.SetName);
        writer.Write(pc.Data.NetId);
        writer.Write(NameWire.Pack(name) ?? "");
        writer.EndMessage();
    }

#if DEBUG
    public static string DebugSelfTest(bool hold, bool noRole = false)
    {
        var host = PlayerControl.LocalPlayer;
        var n = 0;
        foreach (var target in Main.AllPlayerControls)
        {
            if (!IsClient(target)) continue;
            var w = Begin(target);
            if (noRole) WriteRole(w, host, NoRole);
            WriteData(w, host.Data, dead: true);
            if (GameStates.IsMeeting) WriteShownName(w, host, target);
            w.StartMessage(2); w.WritePacked(host.NetId); w.Write((byte)RpcCalls.SendChat); w.Write("SHIELD-HIDDEN"); w.EndMessage();
            WriteData(w, host.Data, dead: false);
            if (GameStates.IsMeeting) WriteShownName(w, host, target);
            w.StartMessage(2); w.WritePacked(host.NetId); w.Write((byte)RpcCalls.SendChat); w.Write("SHIELD-RELAY"); w.EndMessage();
            WriteData(w, host.Data, dead: hold);
            if (GameStates.IsMeeting) WriteShownName(w, host, target);
            Finish(w);
            n++;
        }
        return $"SHIELDTEST sent to {n} phase={phase} hold={hold} norole={noRole}";
    }

    public static string DebugRoleTo(ushort role)
    {
        var host = PlayerControl.LocalPlayer;
        var n = 0;
        foreach (var target in Main.AllPlayerControls)
        {
            if (!IsClient(target)) continue;
            var w = Begin(target);
            WriteRole(w, host, role);
            Finish(w);
            n++;
        }
        return $"ROLETO {role} sent to {n}";
    }
#endif

    [PatchBundle(PatchBundles.Core)]
    [HarmonyPatch(typeof(InnerNetClient), nameof(InnerNetClient.FixedUpdate))]
    static class TickPatch
    {
        public static void Postfix()
        {
            try { Tick(); }
            catch (Exception ex) { Logger.Exception(ex, Tag); }
        }
    }

    [PatchBundle(PatchBundles.Core)]
    [HarmonyPatch(typeof(PlayerControl), nameof(PlayerControl.HandleRpc))]
    static class CosmeticPatch
    {
        public static void Postfix(PlayerControl __instance, [HarmonyArgument(0)] byte callId)
        {
            if (__instance == null) return;
            if ((RpcCalls)callId == RpcCalls.CheckName && AmongUsClient.Instance && AmongUsClient.Instance.AmHost && !settleAt.ContainsKey(__instance.NetId))
            {
                var at = Time.realtimeSinceStartup + SettleDelay;
                settleAt[__instance.NetId] = at;
                if (phase == Phase.Lobby) reapplyAt.Add(at + 0.1f);
            }
            if (phase != Phase.Lobby) return;
            switch ((RpcCalls)callId)
            {
                case RpcCalls.SetHatStr:
                case RpcCalls.SetSkinStr:
                case RpcCalls.SetPetStr:
                case RpcCalls.SetVisorStr:
                case RpcCalls.SetNamePlateStr:
                case RpcCalls.CheckColor:
                    NoteCosmetic(__instance);
                    break;
            }
        }
    }

    [PatchBundle(PatchBundles.Core)]
    [HarmonyPatch(typeof(PlayerControl), nameof(PlayerControl.RpcSetColor))]
    static class ColorPatch
    {
        public static void Postfix(PlayerControl __instance)
        {
            NoteCosmetic(__instance);
        }
    }

    [PatchBundle(PatchBundles.Core)]
    [HarmonyPatch(typeof(AmongUsClient), nameof(AmongUsClient.OnPlayerJoined))]
    static class JoinPatch
    {
        public static void Postfix()
        {
            if (phase == Phase.None) return;
            var now = Time.realtimeSinceStartup;
            reapplyAt.Add(now + 2f);
            reapplyAt.Add(now + 5f);
        }
    }

    [PatchBundle(PatchBundles.Core)]
    [HarmonyPatch(typeof(GameStartManager), nameof(GameStartManager.ReallyBegin))]
    static class BeginPatch
    {
        public static void Postfix()
        {
            if (!AmongUsClient.Instance || !AmongUsClient.Instance.AmHost) return;
            starting = true;
            if (phase == Phase.Lobby) Restore("countdown");
        }
    }

    [PatchBundle(PatchBundles.Core)]
    [HarmonyPatch(typeof(GameStartManager), nameof(GameStartManager.ResetStartState))]
    static class ResetPatch
    {
        public static void Postfix(bool __runOriginal) { if (__runOriginal) starting = false; }
    }

    [PatchBundle(PatchBundles.Core)]
    [HarmonyPatch(typeof(AmongUsClient), nameof(AmongUsClient.StartGame))]
    static class StartGamePatch
    {
        public static void Prefix()
        {
            starting = true;
            if (phase == Phase.Lobby) Restore("start");
            FlushShows();
        }
    }

    internal static bool SendRestoreForExit(bool wait)
    {
        if (!AmongUsClient.Instance || !AmongUsClient.Instance.AmHost || phase != Phase.Lobby) return false;
        Restore("exit");
        if (wait) return true;
        FlushShows();
        return true;
    }

    internal static bool HasPendingShows => showQueue.Count > 0;

    internal static float PendingShowSeconds()
    {
        if (showQueue.Count == 0) return 0f;
        var now = Time.realtimeSinceStartup;
        var wait = 0f;
        foreach (var cid in showQueue)
            if (relayAt.TryGetValue(cid, out var r)) wait = Math.Max(wait, InfoAlias.Gap - (now - r));
        return wait + ShowStepGap * showQueue.Count + 0.3f;
    }

    [PatchBundle(PatchBundles.Core)]
    [HarmonyPatch(typeof(LobbyBehaviour), nameof(LobbyBehaviour.Start))]
    static class LobbyPatch
    {
        public static void Postfix()
        {
            starting = false;
            phase = Phase.None;
            restoreQueue.Clear();
            notYetHidden.Clear();
            hidden.Clear();
            reapplyAt.Clear();
            keepQueue.Clear();
            ClearLeaked();
            realSent.Clear();
            meetingStartedAt = -1f;
            showQueue.Clear();
            cosmeticDirty.Clear();
            settleAt.Clear();
            firstSeen.Clear();
            relayAt.Clear();
        }
    }

    [PatchBundle(PatchBundles.Core)]
    [HarmonyPatch(typeof(MeetingHud), nameof(MeetingHud.Start))]
    static class MeetingStartPatch
    {
        public static void Postfix()
        {
            meetingStartedAt = Time.realtimeSinceStartup;
            votingDone = false;
            realSent.Clear();
        }
    }

    [PatchBundle(PatchBundles.Core)]
    [HarmonyPatch(typeof(MeetingHud), nameof(MeetingHud.RpcVotingComplete))]
    static class VotingCompletePatch
    {
        public static void Prefix()
        {
            votingDone = true;
            if (phase == Phase.Meeting) Restore("voted");
        }
    }

    [PatchBundle(PatchBundles.Core)]
    [HarmonyPatch(typeof(MeetingHud), nameof(MeetingHud.OnDestroy))]
    static class MeetingEndPatch
    {
        public static void Postfix()
        {
            meetingStartedAt = -1f;
            if (phase == Phase.Meeting) Restore("meeting end");
        }
    }
}
