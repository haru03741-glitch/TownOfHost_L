using System;
using System.Collections.Generic;
using System.Linq;

namespace TownOfHostL.Modules;

/// <summary>
/// ガチャ・アンケートの連打や、スクリプトでの自動化を防ぐ (鯖に送る前に、ゲームの中で止める)
/// ・同じ人・同じ種類は minGap 秒あける
/// ・1 分に burst 回を超えたら、その種類は 1 分止める
/// 鯖 (報告鯖) の側でも、フレンドコードと IP ごとに同じように数えている
/// </summary>
public static class AntiSpam
{
    sealed class Track { public DateTime Last = DateTime.MinValue; public List<DateTime> Recent = new(); public DateTime BlockedUntil = DateTime.MinValue; }
    static readonly Dictionary<string, Track> tracks = new();
    static readonly object gate = new();

    /// <summary>通してよければ 0、だめなら待つ秒数 (1 以上)</summary>
    public static int Check(string who, string kind, double minGap = 3, int burst = 8)
    {
        var now = DateTime.UtcNow;
        var key = $"{kind}:{(who ?? "").ToLowerInvariant()}";
        lock (gate)
        {
            if (tracks.Count > 2000) tracks.Clear();
            if (!tracks.TryGetValue(key, out var t)) tracks[key] = t = new Track();
            if (t.BlockedUntil > now) return Math.Max(1, (int)Math.Ceiling((t.BlockedUntil - now).TotalSeconds));
            var gap = (now - t.Last).TotalSeconds;
            if (gap < minGap) return Math.Max(1, (int)Math.Ceiling(minGap - gap));
            t.Recent.RemoveAll(x => (now - x).TotalSeconds > 60);
            if (t.Recent.Count >= burst)
            {
                t.BlockedUntil = now.AddSeconds(60);
                return 60;
            }
            t.Last = now;
            t.Recent.Add(now);
            return 0;
        }
    }
}
