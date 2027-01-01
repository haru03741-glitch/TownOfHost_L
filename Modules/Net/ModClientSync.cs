using System;
using System.Collections.Generic;
using Hazel;
using UnityEngine;
using TownOfHostL.Core.Modes;
using TownOfHostL.Roles.Core;

namespace TownOfHostL.Modules.Net;

public static class ModClientSync
{
    public static string BuildTag => $"{ThisAssembly.Git.Commit}({ThisAssembly.Git.Branch})";

    public static bool IsSameBuild(PlayerVersion v)
        => v != null && v.forkId == Main.ForkId && v.version.Equals(Main.version) && v.tag == BuildTag;

    public static bool IsSyncCall(byte callId)
        => callId is >= (byte)CustomRPC.ModClientOptions and <= (byte)CustomRPC.ModClientEffect;

    private sealed class Peer
    {
        public readonly Queue<(CustomRPC call, Action<MessageWriter> write)> Queue = new();
        public float NextAt;
        public RoleHudState Hud = RoleHudState.None;
        public bool HudKnown;
        public bool HudQueued;
        public readonly List<PendingEffect> Effects = new();
        public bool LastWasEffects;
    }

    private readonly struct PendingEffect
    {
        public readonly float At;
        public readonly int Key;
        public readonly Action<MessageWriter> Write;
        public PendingEffect(float at, int key, Action<MessageWriter> write) { At = at; Key = key; Write = write; }
    }

    private const float EffectMaxAge = 1.5f;
    private const int EffectBytesPerMessage = 700;

    private static readonly Dictionary<int, Peer> peers = new();
    private const float PeerInterval = 0.25f;
    private const int OptionPairsPerMessage = 100;
    private const int EndPlayersPerMessage = 4;
    private const int RolePlayersPerMessage = 8;
    private const int MaxProgressBytes = 120;
    private const int MaxMainRoles = 6;
    private const int MaxSubRoles = 12;
    private const int MaxMessageBytes = 1100;

    private static float drainScheduledAt = float.NegativeInfinity;
    private static float optionFlushScheduledAt = float.NegativeInfinity;
    private static float roleFlushScheduledAt = float.NegativeInfinity;
    private const float ScheduleStale = 2f;
    private static bool Pending(float at) => Time.realtimeSinceStartup - at < ScheduleStale;
    private static bool fullOptionsPending;
    private static readonly HashSet<int> dirtyOptions = new();
    private static bool rolesSent;

    private static bool AmHost => AmongUsClient.Instance && AmongUsClient.Instance.AmHost;

    public static bool HasPeers
    {
        get
        {
            if (peers.Count == 0) return false;
            Prune();
            return peers.Count > 0;
        }
    }

    public static bool IsPeer(int clientId) => peers.ContainsKey(clientId);

    private static void Prune()
    {
        if (!AmongUsClient.Instance) { peers.Clear(); return; }
        List<int> gone = null;
        foreach (var id in peers.Keys)
            if (AmongUsClient.Instance.GetClient(id) == null) (gone ??= new()).Add(id);
        if (gone != null) foreach (var id in gone) peers.Remove(id);
    }

    public static void OnVersionFromClient(PlayerControl pc, PlayerVersion version)
    {
        if (!AmHost || pc == null || pc.AmOwner) return;
        int clientId = pc.OwnerId;
        if (clientId < 0) return;
        if (!IsSameBuild(version))
        {
            peers.Remove(clientId);
            return;
        }
        if (peers.ContainsKey(clientId)) return;
        peers[clientId] = new Peer();
        RemoteSettings.Forget(clientId);
        PackNotice.Forget(clientId);
        Logger.Info($"{pc.Data?.PlayerName} は同じ版の TOHL なので、TOHL の画面の情報を送ります", "ModClientSync");
        EnqueueFullOptions(clientId);
        if (GameStates.IsInGame && rolesSent) EnqueueRoles(clientId, initial: true);
    }

    private const float HudInterval = 0.2f;
    private static float nextHudAt;

    public static void TickHud()
    {
        if (peers.Count == 0 || !rolesSent || !AmHost) return;
        float now = Time.realtimeSinceStartup;
        if (now < nextHudAt) return;
        nextHudAt = now + HudInterval;
        Prune();
        foreach (var (clientId, peer) in peers)
        {
            var pc = AmongUsClient.Instance.GetClient(clientId)?.Character;
            if (pc == null) continue;
            RoleHudState hud;
            try { hud = RoleHud.Build(pc, remote: true); }
            catch (Exception ex) { Logger.Exception(ex, "ModClientSync.Hud"); continue; }
            if (peer.HudKnown && peer.Hud.Equals(hud)) continue;
            peer.Hud = hud;
            peer.HudKnown = true;
            if (peer.HudQueued) continue;
            peer.HudQueued = true;
            var p = peer;
            Enqueue(clientId, CustomRPC.ModClientHud, w => p.Hud.Write(w));
        }
    }

    private static void Enqueue(int clientId, CustomRPC call, Action<MessageWriter> write)
    {
        if (!peers.TryGetValue(clientId, out var peer)) return;
        if (call == CustomRPC.ModClientRoles && peer.Queue.Count > 0)
        {
            var rest = peer.Queue.ToArray();
            peer.Queue.Clear();
            int i = 0;
            for (; i < rest.Length && rest[i].call == CustomRPC.ModClientRoles; i++) peer.Queue.Enqueue(rest[i]);
            peer.Queue.Enqueue((call, write));
            for (; i < rest.Length; i++) peer.Queue.Enqueue(rest[i]);
        }
        else peer.Queue.Enqueue((call, write));
        if (!Pending(drainScheduledAt)) Drain();
    }

    private static void Drain()
    {
        drainScheduledAt = float.NegativeInfinity;
        if (!AmHost || PlayerControl.LocalPlayer == null) { peers.Clear(); return; }
        Prune();
        float now = Time.realtimeSinceStartup;
        bool more = false;
        foreach (var (clientId, peer) in peers)
        {
            if (peer.Queue.Count == 0 && peer.Effects.Count == 0) continue;
            if (now >= peer.NextAt && peer.Effects.Count > 0 && (!peer.LastWasEffects || peer.Queue.Count == 0))
            {
                SendEffects(clientId, peer, now);
                peer.NextAt = now + PeerInterval;
                peer.LastWasEffects = true;
            }
            else if (now >= peer.NextAt && peer.Queue.Count > 0)
            {
                peer.LastWasEffects = false;
                var (call, write) = peer.Queue.Dequeue();
                if (call == CustomRPC.ModClientHud) peer.HudQueued = false;
                Send(clientId, call, write);
                peer.NextAt = now + PeerInterval;
            }
            if (peer.Queue.Count > 0 || peer.Effects.Count > 0) more = true;
        }
        if (more && !Pending(drainScheduledAt))
        {
            drainScheduledAt = Time.realtimeSinceStartup;
            _ = new LateTask(Drain, 0.05f, "", true);
        }
    }

    private static void Send(int clientId, CustomRPC call, Action<MessageWriter> write)
    {
        MessageWriter writer = null;
        try
        {
            if (clientId < 0) return;
            writer = AmongUsClient.Instance.StartRpcImmediately(PlayerControl.LocalPlayer.NetId, (byte)call, SendOption.Reliable, clientId);
            write(writer);
            if (writer.Length > MaxMessageBytes)
            {
                Logger.Error($"{call} が {writer.Length}B になったので送りません", "ModClientSync");
                writer.Recycle();
                return;
            }
            var w = writer;
            writer = null;
            AmongUsClient.Instance.FinishRpcImmediately(w);
        }
        catch (Exception ex)
        {
            writer?.Recycle();
            Logger.Exception(ex, "ModClientSync.Send");
        }
    }

    public static void SendState(Action<MessageWriter> write)
    {
        if (!AmHost || !HasPeers) return;
        foreach (var id in new List<int>(peers.Keys))
            Enqueue(id, CustomRPC.ModClientEffect, w =>
            {
                w.StartMessage(0);
                write(w);
                w.EndMessage();
            });
    }

    public static bool SendEffect(Action<MessageWriter> write, int key = 0, int onlyClientId = -1)
    {
        if (peers.Count == 0 || !AmHost) return false;
        Prune();
        float now = Time.realtimeSinceStartup;
        bool any = false;
        foreach (var (clientId, peer) in peers)
        {
            if (onlyClientId >= 0 && clientId != onlyClientId) continue;
            if (key != 0) peer.Effects.RemoveAll(e => e.Key == key);
            peer.Effects.Add(new PendingEffect(now, key, write));
            any = true;
        }
        if (any && !Pending(drainScheduledAt)) Drain();
        return any;
    }

    private static void SendEffects(int clientId, Peer peer, float now)
    {
        peer.Effects.RemoveAll(e => now - e.At > EffectMaxAge);
        if (peer.Effects.Count == 0) return;
        int taken = 0;
        Send(clientId, CustomRPC.ModClientEffect, w =>
        {
            int start = w.Length;
            foreach (var e in peer.Effects)
            {
                if (taken > 0 && w.Length - start >= EffectBytesPerMessage) break;
                w.StartMessage(0);
                e.Write(w);
                w.EndMessage();
                taken++;
            }
        });
        peer.Effects.RemoveRange(0, Math.Max(1, Math.Min(taken, peer.Effects.Count)));
    }

    public static void OnOptionChanged(OptionItem item)
    {
        if (peers.Count == 0 || !AmHost) return;
        dirtyOptions.Add(item.Index);
        ScheduleOptionFlush();
    }

    public static void OnOptionsReloaded()
    {
        if (peers.Count == 0 || !AmHost) return;
        fullOptionsPending = true;
        ScheduleOptionFlush();
    }

    private static void ScheduleOptionFlush()
    {
        if (Pending(optionFlushScheduledAt)) return;
        optionFlushScheduledAt = Time.realtimeSinceStartup;
        _ = new LateTask(FlushOptions, 0.3f, "", true);
    }

    private static void FlushOptions()
    {
        optionFlushScheduledAt = float.NegativeInfinity;
        if (!AmHost || !HasPeers) { dirtyOptions.Clear(); fullOptionsPending = false; return; }
        if (fullOptionsPending)
        {
            fullOptionsPending = false;
            dirtyOptions.Clear();
            foreach (var id in new List<int>(peers.Keys)) EnqueueFullOptions(id);
            return;
        }
        if (dirtyOptions.Count == 0) return;
        var pairs = new List<(long, int)>(dirtyOptions.Count);
        foreach (var index in dirtyOptions) if (index < OptionItem.AllOptions.Count) pairs.Add((OptionItem.AllOptions[index].Id, OptionItem.AllOptions[index].StoredValue));
        dirtyOptions.Clear();
        foreach (var id in new List<int>(peers.Keys)) EnqueueOptionPairs(id, pairs, reset: false);
    }

    public static void ResendOptions(int clientId) => EnqueueFullOptions(clientId);

    private static void EnqueueFullOptions(int clientId)
    {
        var pairs = new List<(long, int)>();
        foreach (var o in OptionItem.AllOptions)
        {
            if (o is PresetOptionItem) continue;
            var v = o.StoredValue;
            if (v != o.DefaultValue) pairs.Add((o.Id, v));
        }
        EnqueueOptionPairs(clientId, pairs, reset: true);
    }

    private static void EnqueueOptionPairs(int clientId, List<(long id, int value)> pairs, bool reset)
    {
        int start = 0;
        do
        {
            int from = start, count = Math.Min(OptionPairsPerMessage, pairs.Count - start);
            bool first = reset && start == 0;
            Enqueue(clientId, CustomRPC.ModClientOptions, w =>
            {
                w.Write(first);
                if (first) w.WritePacked(OptionItem.Signature);
                w.WritePacked(count);
                for (int i = from; i < from + count; i++)
                {
                    OptionItem.WriteId(w, pairs[i].id);
                    w.WritePacked(pairs[i].value);
                }
            });
            start += count;
        } while (start < pairs.Count);
    }

    public static void SendRoles() => SendRoles(initial: true);

    private static void SendRoles(bool initial)
    {
        if (!AmHost) return;
        rolesSent = true;
        if (!HasPeers) return;
        foreach (var id in new List<int>(peers.Keys)) EnqueueRoles(id, initial);
    }

    public static void MarkRolesDirty()
    {
        if (!rolesSent || peers.Count == 0 || !AmHost || Pending(roleFlushScheduledAt) || !GameStates.IsInGame) return;
        roleFlushScheduledAt = Time.realtimeSinceStartup;
        _ = new LateTask(() =>
        {
            roleFlushScheduledAt = float.NegativeInfinity;
            if (rolesSent && GameStates.IsInGame) SendRoles(initial: false);
        }, 0.3f, "", true);
    }

    private static void EnqueueRoles(int clientId, bool initial)
    {
        var ids = new List<byte>(PlayerState.AllPlayerStates.Keys);
        int start = 0;
        do
        {
            int from = start, count = Math.Min(RolePlayersPerMessage, ids.Count - start);
            bool first = initial && start == 0;
            if (first && peers.TryGetValue(clientId, out var hudPeer)) hudPeer.HudKnown = false;
            Enqueue(clientId, CustomRPC.ModClientRoles, w =>
            {
                w.Write(first);
                var receiver = AmongUsClient.Instance.GetClient(clientId)?.Character;
                int n = 0;
                for (int i = from; i < from + count; i++) if (PlayerState.GetByPlayerId(ids[i]) != null) n++;
                w.WritePacked(n);
                for (int i = from; i < from + count; i++)
                {
                    var id = ids[i];
                    var state = PlayerState.GetByPlayerId(id);
                    if (state == null) continue;
                    w.Write(id);
                    WritePlayer(w, id);
                    CustomRoles? shown = receiver != null && receiver.PlayerId == id ? CustomRoleManager.GetByPlayerId(id)?.DisplayedRole : null;
                    WriteRoles(w, state, shown);
                }
            });
            start += Math.Max(count, 1);
        } while (start < ids.Count);
    }

    private static void WritePlayer(MessageWriter w, byte id)
    {
        var name = Main.AllPlayerNames != null && Main.AllPlayerNames.TryGetValue(id, out var n) ? n ?? "" : "";
        w.Write(name.Length > 20 ? name.Substring(0, 20) : name);
        Color32 c = Main.PlayerColors.TryGetValue(id, out var color) ? color : Color.white;
        w.Write(c.r); w.Write(c.g); w.Write(c.b);
    }

    private static void WriteRoles(MessageWriter w, PlayerState state, CustomRoles? shownLast)
    {
        var mains = state.MainRoleList;
        int skip = Math.Max(0, mains.Count - MaxMainRoles);
        w.WritePacked(mains.Count - skip);
        for (int i = skip; i < mains.Count; i++)
            RoleIds.Write(w, i == mains.Count - 1 && shownLast is CustomRoles s ? s : mains[i]);
        int subs = Math.Min(state.SubRoles.Count, MaxSubRoles);
        w.WritePacked(subs);
        for (int i = 0; i < subs; i++) RoleIds.Write(w, state.SubRoles[i]);
    }

    private static string FitBytes(string text, int maxBytes)
    {
        var enc = System.Text.Encoding.UTF8;
        if (enc.GetByteCount(text) <= maxBytes) return text;
        text = text.RemoveHtmlTags();
        while (text.Length > 0 && enc.GetByteCount(text) > maxBytes) text = text.Substring(0, text.Length - 1);
        return text;
    }

    public static void SendEnd()
    {
        if (!AmHost || !(rolesSent || VanillaHnsMatch.Ending)) return;
        rolesSent = false;
        if (!HasPeers) return;
        var winners = EndGamePatch.ResolveWinners().ConvertAll(pc => pc.PlayerId);
        var ids = new List<byte>(PlayerState.AllPlayerStates.Keys);
        var progress = new Dictionary<byte, string>(ids.Count);
        foreach (var id in ids)
        {
            string text;
            try { text = Utils.GetProgressTextFor(id); }
            catch (Exception ex) { text = ""; Logger.Exception(ex, "ModClientSync.Progress"); }
            progress[id] = FitBytes(text, MaxProgressBytes);
        }
        int parts = Math.Max(1, (ids.Count + EndPlayersPerMessage - 1) / EndPlayersPerMessage);
        foreach (var clientId in new List<int>(peers.Keys))
        {
            if (peers.TryGetValue(clientId, out var peer) && peer.Queue.Count > 0)
            {
                foreach (var (call, write) in peer.Queue)
                    if (call is not (CustomRPC.ModClientRoles or CustomRPC.ModClientHud)) Send(clientId, call, write);
                peer.Queue.Clear();
            }
            if (peer != null) { peer.HudQueued = false; peer.HudKnown = false; peer.Hud = RoleHudState.None; }
            for (int part = 0; part < parts; part++)
            {
                int p = part, from = part * EndPlayersPerMessage, count = Math.Min(EndPlayersPerMessage, ids.Count - from);
                Send(clientId, CustomRPC.ModClientEnd, w =>
                {
                    w.Write((byte)p);
                    w.Write((byte)parts);
                    if (p == 0)
                    {
                        RoleIds.Write(w, (CustomRoles)CustomWinnerHolder.WinnerTeam);
                        w.WritePacked(CustomWinnerHolder.AdditionalWinnerRoles.Count);
                        foreach (var r in CustomWinnerHolder.AdditionalWinnerRoles) RoleIds.Write(w, r);
                        w.WritePacked(winners.Count);
                        foreach (var id in winners) w.Write(id);
                        w.Write(VanillaHnsMatch.Ending ? VanillaHideAndSeekRoles.Headline : "");
                    }
                    w.WritePacked(count);
                    for (int i = from; i < from + count; i++)
                    {
                        var id = ids[i];
                        var state = PlayerState.GetByPlayerId(id);
                        w.Write(id);
                        WritePlayer(w, id);
                        WriteRoles(w, state, null);
                        w.Write(state.IsDead);
                        DeathReasons.Write(w, state.DeathReason);
                        w.Write(state.GetRealKiller());
                        w.Write(progress[id]);
                    }
                });
            }
        }
    }

    public static void SendBodyEraseTo(int clientId, byte parentId)
        => Enqueue(clientId, CustomRPC.ModClientBodyErase, w => w.Write(parentId));

    public static void SendBodyErase(byte parentId, HashSet<int> sentTo)
    {
        if (peers.Count == 0 || !AmHost) return;
        Prune();
        foreach (var id in new List<int>(peers.Keys))
        {
            Enqueue(id, CustomRPC.ModClientBodyErase, w => w.Write(parentId));
            sentTo.Add(id);
        }
    }

    public static void SendBodyMove(byte parentId, Vector2 standPos, HashSet<int> sentTo)
    {
        if (peers.Count == 0 || !AmHost) return;
        Prune();
        foreach (var id in new List<int>(peers.Keys))
        {
            Enqueue(id, CustomRPC.ModClientBodyMove, w => { w.Write(parentId); w.Write(standPos.x); w.Write(standPos.y); });
            sentTo.Add(id);
        }
    }

    private static int linkedHostId = -1;
    private static bool rolesReady;
    private static bool endReady;
    private static readonly Dictionary<byte, string> endProgress = new();

    public static bool IsLinked
        => linkedHostId >= 0 && TownOfHostL.Core.VanillaHideAndSeek.IsClientMode
           && AmongUsClient.Instance && AmongUsClient.Instance.HostId == linkedHostId;
    public static bool ViewReady => rolesReady && IsLinked;
    public static RoleHudState RemoteHud { get; private set; } = RoleHudState.None;
    public static bool EndReady => endReady && IsLinked;
    /// ホストがかくれんぼの結果に出した見出し (通常モードでは空)
    public static string EndHeadline { get; private set; } = "";

    public static void OnHostVersion(PlayerVersion version)
    {
        var client = AmongUsClient.Instance;
        if (!client || PlayerControl.LocalPlayer == null) return;
        if (!IsSameBuild(version))
        {
            if (linkedHostId >= 0) Reset();
            return;
        }
        if (linkedHostId == client.HostId)
        {
            if (Time.realtimeSinceStartup - lastReplyAt >= 3f) Reply(client);
            return;
        }
        Reset();
        linkedHostId = client.HostId;
        OptionItem.BeginRemoteValues();
        Reply(client);
        Logger.Info("ホストが同じ版の TOHL なので、TOHL の画面を使います", "ModClientSync");
    }

    private static float lastReplyAt = float.NegativeInfinity;
    private static void Reply(AmongUsClient client)
    {
        lastReplyAt = Time.realtimeSinceStartup;
        var writer = client.StartRpcImmediately(PlayerControl.LocalPlayer.NetId, (byte)CustomRPC.VersionCheck, SendOption.Reliable, client.HostId);
        writer.Write(Main.PluginVersion);
        writer.Write(BuildTag);
        writer.Write(Main.ForkId);
        client.FinishRpcImmediately(writer);
    }

    public static void Tick()
    {
        if (linkedHostId < 0) return;
        var client = AmongUsClient.Instance;
        if (!client || client.HostId != linkedHostId)
        {
            Logger.Info("ホストが替わったので、TOHL の画面をやめて本編のプレイヤーに戻ります", "ModClientSync");
            Reset();
        }
    }

    public static void Reset()
    {
        bool had = linkedHostId >= 0 || rolesReady || endReady;
        linkedHostId = -1;
        rolesReady = false;
        endReady = false;
        endProgress.Clear();
        RemoteHud = RoleHudState.None;
        ModClientView.ForgetHud();
        RemoteSettings.Reset();
        PackNotice.Reset();
        OptionItem.EndRemoteValues();
        CustomRoleManager.AllActiveRoles.Clear();
        Main.ShowChangeMainRole.Clear();
        if (had)
        {
            PlayerState.Clear();
            HudManagerPatch.HideOptionShower();
        }
        peers.Clear();
        dirtyOptions.Clear();
        fullOptionsPending = false;
        rolesSent = false;
    }

    public static bool Receive(CustomRPC call, MessageReader reader)
    {
        if (!IsLinked) return IsSyncCall((byte)call);
        try
        {
            switch (call)
            {
                case CustomRPC.ModClientOptions: ReadOptions(reader); return true;
                case CustomRPC.ModClientRoles: ReadRoles(reader); return true;
                case CustomRPC.ModClientEnd: ReadEnd(reader); return true;
                case CustomRPC.ModClientHud: ReadHud(reader); return true;
                case CustomRPC.ModClientBodyErase: DeadBodyEraser.EraseOnClient(reader.ReadByte()); return true;
                case CustomRPC.ModClientBodyMove: DeadBodyMover.MoveOnClient(reader.ReadByte(), new Vector2(reader.ReadSingle(), reader.ReadSingle())); return true;
                case CustomRPC.ModClientEffect:
                    while (reader.BytesRemaining > 0)
                    {
                        var one = reader.ReadMessage();
                        ClientEffects.Receive(one);
                    }
                    return true;
            }
        }
        catch (Exception ex)
        {
            Logger.Exception(ex, $"ModClientSync.{call}");
            return true;
        }
        return false;
    }

    private static void ReadOptions(MessageReader reader)
    {
        if (reader.ReadBoolean())
        {
            if (reader.ReadPackedInt32() != OptionItem.Signature) Logger.Info("ホストと入れているパックが違うので、両方にある設定だけ合わせます", "ModClientSync");
            OptionItem.BeginRemoteValues();
        }
        int count = reader.ReadPackedInt32();
        for (int i = 0; i < count; i++)
        {
            long id = OptionItem.ReadId(reader);
            int value = reader.ReadPackedInt32();
            if (OptionItem.OfId(id) is { } item && !RemoteSettings.IsPending(id)) OptionItem.SetRemoteValue(item.Index, value);
        }
        SettingsUI.SettingsPages.RefreshAllSafe();
    }

    private static void ReadPlayer(MessageReader reader, byte id)
    {
        var name = reader.ReadString();
        var c = new Color32(reader.ReadByte(), reader.ReadByte(), reader.ReadByte(), 255);
        Main.AllPlayerNames ??= new();
        Main.PlayerColors ??= new();
        if (name != "") Main.AllPlayerNames[id] = name;
        Main.PlayerColors[id] = c;
    }

    private static PlayerState ReadRolesInto(MessageReader reader, byte id)
    {
        var state = PlayerState.GetByPlayerId(id);
        if (state == null) { PlayerState.Create(id); state = PlayerState.GetByPlayerId(id); }
        int mainCount = reader.ReadPackedInt32();
        var mains = new List<CustomRoles>(mainCount);
        for (int i = 0; i < mainCount; i++) mains.Add(RoleIds.Read(reader));
        int subCount = reader.ReadPackedInt32();
        state.SubRoles.Clear();
        for (int i = 0; i < subCount; i++) state.SubRoles.Add(RoleIds.Read(reader));
        state.MainRoleList.Clear();
        for (int i = 0; i < mains.Count - 1; i++) state.MainRoleList.Add(mains[i]);
        if (mains.Count > 0) state.SetMainRole(mains[^1]);
        return state;
    }

    private static void ForgetMatch()
    {
        PlayerState.Clear();
        CoLog.Reset();
        CustomRoleManager.AllActiveRoles.Clear();
        Main.ShowChangeMainRole.Clear();
        Main.AllPlayerNames = new();
        Main.PlayerColors = new();
    }

    private static void ReadRoles(MessageReader reader)
    {
        bool initial = reader.ReadBoolean();
        if (!initial && !rolesReady) return;
        if (initial)
        {
            ForgetMatch();
            RemoteHud = RoleHudState.None;
            endReady = false;
            endProgress.Clear();
        }
        int count = reader.ReadPackedInt32();
        for (int i = 0; i < count; i++)
        {
            byte id = reader.ReadByte();
            ReadPlayer(reader, id);
            ReadRolesInto(reader, id);
        }
        rolesReady = true;
    }

    private static void ReadHud(MessageReader reader)
    {
        var hud = RoleHudState.Read(reader);
        if (rolesReady) RemoteHud = hud;
    }

    private static void ReadEnd(MessageReader reader)
    {
        int part = reader.ReadByte();
        int parts = reader.ReadByte();
        if (part == 0)
        {
            // かくれんぼでは試合中に役職を送らない (鬼が分かってしまう) ので、前の試合の分をここで消す
            if (!rolesReady) ForgetMatch();
            endReady = false;
            endProgress.Clear();
            CustomWinnerHolder.WinnerTeam = (CustomWinner)RoleIds.Read(reader);
            CustomWinnerHolder.AdditionalWinnerRoles = new();
            int add = reader.ReadPackedInt32();
            for (int i = 0; i < add; i++) CustomWinnerHolder.AdditionalWinnerRoles.Add(RoleIds.Read(reader));
            Main.winnerList = new();
            int winners = reader.ReadPackedInt32();
            for (int i = 0; i < winners; i++) Main.winnerList.Add(reader.ReadByte());
            EndHeadline = reader.ReadString();
        }
        int count = reader.ReadPackedInt32();
        for (int i = 0; i < count; i++)
        {
            byte id = reader.ReadByte();
            ReadPlayer(reader, id);
            var state = ReadRolesInto(reader, id);
            state.IsDead = reader.ReadBoolean();
            state.DeathReason = DeathReasons.Read(reader);
            byte killer = reader.ReadByte();
            state.RealKiller = killer == byte.MaxValue ? (DateTime.MinValue, byte.MaxValue) : (DateTime.Now, killer);
            endProgress[id] = reader.ReadString();
        }
        if (part != parts - 1) return;
        EndGamePatch.SummaryText = new();
        foreach (var id in PlayerState.AllPlayerStates.Keys)
        {
            try { EndGamePatch.SummaryText[id] = Utils.SummaryTexts(id, false, endProgress.TryGetValue(id, out var p) ? p : ""); }
            catch (Exception ex) { EndGamePatch.SummaryText[id] = $"{id}"; Logger.Exception(ex, "ModClientSync.Summary"); }
        }
        endReady = true;
        rolesReady = false;
        RemoteHud = RoleHudState.None;
    }

    public static void OnEndShown() => endReady = false;

    [HarmonyLib.HarmonyPatch(typeof(GameStartManager), nameof(GameStartManager.Start))]
    [TownOfHostL.Core.Modes.PatchBundle(TownOfHostL.Core.Modes.PatchBundles.Core)]
    static class LobbyForgetRolesPatch
    {
        public static void Postfix()
        {
            if (!AmongUsClient.Instance || AmongUsClient.Instance.AmHost) return;
            rolesReady = false;
            RemoteHud = RoleHudState.None;
        }
    }
}
