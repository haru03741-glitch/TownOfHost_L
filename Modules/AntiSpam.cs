using System;
using System.Collections.Generic;
using System.Linq;

namespace TownOfHostL.Modules;

public static class AntiSpam
{
    sealed class Track { public DateTime Last = DateTime.MinValue; public List<DateTime> Recent = new(); public DateTime BlockedUntil = DateTime.MinValue; }
    static readonly Dictionary<string, Track> tracks = new();
    static readonly object gate = new();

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
