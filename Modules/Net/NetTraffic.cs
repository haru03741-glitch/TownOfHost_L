using System;
using System.Collections.Generic;
using System.Linq;
using Hazel;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using UnityEngine;

namespace TownOfHostL.Modules.Net;

// ホストが送っている量を数えて、ログに残す。Ping が荒れる・部屋が落ちる・暗転するといった報告の log.zip から、
// その時に何をどれだけ送っていたか (名前・設定・位置など) を後から読めるようにする。
// 数えるのは SendGuardPatch (ホストの全パケットの関所) で、中身の見出し (タグと RPC の番号) だけを読む
public static class NetTraffic
{
    // 1 秒にこれより多く送ったら、すぐに内訳を残す (公式サーバーで客の Ping が上がり始める目安)
    const int SpikeBytes = 24 * 1024;
    // 試合中 (とロビーに 2 人以上いる間) はこの間隔で、平均と最大と内訳を残す
    const float SummaryInterval = 30f;

    static int secondStamp = -1;
    static int secBytes, secPackets;
    static readonly Dictionary<string, int> secKinds = new();

    static float summaryStart = -1f;
    static long sumBytes;
    static int sumPackets, peakBytes, seconds;
    static readonly Dictionary<string, long> sumKinds = new();

    /// <summary>直近 1 秒に送ったバイト数 (DevBridge の traffic で見る)</summary>
    public static int LastSecondBytes { get; private set; }
    public static int LastSecondPackets { get; private set; }
    /// <summary>今の秒に入ってから送ったバイト数</summary>
    public static int ThisSecondBytes => secondStamp == (int)Time.realtimeSinceStartup ? secBytes : 0;
    // LastSecondBytes がどの秒の物か
    static int lastStamp = -1;

    /// <summary>
    /// 今の 1 つ前の秒に送ったバイト数。LastSecondBytes は次の送信で秒が替わるまで書き換わらないので、
    /// 送信が途絶えた後も古い秒の値を返し続ける。こちらは古い秒なら 0 にする
    /// </summary>
    public static int RecentSecondBytes
    {
        get
        {
            int now = (int)Time.realtimeSinceStartup;
            if (secondStamp == now - 1) return secBytes;
            if (secondStamp == now && lastStamp == now - 1) return LastSecondBytes;
            return 0;
        }
    }

    public static void Record(MessageWriter msg)
    {
        try
        {
            if (AmongUsClient.Instance == null || !AmongUsClient.Instance.AmHost) return;
            float now = Time.realtimeSinceStartup;
            int stamp = (int)now;
            if (stamp != secondStamp) Roll(now, stamp);

            int length = msg.Length;
            secBytes += length;
            secPackets++;
            Count(msg);
        }
        catch (Exception ex)
        {
            Logger.Warn($"数え損ね: {ex.Message}", "NetTraffic");
        }
    }

    static void Roll(float now, int stamp)
    {
        if (secondStamp >= 0)
        {
            LastSecondBytes = secBytes;
            lastStamp = secondStamp;
            LastSecondPackets = secPackets;
            if (secBytes >= SpikeBytes)
                Logger.Warn($"1 秒に {Kb(secBytes)} 送った ({secPackets} パケット, ping={AmongUsClient.Instance.Ping}ms, {Phase()}) 内訳: {Top(secKinds.Select(kv => (kv.Key, (long)kv.Value)), secBytes)}", "NetTraffic");
            sumBytes += secBytes;
            sumPackets += secPackets;
            peakBytes = Math.Max(peakBytes, secBytes);
            seconds++;
            foreach (var kv in secKinds) sumKinds[kv.Key] = (sumKinds.TryGetValue(kv.Key, out var v) ? v : 0) + kv.Value;
        }
        secondStamp = stamp;
        secBytes = secPackets = 0;
        secKinds.Clear();

        if (summaryStart < 0f) summaryStart = now;
        if (now - summaryStart < SummaryInterval) return;
        // ロビーの Ping の荒れも追えるよう、ロビーでも 2 人以上いれば残す
        if ((GameStates.IsInGame || (GameStates.IsLobby && Main.AllPlayerControls.Count() > 1)) && seconds > 0)
            Logger.Info($"送信 平均 {Kb(sumBytes / seconds)}/秒・最大 {Kb(peakBytes)}/秒・{sumPackets / seconds} パケット/秒 (ping={AmongUsClient.Instance.Ping}ms, {Main.AllPlayerControls.Count()} 人, {Phase()}) 内訳: {Top(sumKinds.Select(kv => (kv.Key, kv.Value)), sumBytes)}", "NetTraffic");
        summaryStart = now;
        sumBytes = sumPackets = peakBytes = seconds = 0;
        sumKinds.Clear();
    }

    static string Phase() => GameStates.IsMeeting ? "会議" : GameStates.IsInTask ? "タスク" : GameStates.IsLobby ? "ロビー" : "その他";
    static string Kb(long bytes) => bytes >= 1024 ? $"{bytes / 1024f:0.0}KB" : $"{bytes}B";
    static string Top(IEnumerable<(string Key, long Value)> kinds, long total)
        => string.Join(", ", kinds.OrderByDescending(x => x.Value).Take(6).Select(x => $"{x.Key} {Kb(x.Value)}({(total > 0 ? x.Value * 100 / total : 0)}%)"));

    static void Add(string key, int bytes) => secKinds[key] = (secKinds.TryGetValue(key, out var v) ? v : 0) + bytes;

    // パケットの中身の見出しだけを読む: [長さ u16][タグ u8][中身]…。GameData(5)/GameDataTo(6) の中は
    // [ゲーム ID i32][(6 なら) 宛先 packed] の後に [長さ u16][タグ u8][中身]… が並び、RPC(2) は [netId packed][番号 u8]
    // 全パケットで通るので、写しを作らずに送る前のバッファを直に読む (Hazel の見出しは Reliable 3 バイト・None 1 バイト)
    static void Count(MessageWriter msg)
    {
        Il2CppStructArray<byte> buf = msg.Buffer;
        int total = Math.Min(msg.Length, buf.Length);
        int pos = msg.SendOption == SendOption.Reliable ? 3 : 1;
        while (pos + 3 <= total)
        {
            int len = buf[pos] | (buf[pos + 1] << 8);
            byte tag = buf[pos + 2];
            int body = pos + 3, end = Math.Min(body + len, total);
            if (tag is 5 or 6)
            {
                int p = body + 4;
                if (tag == 6) p = SkipPacked(buf, p, end);
                while (p + 3 <= end)
                {
                    int clen = buf[p] | (buf[p + 1] << 8);
                    byte ctag = buf[p + 2];
                    int cbody = p + 3;
                    string key = ctag switch
                    {
                        1 => "Data",
                        2 => RpcName(buf, cbody, cbody + clen),
                        4 => "Spawn",
                        5 => "Despawn",
                        _ => ctag < GameDataNames.Length ? GameDataNames[ctag] : $"GD{ctag}",
                    };
                    Add(key, clen + 3);
                    p = cbody + clen;
                }
            }
            else Add(tag < TagNames.Length ? TagNames[tag] : $"Tag{tag}", len + 3);
            pos = end;
        }
    }

    static readonly string[] TagNames = Enumerable.Range(0, 32).Select(i => $"Tag{i}").ToArray();
    static readonly string[] GameDataNames = Enumerable.Range(0, 32).Select(i => $"GD{i}").ToArray();
    // RPC の番号ごとの名前 (毎回 Enum を引かないよう、初めに 256 個作っておく)
    static readonly string[] RpcNames = Enumerable.Range(0, 256).Select(i =>
    {
        if (Defined(typeof(RpcCalls), i)) return Enum.ToObject(typeof(RpcCalls), i).ToString();
        if (Defined(typeof(CustomRPC), i)) return Enum.ToObject(typeof(CustomRPC), i).ToString();
        return $"RPC{i}";
    }).ToArray();

    /// <summary>RPC の番号の名前 (直前の通信の控えの書き出し用)</summary>
    internal static string NameOfRpc(byte call) => RpcNames[call];

    static bool Defined(Type type, int value) => Enum.IsDefined(type, Convert.ChangeType(value, Enum.GetUnderlyingType(type)));

    static string RpcName(Il2CppStructArray<byte> buf, int p, int end)
    {
        p = SkipPacked(buf, p, end);
        if (p >= end) return "RPC?";
        return RpcNames[buf[p]];
    }

    static int SkipPacked(Il2CppStructArray<byte> buf, int p, int end)
    {
        while (p < end && (buf[p] & 0x80) != 0) p++;
        return p + 1;
    }
}
