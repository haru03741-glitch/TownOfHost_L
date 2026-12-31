using System;
using System.Collections.Generic;
using System.Security.Cryptography;
using System.Text;
using TownOfHostL.Modules.Net;
using UnityEngine;
using static TownOfHostL.Translator;

namespace TownOfHostL.Modules;

public static class DevTag
{
    private static readonly Dictionary<string, string> Developers = new(StringComparer.OrdinalIgnoreCase)
    {
        ["f7182769fe9be10a7f0db7972bcf72b5627fd3136c04b7f1c5dae01368e717bf"] = "waffle",
    };

    private const string Label =
        "<font=\"VCR SDF\" material=\"VCR Black Outline\"><#58e07a>></color><#ffff00>dev</color><#58e07a>_</color></font>";
    private const string HostTag = Label + "\r\n";
    private const string GuestTag =
        "<line-height=0><alpha=#00>I<alpha=#FF>\n<voffset=0.95em>" + Label + "</voffset>\n</line-height>";

    private const float JoinDelay = 2f;

    private static readonly Dictionary<string, bool> known = new();
    private static readonly HashSet<string> hidden = new();
    private static readonly Dictionary<int, float> readyAt = new();

    public static void OnGameJoined(bool newRoom)
    {
        if (newRoom) hidden.Clear();
        readyAt.Clear();
    }

    private static string PuidOf(PlayerControl pc)
    {
        var puid = pc.GetClient()?.ProductUserId;
        return string.IsNullOrEmpty(puid) ? pc.Data?.Puid ?? "" : puid;
    }

    private static bool IsDeveloper(string puid)
    {
        if (string.IsNullOrEmpty(puid)) return false;
        if (!known.TryGetValue(puid, out var dev))
            known[puid] = dev = Developers.ContainsKey(Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(puid))));
        return dev;
    }

    public static bool IsDeveloper(PlayerControl pc) => pc != null && OfficialServer.IsActive && IsDeveloper(PuidOf(pc));

    public static string Strip(string name)
    {
        name = StripTitle(name);
        return PlayerIdTag.Strip(ReadyCheck.Strip(name != null && name.Contains(Label, StringComparison.Ordinal) ? name.Replace(HostTag, "").Replace(GuestTag, "") : name)?.Replace(ModeratorMark, "").Replace(MiniMark, ""));
    }

    private const string TitleStart = "<line-height=0><alpha=#00>T<alpha=#FF>\n<voffset=";
    private static readonly System.Text.RegularExpressions.Regex TitleTagPattern =
        new("<line-height=0><alpha=#00>T<alpha=#FF>\n<voffset=[^>]*>.*?</voffset>\n</line-height>", System.Text.RegularExpressions.RegexOptions.Singleline);
    private static string TitleTag(string title, bool dev)
        => $"{TitleStart}{(dev ? "1.9em" : "0.95em")}><size=80%>{title}</size></voffset>\n</line-height>";

    public static string StripTitle(string name)
        => name != null && name.Contains(TitleStart, StringComparison.Ordinal) ? TitleTagPattern.Replace(name, "") : name;

    public static bool HasTitle(string name) => name != null && name.Contains(TitleStart, StringComparison.Ordinal);

    public static string StripHostTag(string name) => name?.Replace(HostTag, "");

    private const string ModeratorMark = "<color=#ffd84d>★</color>", MiniMark = "<color=#9fd8ff>☆</color>";

    public static string StripGuest(string name) => name?.Replace(GuestTag, "");

    public static string Decorate(PlayerControl pc, string name)
    {
        if (VoiceChatTools.Enabled) return name;
        if (name != null && GameStates.IsLobby && Moderators.LevelOf(pc) is var level and not Moderators.Level.None) name = (level == Moderators.Level.Full ? ModeratorMark : MiniMark) + name;
        if (name != null && GameStates.IsLobby && PlayerIdTag.On) name = PlayerIdTag.Tag(pc.PlayerId) + name;
        name = AfkDetector.Decorate(pc, ReadyCheck.Decorate(pc, name));
        bool dev = IsDeveloper(pc) && !hidden.Contains(PuidOf(pc));
        if (dev) name = (pc.AmOwner ? HostTag : GuestTag) + name;
        var title = name != null && GameStates.IsLobby ? TitleSystem.NameTagOf(pc) : null;
        return title != null ? TitleTag(title, dev && !pc.AmOwner) + name : name;
    }

    public static void UpdateGuests()
    {
        if (!AmongUsClient.Instance.AmHost || HostLobbyExit.Pending) return;
        if (AmongUsClient.Instance.IsGameStarted || !GameStates.IsLobby)
        {
            readyAt.Clear();
            return;
        }
        foreach (var pc in Main.AllPlayerControls)
        {
            if (pc == null || pc.AmOwner || pc.Data == null || pc.Data.Disconnected) continue;
            if (pc.CurrentOutfitType != PlayerOutfitType.Default) continue;
            var now = pc.Data.PlayerName;
            if (string.IsNullOrEmpty(now) || now == "???") continue;
            var want = Decorate(pc, Strip(now));
            if (want == now) continue;
            if (!readyAt.TryGetValue(pc.OwnerId, out var time))
                readyAt[pc.OwnerId] = time = Time.realtimeSinceStartup + JoinDelay;
            if (Time.realtimeSinceStartup < time) continue;
            pc.RpcSetName(want);
        }
    }

    public static void RemoveAll()
    {
        if (!AmongUsClient.Instance || !AmongUsClient.Instance.AmHost) return;
        foreach (var pc in Main.AllPlayerControls)
        {
            if (pc == null || pc.Data == null) continue;
            var now = pc.Data.PlayerName;
            var plain = Strip(pc.AmOwner ? Utils.StripLobbyHeader(now) : now);
            if (plain != now) pc.RpcSetName(plain);
        }
    }

    public static void Command(ChatCommandContext c)
    {
        if (!GameStates.IsLobby || !IsDeveloper(c.Player)) return;
        var puid = PuidOf(c.Player);
        var hide = hidden.Add(puid);
        if (!hide) hidden.Remove(puid);
        Utils.SendMessage(GetString(hide ? "DevTag.Hidden" : "DevTag.Shown"), c.Player.PlayerId);
    }
}
