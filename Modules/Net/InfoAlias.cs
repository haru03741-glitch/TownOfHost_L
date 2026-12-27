using System;
using System.Collections.Generic;
using HarmonyLib;
using Hazel;
using InnerNet;
using TownOfHostL.Core.Modes;
using UnityEngine;

namespace TownOfHostL.Modules.Net;

public static class InfoAlias
{
    const string Tag = "InfoAlias";
    static readonly Dictionary<int, Dictionary<uint, uint>> seers = new();
    static int aliasCount;
    static readonly Dictionary<(int seer, uint real), float> lastChange = new();
    public const float Gap = 2f;
    static bool inner;
#if DEBUG
    public static bool RewriteEnabled = true;
#else
    const bool RewriteEnabled = true;
#endif

    public static bool Any => seers.Count > 0;

    public static bool IsHidden(int seer, NetworkedPlayerInfo d)
        => d != null && seers.TryGetValue(seer, out var m) && m.TryGetValue(d.NetId, out var a) && a == 0;

    public static uint NetIdFor(int seer, NetworkedPlayerInfo d)
    {
        if (d == null) return 0;
        if (seers.TryGetValue(seer, out var m) && m.TryGetValue(d.NetId, out var a)) return a;
        return d.NetId;
    }

    public static bool CanChange(int seer, NetworkedPlayerInfo d)
        => d != null && (!lastChange.TryGetValue((seer, d.NetId), out var t) || Time.realtimeSinceStartup - t >= Gap);

    public static bool WriteHide(MessageWriter w, int seer, NetworkedPlayerInfo d)
    {
        if (!Allowed(seer, d) || IsHidden(seer, d) || !CanChange(seer, d)) return false;
        var cur = NetIdFor(seer, d);
        w.StartMessage(5);
        w.WritePacked(cur);
        w.EndMessage();
        Set(seer, d.NetId, 0);
        return true;
    }

    public static bool WriteShow(MessageWriter w, int seer, NetworkedPlayerInfo d, bool force = false)
    {
        if (!Allowed(seer, d) || !IsHidden(seer, d) || !force && !CanChange(seer, d)) return false;
        var id = WriteTempSpawn(w, d);
        Set(seer, d.NetId, id);
        return true;
    }

    public static bool HasHidden(int seer)
    {
        if (!seers.TryGetValue(seer, out var m)) return false;
        foreach (var a in m.Values) if (a == 0) return true;
        return false;
    }

    public static uint WriteTempSpawn(MessageWriter w, NetworkedPlayerInfo d)
    {
        var id = AmongUsClient.Instance.NetIdCnt++;
        var dirty = d.DirtyBits;
        try
        {
            w.StartMessage(4);
            w.WritePacked(d.SpawnId);
            w.WritePacked(-2);
            w.Write((byte)0);
            w.WritePacked(1);
            w.WritePacked(id);
            w.StartMessage(1);
            d.Serialize(w, true);
            w.EndMessage();
            w.EndMessage();
        }
        finally { d.DirtyBits = dirty; }
        return id;
    }

    public static void WriteDespawn(MessageWriter w, uint id)
    {
        w.StartMessage(5);
        w.WritePacked(id);
        w.EndMessage();
    }

    public static void WriteScene(MessageWriter w)
    {
        w.StartMessage(6);
        w.WritePacked(AmongUsClient.Instance.ClientId);
        w.Write("OnlineGame");
        w.EndMessage();
    }

    /// イントロが始まらずに暗転した (2026-12-18 実機)。客の CoSetRole は PlayerInfo が手元に来るまで待つので、生成と同じパケットでよい
    public static void WriteRole(MessageWriter w, NetworkedPlayerInfo d, PlayerControl seer)
    {
        var pc = d?.Object;
        if (pc == null || seer == null) return;
        w.StartMessage(2);
        w.WritePacked(pc.NetId);
        w.Write((byte)RpcCalls.SetRole); // 画面の表は変わらない (作り直す前にその客の画面に出ていた役職を戻すだけ)
        w.Write((ushort)RoleView.Screen(pc, seer));
        w.Write(true);
        w.EndMessage();
    }

    public static MessageWriter Begin(int seer)
    {
        var w = MessageWriter.Get(SendOption.Reliable);
        w.StartMessage(6);
        w.Write(AmongUsClient.Instance.GameId);
        w.WritePacked(seer);
        return w;
    }

    public static void Finish(MessageWriter w)
    {
        try
        {
            w.EndMessage();
            AmongUsClient.Instance.SendOrDisconnect(w);
        }
        finally { w.Recycle(); }
    }

    public static bool Hide(PlayerControl seer, NetworkedPlayerInfo d)
    {
        var cid = seer != null ? seer.GetClientId() : -1;
        if (cid < 0) return false;
        var w = Begin(cid);
        if (!WriteHide(w, cid, d)) { w.Recycle(); return false; }
        Finish(w);
        return true;
    }

    public static bool Show(PlayerControl seer, NetworkedPlayerInfo d)
    {
        var cid = seer != null ? seer.GetClientId() : -1;
        if (cid < 0) return false;
        var w = Begin(cid);
        if (!WriteShow(w, cid, d)) { w.Recycle(); return false; }
        WriteScene(w);
        WriteRole(w, d, seer);
        Finish(w);
        return true;
    }

    static bool Allowed(int seer, NetworkedPlayerInfo d)
    {
        var client = AmongUsClient.Instance;
        if (!client || !client.AmHost || d == null || seer < 0 || seer == client.ClientId) return false;
        if (d.ClientId == seer) return false;
        return d.ClientId != client.ClientId;
    }

    static void Set(int seer, uint real, uint now)
    {
        if (!seers.TryGetValue(seer, out var m)) seers[seer] = m = new();
        if (m.TryGetValue(real, out var old) && old != 0 && old != real) aliasCount--;
        if (now != real)
        {
            m[real] = now;
            if (now != 0) aliasCount++;
        }
        else m.Remove(real);
        if (m.Count == 0) seers.Remove(seer);
        lastChange[(seer, real)] = Time.realtimeSinceStartup;
    }

    public static void ForgetSeer(int seer)
    {
        if (!seers.TryGetValue(seer, out var m)) return;
        foreach (var a in m.Values) if (a != 0) aliasCount--;
        seers.Remove(seer);
        var stale = new List<(int, uint)>();
        foreach (var k in lastChange.Keys) if (k.seer == seer) stale.Add(k);
        foreach (var k in stale) lastChange.Remove(k);
    }

    static void ForgetTarget(uint real)
    {
        var empty = new List<int>();
        foreach (var (seer, m) in seers)
        {
            if (!m.TryGetValue(real, out var a)) continue;
            if (a != 0) aliasCount--;
            m.Remove(real);
            lastChange.Remove((seer, real));
            if (m.Count == 0) empty.Add(seer);
        }
        foreach (var s in empty) seers.Remove(s);
    }

    public static void Reset()
    {
        seers.Clear();
        lastChange.Clear();
        aliasCount = 0;
    }

    public static string Describe()
    {
        var sb = new System.Text.StringBuilder();
        sb.Append($"aliases={aliasCount} rewrite={RewriteEnabled}");

        foreach (var (seer, m) in seers)
        {
            sb.Append($" | cid{seer}:");
            foreach (var (real, a) in m) sb.Append($" {real}->{(a == 0 ? "hidden" : a.ToString())}");
        }
        return sb.ToString();
    }

    struct Child { public int Start, End, NetPos, NetLen; public byte Tag; public uint NetId; }

    ///   写しを別のパケットにすると付け替えた客の手元で戻しが先に効き、イントロが始まらずに暗転した (2026-12-18 実機)
    public static bool Process(InnerNetClient client, MessageWriter msg)
    {
        if (inner || seers.Count == 0 || msg.SendOption == SendOption.None) return false;
        byte[] buf;
        try { buf = msg.ToByteArray(false); }
        catch { return false; }
        List<uint> despawned = null;
        var need = false;
        var pos = 0;
        while (pos + 3 <= buf.Length)
        {
            int len = buf[pos] | buf[pos + 1] << 8;
            var tag = buf[pos + 2];
            int start = pos + 3, end = start + len;
            if (end > buf.Length) return false;
            if (tag is 5 or 6)
            {
                var p = start + 4;
                var target = -1;
                if (tag == 6)
                {
                    if (!ReadPacked(buf, ref p, end, out var t)) return false;
                    target = (int)t;
                }
                while (p + 3 <= end)
                {
                    var c = ReadChild(buf, p);
                    if (c.End > end) return false;
                    if (c.NetLen > 0)
                    {
                        if (tag == 5)
                        {
                            if (c.Tag == 5) (despawned ??= new()).Add(c.NetId);
                            if (AliasedAnywhere(c.NetId)) need = true;
                        }
                        else if (AliasFor(target, c.NetId) != 0) need = true;
                    }
                    p = c.End;
                }
            }
            pos = end;
        }
        if (!need || !RewriteEnabled)
        {
            if (despawned != null) foreach (var r in despawned) ForgetTarget(r);
            return false;
        }

        var handled = false;
        inner = true;
        try
        {
            pos = 0;
            while (pos + 3 <= buf.Length)
            {
                int len = buf[pos] | buf[pos + 1] << 8;
                var tag = buf[pos + 2];
                int start = pos + 3, end = start + len;
                var p = start + 4;
                if (tag == 5) SendBroadcast(client, msg.SendOption, buf, start, end);
                else if (tag == 6 && ReadPacked(buf, ref p, end, out var t) && seers.ContainsKey((int)t))
                {
                    var w = MessageWriter.Get(msg.SendOption);
                    try
                    {
                        w.StartMessage(6);
                        w.Write(Slice(buf, start, p - start));
                        WriteChildren(w, buf, p, end, (int)t);
                        w.EndMessage();
                        client.SendOrDisconnect(w);
                    }
                    finally { w.Recycle(); }
                }
                else SendRaw(client, msg.SendOption, buf, pos, end);
                pos = end;
            }
            handled = true;
        }
        catch (Exception ex) { Logger.Exception(ex, Tag); }
        finally { inner = false; }
        if (despawned != null) foreach (var r in despawned) ForgetTarget(r);
        return handled;
    }

    const int PackPerEnvelope = 10;
    const int PackBytes = 800;

    static void SendBroadcast(InnerNetClient client, SendOption option, byte[] buf, int start, int end)
    {
        var aliased = false;
        var other = false;
        HashSet<uint> infos = null;
        for (var p = start + 4; p + 3 <= end;)
        {
            var c = ReadChild(buf, p);
            if (c.NetLen > 0 && AliasedAnywhere(c.NetId)) aliased = true;
            else
            {
                if (infos == null)
                {
                    infos = new();
                    foreach (var d in GameData.Instance.AllPlayers) if (d != null) infos.Add(d.NetId);
                }
                if (c.NetLen == 0 || !infos.Contains(c.NetId)) other = true;
            }
            p = c.End;
        }
        if (!aliased)
        {
            SendRaw(client, option, buf, start - 3, end);
            return;
        }
        if (!other)
        {
            SendRaw(client, option, buf, start - 3, end);
            foreach (var seer in seers.Keys)
            {
                var w = Begin(seer);
                var wrote = false;
                for (var p = start + 4; p + 3 <= end;)
                {
                    var c = ReadChild(buf, p);
                    var a = c.NetLen > 0 ? AliasFor(seer, c.NetId) : 0;
                    if (a != 0) { WriteRewritten(w, buf, c, a); wrote = true; }
                    p = c.End;
                }
                if (wrote) Finish(w);
                else w.Recycle();
            }
            return;
        }
        var gameId = AmongUsClient.Instance.GameId;
        if (AmongUsClient.Instance.NetworkMode == NetworkModes.LocalGame || end - start > PackBytes - 100)
        {
            foreach (var cd in AmongUsClient.Instance.allClients)
            {
                if (cd == null || cd.Id == AmongUsClient.Instance.ClientId) continue;
                var w = Begin(cd.Id);
                WriteChildren(w, buf, start + 4, end, cd.Id);
                Finish(w);
            }
            return;
        }
        MessageWriter pack = null;
        var packed = 0;
        void Flush()
        {
            if (pack == null) return;
            pack.EndMessage();
            client.SendOrDisconnect(pack);
            pack.Recycle();
            pack = null;
            packed = 0;
        }
        foreach (var cd in AmongUsClient.Instance.allClients)
        {
            if (cd == null || cd.Id == AmongUsClient.Instance.ClientId) continue;
            if (pack != null && (packed >= PackPerEnvelope || pack.Length + (end - start) + 16 > PackBytes)) Flush();
            if (pack == null)
            {
                pack = MessageWriter.Get(option);
                pack.StartMessage(26);
                pack.WritePacked(gameId);
            }
            pack.StartMessage(6);
            pack.Write(gameId);
            pack.WritePacked(cd.Id);
            WriteChildren(pack, buf, start + 4, end, cd.Id);
            pack.EndMessage();
            packed++;
        }
        Flush();
    }

    static void WriteChildren(MessageWriter w, byte[] buf, int p, int end, int seer)
    {
        while (p + 3 <= end)
        {
            var c = ReadChild(buf, p);
            var a = c.NetLen > 0 ? AliasFor(seer, c.NetId) : 0;
            if (a != 0) WriteRewritten(w, buf, c, a);
            else w.Write(Slice(buf, p, c.End - p));
            p = c.End;
        }
    }

    static void SendRaw(InnerNetClient client, SendOption option, byte[] buf, int from, int to)
    {
        var w = MessageWriter.Get(option);
        try
        {
            w.Write(Slice(buf, from, to - from));
            client.SendOrDisconnect(w);
        }
        finally { w.Recycle(); }
    }

    static uint AliasFor(int seer, uint real)
        => seers.TryGetValue(seer, out var m) && m.TryGetValue(real, out var a) ? a : 0;

    static bool AliasedAnywhere(uint real)
    {
        foreach (var m in seers.Values)
            if (m.TryGetValue(real, out var a) && a != 0) return true;
        return false;
    }

    static Child ReadChild(byte[] buf, int p)
    {
        var c = new Child { Start = p, Tag = buf[p + 2] };
        c.End = p + 3 + (buf[p] | buf[p + 1] << 8);
        if (c.Tag is 1 or 2 or 5)
        {
            var q = p + 3;
            if (ReadPacked(buf, ref q, c.End, out var id)) { c.NetId = id; c.NetPos = p + 3; c.NetLen = q - (p + 3); }
        }
        return c;
    }

    static void WriteRewritten(MessageWriter w, byte[] buf, Child c, uint alias)
    {
        w.StartMessage(c.Tag);
        w.WritePacked(alias);
        var rest = c.End - (c.NetPos + c.NetLen);
        if (rest > 0) w.Write(Slice(buf, c.NetPos + c.NetLen, rest));
        w.EndMessage();
    }

    static byte[] Slice(byte[] buf, int start, int len)
    {
        var b = new byte[len];
        Buffer.BlockCopy(buf, start, b, 0, len);
        return b;
    }

    static bool ReadPacked(byte[] buf, ref int p, int end, out uint value)
    {
        value = 0;
        var shift = 0;
        while (p < end && shift < 35)
        {
            var b = buf[p++];
            value |= (uint)(b & 0x7f) << shift;
            if ((b & 0x80) == 0) return true;
            shift += 7;
        }
        return false;
    }

    [PatchBundle(PatchBundles.Core)]
    [HarmonyPatch(typeof(AmongUsClient), nameof(AmongUsClient.OnPlayerLeft))]
    static class LeftPatch
    {
        public static void Postfix([HarmonyArgument(0)] ClientData data)
        {
            if (data != null) ForgetSeer(data.Id);
        }
    }

    [PatchBundle(PatchBundles.Core)]
    [HarmonyPatch(typeof(InnerNetClient), nameof(InnerNetClient.DisconnectInternal))]
    static class DisconnectPatch
    {
        public static void Postfix() => Reset();
    }
}
