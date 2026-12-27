using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using UnityEngine;
using TownOfHostL.Attributes;
using static TownOfHostL.Translator;

namespace TownOfHostL.Modules;

/// <remarks>日ごとの記録の形は TownOfHost-K (KYMario/TownOfHost-K@8dfc0e82 Modules/Utils/UtilsLog.cs UtilsGameLog) を元にした (TownOfHost-hamo rar006/TownOfHost-hamo@f7b00a9e 経由)。</remarks>
public static class GameLog
{
    readonly record struct Entry(DateTime At, int Day, string Type, string Text);

    static readonly List<Entry> entries = new();
    public static int GameCount { get; private set; }
    static DateTime startedAt;
    public static string LastText { get; private set; } = "";
    public static string LastKillsText { get; private set; } = "";
    static readonly Dictionary<byte, string> deathRooms = new();

    [GameModuleInitializer]
    public static void Init()
    {
        entries.Clear();
        deathRooms.Clear();
        GameCount++;
        startedAt = DateTime.Now;
    }

    public static void Add(string type, string text)
    {
        if (string.IsNullOrEmpty(text)) return;
        Logger.Info(text.RemoveHtmlTags(), string.IsNullOrEmpty(type) ? "GameLog" : $"GameLog.{type}");
        if (!GameStates.IsInGame || AmongUsClient.Instance == null || !AmongUsClient.Instance.AmHost) return;
        entries.Add(new(DateTime.Now, MeetingStates.Day, type, text));
    }

    static string Name(byte id)
    {
        var name = Main.AllPlayerNames != null && Main.AllPlayerNames.TryGetValue(id, out var n) ? n : "???";
        return Utils.ColorString(Main.PlayerColors.TryGetValue(id, out var c) ? (Color)c : Color.white, name);
    }
    static string NameWithRole(byte id) => $"{Name(id)}({RoleText.GetRoleNameText(id, showSubRole: false)})";

    public static void OnMeetingStart(NetworkedPlayerInfo reporter, NetworkedPlayerInfo target)
    {
        if (reporter == null) return;
        var caller = "\n\t\t┗  " + string.Format(GetString("Meeting.Shoushu"), Name(reporter.PlayerId));
        Add("Meeting", target == null
            ? GetString("Meeting.Button") + caller
            : Name(target.PlayerId) + GetString("Meeting.Report") + caller);
    }

    public static void OnVoteResult(NetworkedPlayerInfo exiled, bool isTie)
    {
        if (exiled != null) Add("Vote", string.Format(GetString("Log.Exiled"), NameWithRole(exiled.PlayerId)));
        else Add("Vote", GetString(isTie ? "votetie" : "voteskip"));
    }

    public static void OnSabotage(PlayerControl player, SystemTypes type)
        => Add("Sabotage", string.Format(GetString("Log.Sabotage"), Name(player.PlayerId), GetString($"sb.{type}")));

    public static void OnSabotageFixed(SystemTypes type)
        => Add("Sabotage", string.Format(GetString("Log.FixSab"), GetString($"sb.{type}")));

    public static void OnNewDay()
    {
        if (!GameStates.IsInGame || AmongUsClient.Instance == null || !AmongUsClient.Instance.AmHost) return;
        entries.Add(new(DateTime.Now, MeetingStates.Day, null, null));
    }

    public static void OnDisconnected(byte id) => Add("Disconnected", Name(id) + GetString("DeathReason.Disconnected"));

    public static void OnDeath(PlayerControl target)
    {
        try
        {
            if (target == null || AmongUsClient.Instance == null || !AmongUsClient.Instance.AmHost || deathRooms.ContainsKey(target.PlayerId)) return;
            var rooms = ShipStatus.Instance != null ? ShipStatus.Instance.AllRooms : null;
            if (rooms == null) return;
            var pos = target.GetTruePosition();
            foreach (var room in rooms)
            {
                if (room == null || !room.roomArea || !room.roomArea.OverlapPoint(pos)) continue;
                var name = DestroyableSingleton<TranslationController>.Instance.GetString(room.RoomId);
                if (!string.IsNullOrEmpty(name)) deathRooms[target.PlayerId] = name;
                return;
            }
        }
        catch (Exception ex) { Logger.Exception(ex, "GameLog.OnDeath"); }
    }

    public static void Finish()
    {
        var all = new List<Entry>(entries);
        var kills = new List<(DateTime At, string Text)>();
        foreach (var (id, state) in PlayerState.AllPlayerStates)
        {
            var at = state.RealKiller.Item1;
            if (at == DateTime.MinValue) continue;
            var killerId = state.GetRealKiller();
            var room = deathRooms.TryGetValue(id, out var r) ? $" <size=75%>@{r}</size>" : "";
            var text = $"{NameWithRole(id)} [{Utils.GetVitalText(id)}]{room}";
            var byKiller = killerId != byte.MaxValue && killerId != id ? NameWithRole(killerId) : null;
            if (byKiller != null)
                text += $"\n\t\t<size=75%>⇐ {byKiller}</size>";
            all.Add(new(at, DayAt(at), "Kill", text));
            kills.Add((at, $"{Elapsed(at)} {(byKiller != null ? byKiller + " → " : "")}{NameWithRole(id)} [{Utils.GetVitalText(id)}]{room}"));
        }
        var ks = new StringBuilder();
        ks.Append("<size=100%><align=\"center\">").Append(GetString("GameLog.Kill")).Append("</align></size><size=70%>");
        foreach (var k in kills.OrderBy(k => k.At)) ks.Append('\n').Append(k.Text);
        if (kills.Count == 0) ks.Append('\n').Append('-');
        LastKillsText = Trim(ks.ToString());
        var sorted = all.OrderBy(e => e.At);

        var sb = new StringBuilder();
        sb.Append("<size=100%><align=\"center\">").Append(GetString("GameLog")).Append("</align></size><size=70%>");
        sb.Append('\n').Append(string.Format(GetString("log.Start"), GameCount));
        var day = 0;
        foreach (var e in sorted)
        {
            if (e.Day != day)
            {
                day = e.Day;
                sb.Append('\n').Append(Utils.ColorString(Palette.Orange, string.Format(GetString("Message.Day"), day).Replace("【", "").Replace("】", "")));
            }
            if (e.Text == null) continue;
            if (string.IsNullOrEmpty(e.Type)) { sb.Append("\n\t\t").Append(e.Text); continue; }
            sb.Append('\n').Append(Elapsed(e.At)).Append(" [").Append(Label(e.Type)).Append("] ").Append(e.Text);
        }
        sb.Append('\n').Append(Elapsed(DateTime.Now)).Append(" [").Append(GetString("GameLog.End")).Append("] ").Append(WinnerText());
        LastText = Trim(sb.ToString());
    }

    const int MaxLines = 220;
    static string Trim(string text)
    {
        var lines = text.Split('\n');
        if (lines.Length <= MaxLines) return text;
        return string.Join('\n', lines[..2]) + '\n' + GetString("GameLog.Omitted") + '\n' + string.Join('\n', lines[^(MaxLines - 3)..]);
    }

    static string Label(string type)
        => HasString($"GameLog.{type}") ? GetString($"GameLog.{type}") : HasString(type) ? GetString(type) : type;

    static string WinnerText() => CustomWinnerHolder.WinnerTeam switch
    {
        CustomWinner.Draw => GetString("ForceEnd"),
        CustomWinner.None or CustomWinner.Default => "-",
        var team => Utils.GetRoleColorAndName((Roles.Core.CustomRoles)team) + GetString("Win"),
    };

    static int DayAt(DateTime at)
    {
        var day = 1;
        foreach (var e in entries)
        {
            if (e.At > at) break;
            day = e.Day;
        }
        return day;
    }

    static string Elapsed(DateTime at)
    {
        var origin = Main.IntroEndTime != DateTime.MinValue ? Main.IntroEndTime : startedAt;
        if (at < origin) return at.ToString("T");
        var d = at - origin;
        return $"{(int)d.TotalMinutes:00}:{d.Seconds:00}";
    }
}
