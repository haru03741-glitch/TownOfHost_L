using System;
using System.Collections.Generic;
using HarmonyLib;
using Hazel;
using InnerNet;
using TownOfHostL.Core.Modes;
using UnityEngine;

namespace TownOfHostL.Modules.Net;

/// <summary>
/// 見る人ごとの PlayerInfo の netId (ホストのみ・MOD の無い人にも効く)。
/// 1 人の客の画面からだけ、ある人の PlayerInfo を消す (Despawn) と、その客の手元ではその人の Data が無くなり、
/// 書き込みが出なくなる (体は生きたまま歩く)。消した netId は、その客が部屋を出るまで手元の DestroyedObjects に残って戻らないので、
/// 戻す時はその客にだけ新しい netId で生成し直し、以後その客宛ての送信の中の本物の netId をすべて新しい netId へ書き換える。
///
/// 本編の機械語で確かめたこと (2026.12.1):
/// ・ホストの送信は全部 InnerNetClient.SendOrDisconnect を通る。ここ (送信の関所 SendGuardPatch の頭) で書き換える
/// ・NetworkedPlayerInfo の RPC は SetTasks だけ。Data は差分でなく毎回まるごとの状態
/// ・Despawn を受けた客は、知らない netId でも DestroyedObjects に入れる。そこにある netId の生成と Data・RPC は黙って捨てる
/// ・客の DestroyedObjects は部屋を出る時にしか空にならない。一方ホストは試合の後のロビー戻りで全員の PlayerInfo を新しい netId で
///   作り直す (Despawn を全員へ配る) ので、付け替えはロビー 1 回と試合 1 回で終わる (関所が Despawn を見て表から消す)
/// ・客の手元の他人の役職の部品 (Data.Role) は SetRole を受けた時にしか作られない。生成し直した PlayerInfo には同じパケットで SetRole を送る
/// ・試合の開始では、客の CoSetRole が「全員の Data が生きていて、役職付きか Disconnected」の時だけイントロを始める。
///   付け替えた客の手元でもこの順を崩さないよう、順に意味がある全員宛ての束はまとめの包み (26) で客ごとに送る
/// ・消した PlayerInfo は GameData.AllPlayers に壊れたまま残り、同じ PlayerId を引くと先に当たる。誰かの SceneChange を受けた客が
///   RemoveDisconnectedPlayers で抜くので、戻す時は生成と一緒にホストの SceneChange を送る
///
/// 全員宛て (GameData 5) は客ごとに中身を変えられない。PlayerInfo 宛てだけの束はそのまま流し (付け替えた客は本物の netId 宛てを黙って捨てる)、
/// 付け替えた客にだけ書き換えた写しを宛先指定 (GameData 6) で足す。ほかの物も入った束は客ごとにばらしてまとめの包みで送る (<see cref="Process"/>)。
/// 新しいホストはこの表を知らないので、ホストが抜けた後は付け替えた客にその人の更新が届かない。
/// </summary>
public static class InfoAlias
{
    const string Tag = "InfoAlias";
    // 見る人 (ClientId) → 本物の netId → その人の手元の netId (0 = 手元に無い)
    static readonly Dictionary<int, Dictionary<uint, uint>> seers = new();
    // 付け替え先がある組の数 (関所の早道)
    static int aliasCount;
    // 組ごとの最後の付け替えの時刻。隠しと戻しが続くと Despawn と生成の届く順が入れ替わり、壊れた古い要素が並びに残るので間をあける
    static readonly Dictionary<(int seer, uint real), float> lastChange = new();
    /// <summary>同じ組の隠しと戻しの間 (秒)</summary>
    public const float Gap = 2f;
    // 書き換えた写しを送っている間 (関所に戻ってきた分を見ない)
    static bool inner;
#if DEBUG
    /// <summary>試験: 書き換えを止める (付け替えだけの時に何が起きるかを見る)</summary>
    public static bool RewriteEnabled = true;
#else
    const bool RewriteEnabled = true;
#endif

    /// <summary>表に何かある (関所で送信を読む)</summary>
    public static bool Any => seers.Count > 0;

    /// <summary>seer の手元で d が無い (隠している)</summary>
    public static bool IsHidden(int seer, NetworkedPlayerInfo d)
        => d != null && seers.TryGetValue(seer, out var m) && m.TryGetValue(d.NetId, out var a) && a == 0;

    /// <summary>seer の手元の d の netId (無ければ 0)</summary>
    public static uint NetIdFor(int seer, NetworkedPlayerInfo d)
    {
        if (d == null) return 0;
        if (seers.TryGetValue(seer, out var m) && m.TryGetValue(d.NetId, out var a)) return a;
        return d.NetId;
    }

    /// <summary>この組を今付け替えてよいか (前の付け替えから <see cref="Gap"/> 秒たった)</summary>
    public static bool CanChange(int seer, NetworkedPlayerInfo d)
        => d != null && (!lastChange.TryGetValue((seer, d.NetId), out var t) || Time.realtimeSinceStartup - t >= Gap);

    /// <summary>
    /// seer の手元から d を消す Despawn を w (seer 宛ての GameData 6 の中) に書く。書いたら true。
    /// 既に隠している・間をあけている途中・ホスト自身の分は書かない
    /// </summary>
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

    /// <summary>
    /// seer の手元へ d を新しい netId で生成し直す Spawn を w (seer 宛ての GameData 6 の中) に書く。書いたら true。
    /// 同じパケットの後ろに <see cref="WriteScene"/> を 1 回と、戻した人ごとの <see cref="WriteRole"/> を書くこと
    /// </summary>
    /// force なら前の隠しからの間を待たない (試合を始める直前。隠したまま試合に入るよりはよい)
    public static bool WriteShow(MessageWriter w, int seer, NetworkedPlayerInfo d, bool force = false)
    {
        if (!Allowed(seer, d) || !IsHidden(seer, d) || !force && !CanChange(seer, d)) return false;
        var id = WriteTempSpawn(w, d);
        Set(seer, d.NetId, id);
        return true;
    }

    /// <summary>seer の手元に隠している人がいる</summary>
    public static bool HasHidden(int seer)
    {
        if (!seers.TryGetValue(seer, out var m)) return false;
        foreach (var a in m.Values) if (a == 0) return true;
        return false;
    }

    /// <summary>
    /// d を新しい netId で生成する Spawn を w に書き、その netId を返す (表には載せない)。
    /// 同じパケットの後ろに <see cref="WriteScene"/>・見せたい物 (書き込みなど)・<see cref="WriteDespawn"/> を置くと、
    /// その間だけ d が客の手元に戻る (隠している人の普通の書き込みを送り直す時に使う)
    /// </summary>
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

    /// <summary>ホストの SceneChange (受けた客が RemoveDisconnectedPlayers で壊れた PlayerInfo を並びから抜く)</summary>
    public static void WriteScene(MessageWriter w)
    {
        w.StartMessage(6);
        w.WritePacked(AmongUsClient.Instance.ClientId);
        w.Write("OnlineGame");
        w.EndMessage();
    }

    /// <summary>
    /// 生成し直した PlayerInfo に役職の部品を付ける SetRole を書く (<see cref="WriteScene"/> の後に)。
    /// 客の手元の他人の役職の部品 (Data.Role) は SetRole を受けた時にしか作られず、試合の始めには他人の SetRole が来ないので、
    /// 生成し直した PlayerInfo は役職の部品が無いまま試合に入る。そのままだとタスクの配り (CoSetTasks) が落ち、
    /// イントロが始まらずに暗転した (2026-12-18 実機)。客の CoSetRole は PlayerInfo が手元に来るまで待つので、生成と同じパケットでよい
    /// </summary>
    public static void WriteRole(MessageWriter w, NetworkedPlayerInfo d, PlayerControl seer)
    {
        var pc = d?.Object;
        if (pc == null || seer == null) return;
        w.StartMessage(2);
        w.WritePacked(pc.NetId);
        w.Write((byte)RpcCalls.SetRole); // 画面の表は変わらない (作り直す前にその客の画面に出ていた役職を戻すだけ)
        // ホストの手元の役職でなく、その客の画面に出ていた役職を送る (客ごとに見せ方を変えている人の本当の役職を漏らさない)
        w.Write((ushort)RoleView.Screen(pc, seer));
        w.Write(true);
        w.EndMessage();
    }

    /// <summary>seer 宛ての GameData 6 を開く</summary>
    public static MessageWriter Begin(int seer)
    {
        var w = MessageWriter.Get(SendOption.Reliable);
        w.StartMessage(6);
        w.Write(AmongUsClient.Instance.GameId);
        w.WritePacked(seer);
        return w;
    }

    /// <summary>閉じて送り、返す</summary>
    public static void Finish(MessageWriter w)
    {
        try
        {
            w.EndMessage();
            AmongUsClient.Instance.SendOrDisconnect(w);
        }
        finally { w.Recycle(); }
    }

    /// <summary>1 組だけ隠して送る。送ったら true</summary>
    public static bool Hide(PlayerControl seer, NetworkedPlayerInfo d)
    {
        var cid = seer != null ? seer.GetClientId() : -1;
        if (cid < 0) return false;
        var w = Begin(cid);
        if (!WriteHide(w, cid, d)) { w.Recycle(); return false; }
        Finish(w);
        return true;
    }

    /// <summary>1 組だけ戻して送る。送ったら true</summary>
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
        // 見る人自身の PlayerInfo は付け替えない (付け替えられた本人は新しい PlayerInfo を自分の物として登録せず、開始で切られる 2026-12-18)
        if (d.ClientId == seer) return false;
        // ホストの PlayerInfo は付け替えない (借りて送る仕組みが本物の netId を直に書く)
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

    /// <summary>見る人が抜けた (入り直すと新しい接続で全部が本物で届く)</summary>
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

    // ---- 関所 ----

    struct Child { public int Start, End, NetPos, NetLen; public byte Tag; public uint NetId; }

    /// <summary>
    /// 送信の関所から呼ぶ。付け替えた客へ届くべき本物の netId を見つけたら、組み立て直した物を元の代わりに送り、true を返す
    /// (呼び元は元を送らない)。組み立て直した物は、根 (GameData 5 / 6 / 26) を 1 つずつ別のパケットで送る。
    /// 1 つのパケットに根を 2 つ以上並べると (5 と 6・5 と 5・6 と 6)、公式サーバーはホストを Hacking で切る (2026-12-18 実機)。
    /// ・全員宛て (5) の子が PlayerInfo 宛てだけなら、元はそのまま流し、付け替えた客へ書き換えた子の写しを宛先指定 (6) で足す。
    ///   PlayerInfo ごとに独立した中身なので、写しが前後しても困らない
    /// ・全員宛てに PlayerInfo 以外への子 (役職の RPC など) も入っている時は、客ごとの宛先指定にばらしてまとめの包み (26) に詰める。
    ///   試合の開始の待ちは「全員を Disconnected にした PlayerInfo・ホストの SetRole・戻し」の順に意味があり、
    ///   写しを別のパケットにすると付け替えた客の手元で戻しが先に効き、イントロが始まらずに暗転した (2026-12-18 実機)
    /// ・宛先指定 (6) は、その客の付け替え先へ書き換える
    /// </summary>
    public static bool Process(InnerNetClient client, MessageWriter msg)
    {
        if (inner || seers.Count == 0 || msg.SendOption == SendOption.None) return false;
        byte[] buf;
        try { buf = msg.ToByteArray(false); }
        catch { return false; }
        // まず読むだけ: 書き換えの要る所が無ければ、何も作らない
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

    // まとめの包み 1 つに詰める客の数・長さの目安 (本編の詰める上限は 10 + 2 × 客の数・1 パケットは 1200 バイトまで)
    const int PackPerEnvelope = 10;
    const int PackBytes = 800;

    /// <summary>全員宛て (start〜end が中身) を送る</summary>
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
            // PlayerInfo 宛てだけ: 元をそのまま流し、付け替えた客ごとに書き換えた写しを足す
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
        // 順に意味がある束: 客ごとの宛先指定にばらし、まとめの包みに詰める
        var gameId = AmongUsClient.Instance.GameId;
        // ローカルの部屋のサーバーは包み (26) を中継しない。1 人分が長い束も包まない (包みは関所で分けられず、1150 バイトを超えると捨てられる)。
        // その時は客ごとの宛先指定を 1 通ずつ送る (長い物は関所が子の境界で分ける)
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
            // 1 人分は中身とほぼ同じ長さ。次の 1 人分を足すと目安を超えるなら先に送る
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

    /// <summary>子を書く。seer の付け替え先がある子は書き換える</summary>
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
        // 頭に対象の netId を持つ子: Data (1)・RPC (2)・Despawn (5)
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
