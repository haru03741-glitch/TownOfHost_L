using System;
using System.Collections.Generic;
using System.Linq;
using Hazel;
using UnityEngine;

namespace TownOfHostL.Modules.Net;

// ホストが送っている量を数えて、ログに残す。Ping が荒れる・部屋が落ちる・暗転するといった報告の log.zip から、
// その時に何をどれだけ送っていたか (名前・設定・位置など) を後から読めるようにする。
// 数えるのは SendGuardPatch (ホストの全パケットの関所) で、中身の見出し (タグと RPC の番号) だけを読む
public static class NetTraffic
{
    // 1 秒にこれより多く送ったら、すぐに内訳を残す (公式サーバーで客の Ping が上がり始める目安)
    const int SpikeBytes = 24 * 1024;
    // 試合中はこの間隔で、平均と最大と内訳を残す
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
        if (GameStates.IsInGame && seconds > 0)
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
    static void Count(MessageWriter msg)
    {
        var buf = msg.ToByteArray(false);
        int pos = 0;
        while (pos + 3 <= buf.Length)
        {
            int len = buf[pos] | (buf[pos + 1] << 8);
            byte tag = buf[pos + 2];
            int body = pos + 3, end = Math.Min(body + len, buf.Length);
            if (tag is 5 or 6)
            {
                int p = body + 4;
                if (tag == 6) p = SkipPacked(buf, p);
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
                        _ => $"GD{ctag}",
                    };
                    Add(key, clen + 3);
                    p = cbody + clen;
                }
            }
            else Add($"Tag{tag}", len + 3);
            pos = end;
        }
    }

    static string RpcName(byte[] buf, int p, int end)
    {
        p = SkipPacked(buf, p);
        if (p >= end) return "RPC?";
        byte call = buf[p];
        if (Enum.IsDefined(typeof(RpcCalls), call)) return ((RpcCalls)call).ToString();
        if (Enum.IsDefined(typeof(CustomRPC), (int)call)) return ((CustomRPC)call).ToString();
        return $"RPC{call}";
    }

    static int SkipPacked(byte[] buf, int p)
    {
        while (p < buf.Length && (buf[p] & 0x80) != 0) p++;
        return p + 1;
    }
}
