using System;
using System.Collections.Generic;
using System.Text;
using BepInEx.Configuration;
using UnityEngine;

namespace TownOfHostL.Modules.Streaming;

public static class StreamHub
{
    public static ConfigEntry<bool> ShowBoard { get; private set; }
    public static ConfigEntry<bool> ShowSeats { get; private set; }
    public static ConfigEntry<bool> HideInMeeting { get; private set; }
    public static ConfigEntry<bool> MapVoteOn { get; private set; }
    public static ConfigEntry<bool> ObsOn { get; private set; }
    public static ConfigEntry<bool> BoardCollapsed { get; private set; }
    public static ConfigEntry<bool> Sound { get; private set; }
    public static ConfigEntry<int> UiScale { get; private set; }
    public static ConfigEntry<float> DockX { get; private set; }
    public static ConfigEntry<float> DockY { get; private set; }

    public static void BindConfig(ConfigFile config)
    {
        ShowBoard = config.Bind("Stream", "ShowBoard", true);
        ShowSeats = config.Bind("Stream", "ShowSeats", true);
        HideInMeeting = config.Bind("Stream", "HideInMeeting", true);
        MapVoteOn = config.Bind("Stream", "MapVote", false);
        ObsOn = config.Bind("Stream", "Obs", false);
        BoardCollapsed = config.Bind("Stream", "BoardCollapsed", false);
        Sound = config.Bind("Stream", "Sound", true);
        UiScale = config.Bind("Stream", "Scale", 100);
        DockX = config.Bind("Stream", "DockX", -1f);
        DockY = config.Bind("Stream", "DockY", -1f);
    }

    public static readonly int[] Scales = { 80, 100, 125, 150 };

    static bool AmHost => AmongUsClient.Instance != null && AmongUsClient.Instance.AmHost;

    public static bool Wanted => AmHost && (Audience.Enabled?.GetBool() == true || ShowBoard.Value || ShowSeats.Value || MapVoteOn.Value || ObsOn.Value);

    public enum EntryKind : byte { Comment, Paid, Executed }

    public sealed class Entry
    {
        public EntryKind Kind;
        public string Id, Author, Text, Paid;
        public ViewerLook Look;
        public Color Accent;
        public float Time;
        public int Serial;
    }

    public const int FeedLimit = 60;
    static readonly List<Entry> feed = new();
    static int serial;
    public static int Version { get; private set; }
    public static IReadOnlyList<Entry> Feed => feed;
    public static int PerMinute
    {
        get
        {
            var now = UnityEngine.Time.realtimeSinceStartup;
            var n = 0;
            for (var i = feed.Count - 1; i >= 0 && now - feed[i].Time <= 60f; i--)
                if (feed[i].Kind != EntryKind.Executed) n++;
            return n;
        }
    }

    public static event Action<Entry> Arrived;
    public static event Action<Entry> Executed;

    static bool resumed;
    static int mapVoteTick;

    public static void Pump()
    {
        var wanted = Wanted;
        if (wanted && !resumed)
        {
            resumed = true;
            var saved = Main.YouTubeStreamUrl.Value;
            if (!YouTubeChat.Active && !string.IsNullOrWhiteSpace(saved)) YouTubeChat.Start(saved);
        }
        while (YouTubeChat.TryDequeue(out var c))
        {
            if (!wanted) continue;
            try { Deliver(c); }
            catch (Exception ex) { Logger.Exception(ex, nameof(StreamHub)); }
        }
        Audience.Tick();
        if ((++mapVoteTick & 15) == 0) MapVote.Tick();
        ObsServer.Tick();
    }

    static void Deliver(YouTubeChat.Comment c)
    {
        if (string.IsNullOrWhiteSpace(c.AuthorId)) return;
        var author = Clean(c.Author, 30);
        var text = Clean(c.Text, 200);
        if (author.Length == 0 || (text.Length == 0 && c.Paid == null)) return;
        if (!Audience.Accept(c.AuthorId, author)) return;

        var isCommand = Audience.TryGetCommand(text, out var accent);
        var e = Add(new Entry
        {
            Kind = c.Paid != null ? EntryKind.Paid : EntryKind.Comment,
            Id = c.AuthorId,
            Author = author,
            Text = text,
            Paid = c.Paid == null ? null : Clean(c.Paid, 16),
            Look = ViewerLook.For(c.AuthorId),
            Accent = isCommand ? accent : default,
        });
        Audience.OnComment(c.AuthorId, author, text);
        MapVote.OnComment(c.AuthorId, text);
        Arrived?.Invoke(e);
    }

    public static void OnExecuted(string id, string author, string what, Color accent)
    {
        var e = Add(new Entry
        {
            Kind = EntryKind.Executed,
            Id = id,
            Author = Clean(author, 30),
            Text = Clean(what, 40),
            Look = ViewerLook.For(id),
            Accent = accent,
        });
        try { Executed?.Invoke(e); }
        catch (Exception ex) { Logger.Exception(ex, nameof(StreamHub)); }
    }

    static Entry Add(Entry e)
    {
        e.Time = UnityEngine.Time.realtimeSinceStartup;
        e.Serial = ++serial;
        feed.Add(e);
        if (feed.Count > FeedLimit) feed.RemoveRange(0, feed.Count - FeedLimit);
        Version++;
        return e;
    }

    public static void ShutdownForUnload()
    {
        try
        {
            StreamOverlay.Shutdown();
            ObsServer.Stop();
            HostPanelButton.Shutdown();
            YouTubeChat.Stop(false);
        }
        catch (Exception ex) { Logger.Exception(ex, nameof(StreamHub)); }
    }

    public static void ClearFeed()
    {
        feed.Clear();
        Version++;
    }

    public static string Clean(string s, int max)
    {
        if (string.IsNullOrEmpty(s)) return "";
        var sb = new StringBuilder(Math.Min(s.Length, max + 1));
        foreach (var ch in s)
        {
            if (sb.Length >= max) { sb.Append('…'); break; }
            sb.Append(ch switch
            {
                '<' => '＜',
                '>' => '＞',
                '&' => '＆',
                _ when char.IsControl(ch) => ' ',
                _ => ch,
            });
        }
        return sb.ToString().Trim();
    }
}

public readonly struct ViewerLook
{
    public readonly int ColorId;
    public readonly uint Hash;

    ViewerLook(int colorId, uint hash)
    {
        ColorId = colorId;
        Hash = hash;
    }

    public static ViewerLook For(string id)
    {
        uint h = 2166136261;
        foreach (var c in id ?? "") h = (h ^ c) * 16777619;
        var n = Mathf.Max(1, Palette.PlayerColors.Length);
        return new ViewerLook((int)(h % (uint)n), h);
    }

    public Color32 Color => ColorId >= 0 && ColorId < Palette.PlayerColors.Length ? Palette.PlayerColors[ColorId] : new Color32(255, 255, 255, 255);

    public Color32 BrightColor
    {
        get
        {
            Color c = Color;
            var lum = 0.299f * c.r + 0.587f * c.g + 0.114f * c.b;
            return lum < 0.55f ? UnityEngine.Color.Lerp(c, UnityEngine.Color.white, 0.55f - lum + 0.15f) : c;
        }
    }

    public string HatId
    {
        get
        {
            try
            {
                var h = Hash >> 8;
                if (h % 3 == 0 || !HatManager.InstanceExists) return "hat_NoHat";
                var hats = HatManager.Instance.allHats;
                if (hats == null || hats.Length == 0) return "hat_NoHat";
                return hats[(int)(h % (uint)hats.Length)].ProdId;
            }
            catch { return "hat_NoHat"; }
        }
    }

    public bool FaceLeft => (Hash & 0x10000) != 0;
    public float Phase => (Hash & 0xff) / 255f * 6.28f;

    public static string Hex(Color32 c) => $"{c.r:X2}{c.g:X2}{c.b:X2}";
}
