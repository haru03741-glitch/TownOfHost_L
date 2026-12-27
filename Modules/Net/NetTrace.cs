using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using HarmonyLib;
using Hazel;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using InnerNet;
using TownOfHostL.Core;
using TownOfHostL.Core.Modes;
using UnityEngine;

namespace TownOfHostL.Modules.Net;

/// <summary>
/// 直前の通信の控え (ホストのみ)。いつもは手元に覚えておくだけで、暗転・切断・キックなどの出来事があった時に、その直前の分をログへ 1 回で書く。
/// ・送った物: パケットごとの時刻・宛先・長さ・中身の種類と対象 (誰の名前か・誰の PlayerInfo か)。1 秒に 1 人へ届く Reliable の本数も出す
/// ・受けた物: 客ごとに、最後に何かが届いた時刻・最後の位置・最後の RPC。位置は多いので控えには入れず、時刻だけを覚える
/// ・ほか: 開始の時の Ready が届いた時刻・試合の途中で抜けた人の最後の様子・ホストの画面の引っかかり・Ping の移り変わり
/// MOD なしのクライアントの画面の中の事 (例外など) は、ホストには届かないので分からない。
/// パケットの中身は見出し (タグ・netId・RPC の番号) だけを読み、名前やフレンドコードなどの中身は控えない。
/// </summary>
public static class NetTrace
{
    const string Tag = "NetTrace";
    // 書き出す長さ (秒) と、並べるパケットの数
    const float DumpSeconds = 15f;
    const int DumpLines = 80;
    // 続けて起きた出来事 (全員への /bo など) では、最初の 1 回だけ書く
    const float DumpGap = 5f;
    // 1 フレームがこれより長く空いたら書く
    const float StallSeconds = 1f;
    const int PingWarn = 600;
    // 試合のタスクの間に、鯖からの受信がこれより長く途切れたら、戻った時に書く。
    // 本編の客は鯖から生存確認の返事が 6 回続けて来ないと自分から切るので、全員が一度に抜けた時に鯖の側の止まりと見分ける。
    // 生きている人が少なく全員が止まっているだけでも空くので、その時の生きている客の数も書く
    const float InboundGapSeconds = 5f;
    static float lastInbound = -1f;

    // ===== 控え =====

    enum What : byte { Packet, Data, Rpc, Spawn, Despawn, Scene, Ready, Other }
    const int All = -1, Server = -9;

    struct Record
    {
        public float At;
        public int Peer;       // 宛先 (送信) か持ち主 (受信) の客 ID。All = 全員・Server = 鯖への連絡か持ち主の分からない物
        public uint NetId;     // Packet の時は Reliable なら 1
        public int Bytes;
        public What Kind;
        public byte Code;      // RPC の番号・そのほかのタグ
        public bool In;
    }

    static readonly Record[] ring = new Record[4096];
    static int head, count;

    static void Push(in Record r)
    {
        ring[head] = r;
        head = (head + 1) & (ring.Length - 1);
        if (count < ring.Length) count++;
    }

    sealed class Peer
    {
        public string Name = "?";
        public float JoinedAt, LastAny = -1f, LastMove = -1f, LastRpc = -1f, ReadyAt = -1f;
        public byte LastRpcCode;
    }
    static readonly Dictionary<int, Peer> peers = new();
    static int roomId = int.MinValue;

    static Peer PeerOf(int clientId)
    {
        if (!peers.TryGetValue(clientId, out var p)) peers[clientId] = p = new Peer { JoinedAt = Time.realtimeSinceStartup };
        return p;
    }

    // ===== netId の持ち主 =====

    enum Part : byte { Other, Move }
    static readonly Dictionary<uint, (int Owner, Part Part)> owners = new();
    // 消えた物の名前も書き出しで分かるよう、部屋にいる間は残す
    static readonly Dictionary<uint, string> labels = new();
    static float refreshedAt = -100f;

    static (int Owner, Part Part) OwnerOf(uint netId, float now)
    {
        if (now - refreshedAt > 5f) Refresh(now);
        if (owners.TryGetValue(netId, out var o)) return o;
        if (now - refreshedAt > 0.5f)
        {
            Refresh(now);
            if (owners.TryGetValue(netId, out o)) return o;
        }
        return (Server, Part.Other);
    }

    static void Refresh(float now)
    {
        refreshedAt = now;
        EnsureRoom();
        owners.Clear();
        int me = AmongUsClient.Instance.ClientId;
        void Put(InnerNetObject obj, string label, Part part = Part.Other, bool shared = false)
        {
            if (!obj) return;
            uint id = obj.NetId;
            // ホストの物へ届く RPC は客の誰かが送った物で、誰かは分からない
            owners[id] = (shared || obj.OwnerId == me ? Server : obj.OwnerId, part);
            labels[id] = label;
        }
        foreach (var pc in PlayerControl.AllPlayerControls)
        {
            if (!pc) continue;
            var data = pc.Data;
            // ホストの名前には役職などの飾りの行が付く。抜けた人の体はホストが引き取るので、ホストかは持ち主でなく手元の体かで見る
            string name = CustomNetObject.Is(pc) ? $"CNO{pc.PlayerId}" : pc.AmOwner && pc == PlayerControl.LocalPlayer ? "ホスト" : Plain(data ? data.PlayerName : null) ?? $"#{pc.PlayerId}";
            Put(pc, name);
            Put(pc.NetTransform, name + "の位置", Part.Move);
            Put(pc.MyPhysics, name + "の動き");
            if (data) Put(data, name + "のPlayerInfo", shared: true);
            if (!CustomNetObject.Is(pc) && data && pc.OwnerId != me && peers.TryGetValue(pc.OwnerId, out var peer)) peer.Name = name;
        }
        // 持ち主はホストだが、客も RPC を送ってくる物 (投票・サボタージュなど)。誰が送ったかは分からない
        Put(ShipStatus.Instance, "マップ", shared: true);
        Put(MeetingHud.Instance, "会議", shared: true);
        Put(LobbyBehaviour.Instance, "ロビー", shared: true);
        Put(GameManager.Instance, "GameManager", shared: true);
    }

    /// <summary>名前に付けた飾り (色・役職名の行) を外した、その人の名前</summary>
    internal static string Plain(string name)
    {
        if (string.IsNullOrEmpty(name)) return null;
        if (name.Contains('<')) name = name.RemoveHtmlTags();
        if (name.AsSpan().IndexOfAny('\r', '\n') >= 0) name = name.Replace("\r", "").Replace("\n", "/");
        return name.Length > 24 ? name.Substring(0, 24) : name;
    }

    // netId と客の控えは部屋ごとの物
    static void EnsureRoom()
    {
        int id = AmongUsClient.Instance ? AmongUsClient.Instance.GameId : 0;
        if (id == roomId) return;
        roomId = id;
        owners.Clear();
        labels.Clear();
        peers.Clear();
        head = count = pingHead = 0;
    }

    static bool Hosting => AmongUsClient.Instance && AmongUsClient.Instance.AmHost;

    // ===== 送る・受ける (どちらもパケットごとに通るので、文字列や写しを作らない) =====

    /// <summary>SendGuardPatch から、送る前の全パケットで呼ぶ</summary>
    public static void RecordSend(MessageWriter msg)
    {
        try
        {
            if (!Hosting) return;
            var buf = msg.Buffer;
            bool reliable = msg.SendOption == SendOption.Reliable;
            Walk(buf, reliable ? 3 : 1, Math.Min(msg.Length, buf.Length), reliable, false);
        }
        catch (Exception ex) { Logger.Exception(ex, Tag); }
    }

    [PatchBundle(PatchBundles.Core)]
    [HarmonyPatch(typeof(InnerNetClient), "HandleMessage")]
    static class ReceivePatch
    {
        static void Prefix([HarmonyArgument(0)] MessageReader reader, [HarmonyArgument(1)] SendOption sendOption)
        {
            try
            {
                if (!Hosting || reader == null) return;
                NoteInbound();
                int start = reader.Offset;
                Root(reader.Buffer, reader.Tag, start, start + reader.Length, sendOption == SendOption.Reliable, true);
            }
            catch (Exception ex) { Logger.Exception(ex, Tag); }
        }
    }

    static void NoteInbound()
    {
        float now = Time.realtimeSinceStartup;
        // 会議・追放・イントロ・エアシップの湧く場所選びでは誰も何も送らない間が普通にあるので、タスクの間だけで測る
        if (!GameStates.IsInTask || ExileController.Instance != null
            || Main.IntroEndTime == DateTime.MinValue || (DateTime.Now - Main.IntroEndTime).TotalSeconds < 20)
        {
            lastInbound = -1f;
            return;
        }
        float gap = now - lastInbound;
        // 画面が止まっていた間の空きは、そちらの行 (ホストの画面が止まっていた) で書く
        if (lastInbound >= 0f && gap >= InboundGapSeconds && now - lastFrame < gap - 1f)
            Logger.Warn($"鯖からの受信が {gap:F1} 秒途切れていた (この間もホストの画面は動いていた・生きているプレイヤー {AliveClients()} 人・今の Ping {AmongUsClient.Instance.Ping}ms・直前の 10 秒: {PingText(10)})", Tag);
        lastInbound = now;
    }

    static int AliveClients()
    {
        int n = 0;
        foreach (var pc in Main.AllAlivePlayerControls) if (!pc.AmOwner) n++;
        return n;
    }

    static void Walk(Il2CppStructArray<byte> buf, int pos, int total, bool reliable, bool incoming)
    {
        while (pos + 3 <= total)
        {
            int body = pos + 3, end = Math.Min(body + (buf[pos] | (buf[pos + 1] << 8)), total);
            Root(buf, buf[pos + 2], body, end, reliable, incoming);
            pos = end;
        }
    }

    // [タグ] の中身。GameData(5)/GameDataTo(6) は [ゲーム ID i32][(6 なら) 宛先 packed] の後に [長さ u16][タグ u8][中身]… が並ぶ
    static void Root(Il2CppStructArray<byte> buf, byte tag, int p, int end, bool reliable, bool incoming)
    {
        float now = Time.realtimeSinceStartup;
        bool gameData = tag is 5 or 6;
        int dest = gameData ? All : Server;
        int start = p;
        if (gameData)
        {
            p += 4;
            if (tag == 6) dest = (int)ReadPacked(buf, ref p, end);
        }
        // 受けた側は持ち主の分かる物だけを後で足すので、見出しは送った時だけ
        if (!incoming) Push(new Record { At = now, Peer = dest, Bytes = end - start + 3, Kind = What.Packet, NetId = reliable ? 1u : 0u });
        if (!gameData)
        {
            Push(new Record { At = now, Peer = Server, Bytes = end - start, Kind = What.Other, Code = tag, In = incoming });
            return;
        }
        while (p + 3 <= end)
        {
            int len = buf[p] | (buf[p + 1] << 8);
            byte kind = buf[p + 2];
            int q = p + 3, next = Math.Min(q + len, end);
            Child(buf, kind, q, next, dest, now, incoming);
            p = next;
        }
    }

    static void Child(Il2CppStructArray<byte> buf, byte tag, int p, int end, int dest, float now, bool incoming)
    {
        var r = new Record { At = now, Peer = dest, Bytes = end - p, In = incoming, Code = tag };
        switch (tag)
        {
            case 1:
            case 2:
                r.NetId = ReadPacked(buf, ref p, end);
                r.Kind = tag == 1 ? What.Data : What.Rpc;
                if (tag == 2) r.Code = p < end ? buf[p] : (byte)255;
                var (owner, part) = OwnerOf(r.NetId, now);
                if (incoming)
                {
                    r.Peer = owner;
                    if (owner >= 0)
                    {
                        var peer = PeerOf(owner);
                        peer.LastAny = now;
                        if (tag == 2) { peer.LastRpc = now; peer.LastRpcCode = r.Code; }
                        else if (part == Part.Move) peer.LastMove = now;
                    }
                }
                // 位置は 1 秒に何十個も通るので控えない
                if (tag == 1 && part == Part.Move) return;
                break;
            case 4:
                r.Kind = What.Spawn;
                r.NetId = ReadPacked(buf, ref p, end); // spawn する物の種類
                break;
            case 5:
                r.Kind = What.Despawn;
                r.NetId = ReadPacked(buf, ref p, end);
                break;
            case 6:
            case 7:
                r.Kind = tag == 6 ? What.Scene : What.Ready;
                if (!incoming) break;
                r.Peer = (int)ReadPacked(buf, ref p, end);
                if (r.Peer == AmongUsClient.Instance.ClientId) break;
                PeerOf(r.Peer).LastAny = now;
                if (tag == 7) OnReady(r.Peer, now);
                break;
            default:
                r.Kind = What.Other;
                break;
        }
        Push(r);
    }

    static uint ReadPacked(Il2CppStructArray<byte> buf, ref int p, int end)
    {
        uint value = 0;
        for (int shift = 0; p < end && shift < 35; shift += 7)
        {
            byte b = buf[p++];
            value |= (uint)(b & 0x7F) << shift;
            if ((b & 0x80) == 0) break;
        }
        return value;
    }

    // ===== 客の様子 =====

    static float sessionAt = -1f;

    /// <summary>試合の開始 (GameSession.Begin)。部屋の条件と、誰がどの環境でいつ入ったかを 1 行で残す。本編のかくれんぼでも残る</summary>
    internal static void OnGameStart(int game)
    {
        try
        {
            if (!Hosting) return;
            EnsureRoom();
            sessionAt = Time.realtimeSinceStartup;
            foreach (var p in peers.Values) p.ReadyAt = -1f;
            var sb = new StringBuilder(512);
            sb.Append($"試合 #{game} の部屋: マップ {GameMap.Current}・{ModeCatalog.Current.GetType().Name}・ping {AmongUsClient.Instance.Ping}ms");
            foreach (var cd in AmongUsClient.Instance.allClients)
            {
                if (cd == null) continue;
                sb.Append('\n').Append(Describe(cd, sessionAt));
            }
            Logger.Info(sb.ToString(), Tag, false);
        }
        catch (Exception ex) { Logger.Exception(ex, Tag); }
    }

    static string Describe(ClientData cd, float now)
    {
        var pc = cd.Character;
        string mod = pc && Main.playerVersion.TryGetValue(pc.PlayerId, out var v) ? $"Mod({v.forkId}/{v.version}:{v.tag})" : "MODなし";
        bool host = cd.Id == AmongUsClient.Instance.ClientId;
        string joined = host ? "" : peers.TryGetValue(cd.Id, out var p) ? $"入室から {now - p.JoinedAt:F0} 秒" : "入室の時刻は不明";
        return $"  {(pc ? pc.PlayerId : -1),2} {(host ? "ホスト" : Plain(cd.PlayerName))} cid:{cd.Id} {cd.PlatformData?.Platform} {mod} {joined}";
    }

    internal static void OnJoined(ClientData cd)
    {
        if (cd == null || !Hosting || cd.Id == AmongUsClient.Instance.ClientId) return;
        EnsureRoom();
        peers[cd.Id] = new Peer { JoinedAt = Time.realtimeSinceStartup, Name = Plain(cd.PlayerName) ?? "?" };
    }

    static void OnReady(int clientId, float now)
    {
        var p = PeerOf(clientId);
        if (p.ReadyAt >= 0f) return;
        p.ReadyAt = now;
        Logger.Info($"{p.Name} (cid:{clientId}) の読み込みが済んだ (開始から {(sessionAt >= 0f ? now - sessionAt : 0f):F1} 秒)", Tag);
    }

    /// <summary>開始の読み込みがまだの人 (最後に何かが届いてからの秒数つき)</summary>
    internal static string NotReady()
    {
        try
        {
            float now = Time.realtimeSinceStartup;
            var names = new List<string>();
            foreach (var cd in AmongUsClient.Instance.allClients)
                if (cd != null && !cd.IsReady && cd.Id != AmongUsClient.Instance.ClientId)
                    names.Add($"{Plain(cd.PlayerName)} ({cd.PlatformData?.Platform}・最後に届いた: {Ago(peers.TryGetValue(cd.Id, out var p) ? p.LastAny : -1f, now)})");
            return names.Count == 0 ? "なし" : string.Join(", ", names);
        }
        catch (Exception ex) { return ex.Message; }
    }

    static readonly List<float> leaves = new();

    /// <summary>客が抜けた時 (同じ接続の 2 回目は呼ばない)。試合中なら、その人の最後の様子を残す</summary>
    internal static void OnLeft(ClientData cd, DisconnectReasons reason)
    {
        try
        {
            if (cd == null || !Hosting) return;
            float now = Time.realtimeSinceStartup;
            if (GameSession.Current != null)
            {
                Logger.Info($"抜けた人の最後の様子 (理由: {reason}): {PeerLine(cd.Id, now)}", Tag);
                // 自分で抜けた人は出来事に数えないが、続けて何人も抜けた時は画面が壊れていることが多い
                leaves.RemoveAll(t => now - t > 8f);
                leaves.Add(now);
                if (leaves.Count >= 2) Dump($"試合中に {leaves.Count} 人が続けて抜けた");
            }
            peers.Remove(cd.Id);
        }
        catch (Exception ex) { Logger.Exception(ex, Tag); }
    }

    // 画面がおかしい時に打たれる言葉。遊びの会話でよく出る「見えない」などは入れない
    static readonly string[] Complaints = { "暗転", "真っ暗", "まっくら", "動けない", "うごけない", "歩けない", "固まった", "フリーズ", "投票できない", "バグ" };
    static float complainedAt = -100f;

    /// <summary>試合中のチャットで画面の不具合が訴えられたら、その時の様子を残す (30 秒に 1 回まで)</summary>
    internal static void OnChat(PlayerControl player, string text)
    {
        if (GameSession.Current == null || string.IsNullOrEmpty(text) || text[0] == '/') return;
        float now = Time.realtimeSinceStartup;
        if (now - complainedAt < 30f) return;
        foreach (var word in Complaints)
        {
            if (!text.Contains(word)) continue;
            complainedAt = now;
            Dump($"チャットの訴え「{word}」: {Plain(player && player.Data ? player.Data.PlayerName : null)}");
            return;
        }
    }

    static string Ago(float at, float now) => at < 0f ? "無い" : $"{now - at:F1} 秒前";

    static string PeerLine(int clientId, float now)
    {
        if (!peers.TryGetValue(clientId, out var p)) return $"cid:{clientId} (控えが無い)";
        string rpc = p.LastRpc < 0f ? "無い" : $"{NetTraffic.NameOfRpc(p.LastRpcCode)} {Ago(p.LastRpc, now)}";
        string ready = sessionAt >= 0f && p.ReadyAt >= sessionAt ? $"開始から {p.ReadyAt - sessionAt:F1} 秒" : "無い";
        return $"{p.Name} cid:{clientId} 入室から {now - p.JoinedAt:F0} 秒・届いた物 {Ago(p.LastAny, now)}・位置 {Ago(p.LastMove, now)}・RPC {rpc}・Ready {ready}";
    }

    // ===== ホストの引っかかりと Ping =====

    static float lastFrame = -1f, nextPing, pingWarnedAt = -100f;
    static readonly int[] pings = new int[30];
    static int pingHead;

    [PatchBundle(PatchBundles.Core)]
    [HarmonyPatch(typeof(ModManager), nameof(ModManager.LateUpdate))]
    static class DrivePatch
    {
        static void Postfix()
        {
            float now = Time.realtimeSinceStartup;
            float gap = now - lastFrame;
            bool first = lastFrame < 0f;
            lastFrame = now;
            if (!Hosting || AmongUsClient.Instance.GameState is not (InnerNetClient.GameStates.Joined or InnerNetClient.GameStates.Started)) return;
            if (!first && gap >= StallSeconds)
                Logger.Warn($"ホストの画面が {gap:F1} 秒止まっていた (この間は送ることも受けることもできない)", Tag);
            if (now < nextPing) return;
            nextPing = now + 1f;
            int ping = AmongUsClient.Instance.Ping;
            pings[pingHead++ % pings.Length] = ping;
            if (ping >= PingWarn && now - pingWarnedAt > 30f)
            {
                pingWarnedAt = now;
                Logger.Warn($"ホストの Ping が {ping}ms (直前の 10 秒: {PingText(10)})", Tag);
            }
        }
    }

    static string PingText(int seconds)
    {
        int n = Math.Min(Math.Min(seconds, pings.Length), pingHead);
        return string.Join(" ", Enumerable.Range(pingHead - n, n).Select(i => pings[i % pings.Length]));
    }

    // ===== 書き出し =====

    static float dumpedAt = -100f;

    /// <summary>直前の通信と今の状態を、ログへ 1 回の書き込みで残す (続けて呼ばれた時は最初の 1 回だけ)</summary>
    public static void Dump(string reason, bool force = false)
    {
        try
        {
            if (!Hosting) return;
            float now = Time.realtimeSinceStartup;
            if (!force && now - dumpedAt < DumpGap) return;
            dumpedAt = now;
            Refresh(now);
            string state;
            try { state = DevCommands.BuildStateDump(); }
            catch (Exception ex) { state = $"(状態を書けなかった: {ex.Message})"; }
            Logger.Info(Build(reason, now) + "\n" + state, Tag, false);
        }
        catch (Exception ex) { Logger.Exception(ex, Tag); }
    }

    static string Build(string reason, float now)
    {
        var recent = new List<Record>();
        for (int i = count; i > 0; i--)
        {
            ref var r = ref ring[(head - i) & (ring.Length - 1)];
            if (now - r.At <= DumpSeconds) recent.Add(r);
        }

        var sb = new StringBuilder(8192);
        sb.Append($"---- 直前 {DumpSeconds:F0} 秒の通信 ({reason}) ----\n");
        sb.Append($"ping (1 秒ごと): {PingText(15)}\n");
        sb.Append("プレイヤーごとの最後の様子:\n");
        foreach (var id in peers.Keys.OrderBy(x => x)) sb.Append("  ").Append(PeerLine(id, now)).Append('\n');

        sb.Append("1 秒ごとの送信 (何秒前: パケット数/バイト):");
        foreach (var g in recent.Where(r => !r.In && r.Kind == What.Packet).GroupBy(r => (int)(now - r.At)).OrderByDescending(g => g.Key))
            sb.Append($" {g.Key}:{g.Count()}/{g.Sum(r => r.Bytes)}");
        sb.Append('\n');
        sb.Append("1 秒に届く Reliable の一番多い所 (全員宛てを含む):").Append(Busiest(recent, now)).Append('\n');

        // 同じ中身が続く間は 1 行にまとめる (サボタージュ中のマップの同期など)
        var lines = new List<string>();
        string lastText = null;
        float lastAt = 0f;
        int same = 0;
        void Close()
        {
            if (same > 1) lines[^1] += $" (-{now - lastAt:F2} まで {same} 回)";
        }
        void Add(float at, string text)
        {
            if (text == lastText) { same++; lastAt = at; return; }
            Close();
            lines.Add($"  -{now - at:F2} {text}");
            lastText = text;
            lastAt = at;
            same = 1;
        }
        for (int i = 0; i < recent.Count; i++)
        {
            var r = recent[i];
            if (r.In) { Add(r.At, $"← {PeerName(r.Peer)}: {NameOf(r)}"); continue; }
            if (r.Kind != What.Packet) continue;
            // 見出しの後ろに、そのパケットの中身が並ぶ
            var items = new List<string>();
            while (i + 1 < recent.Count && !recent[i + 1].In && recent[i + 1].Kind != What.Packet) items.Add(NameOf(recent[++i]));
            if (items.Count == 0) continue; // 位置だけ
            string body = string.Join(", ", items.GroupBy(x => x).Select(g => g.Count() > 1 ? $"{g.Key}×{g.Count()}" : g.Key));
            Add(r.At, $"→ {PeerName(r.Peer)} {(r.NetId == 1 ? "R" : "U")} {r.Bytes}B: {body}");
        }
        Close();
        sb.Append($"並び (→ 送った / ← 届いた・位置は除く){(lines.Count > DumpLines ? $" 古い {lines.Count - DumpLines} 行は省略" : "")}:\n");
        foreach (var line in lines.Skip(Math.Max(0, lines.Count - DumpLines))) sb.Append(line).Append('\n');
        return sb.ToString().TrimEnd('\n');
    }

    // 1 人に届く本数 = その人宛て + 全員宛て。1 秒の滑り窓で一番多い所
    static string Busiest(List<Record> recent, float now)
    {
        var sent = recent.Where(r => !r.In && r.Kind == What.Packet && r.NetId == 1 && r.Peer != Server).ToList();
        var result = new List<(int Peer, int Max, float At)>();
        foreach (var peer in sent.Select(r => r.Peer).Append(All).Distinct())
        {
            var times = sent.Where(r => r.Peer == peer || r.Peer == All).Select(r => r.At).ToList();
            int max = 0, from = 0;
            float at = 0f;
            for (int i = 0; i < times.Count; i++)
            {
                while (times[i] - times[from] > 1f) from++;
                if (i - from + 1 > max) { max = i - from + 1; at = times[from]; }
            }
            if (max > 0) result.Add((peer, max, at));
        }
        return result.Count == 0 ? " なし" : string.Concat(result.OrderByDescending(x => x.Max).Take(6).Select(x => $" {PeerName(x.Peer)} {x.Max} 本 (-{now - x.At:F1} 秒から)"));
    }

    static string PeerName(int id) => id switch
    {
        All => "全員",
        Server => "-",
        _ => peers.TryGetValue(id, out var p) ? p.Name : $"cid:{id}",
    };

    static string NameOf(Record r)
    {
        string target = labels.TryGetValue(r.NetId, out var l) ? l : $"net{r.NetId}";
        return r.Kind switch
        {
            What.Data => $"Data({target})",
            What.Rpc => $"{NetTraffic.NameOfRpc(r.Code)}({target})",
            What.Spawn => $"Spawn(種類{r.NetId})",
            What.Despawn => $"Despawn({target})",
            What.Scene => "シーンの切り替え",
            What.Ready => "Ready",
            _ => r.Code switch
            {
                2 => "StartGame",
                4 => "RemovePlayer",
                8 => "EndGame",
                10 => "AlterGame",
                11 => "KickPlayer",
                _ => $"Tag{r.Code} {r.Bytes}B",
            },
        };
    }
}
