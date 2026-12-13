using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using HarmonyLib;
using InnerNet;
using TownOfHostL.Core;
using TownOfHostL.Core.Modes;
using TownOfHostL.Modules.Net;
using static TownOfHostL.Translator;

namespace TownOfHostL.Modules;

/// <summary>
/// 試合や部屋で起きた「いつもと違う出来事」の控え (ホストのみ)。暗転からの救出・アンチチート・キック・BAN・変な切断・ホストの切断など。
/// ・ログには「【出来事:種類】」で始まる行で書く (探しやすいように)
/// ・TOHL_DATA/Incidents.txt に日時・何試合目・場面と一緒に書き足す (試合をまたいで残る)。起動ごとのログのファイル名と位置も添え、そのログは長めに残す
/// ・直前の通信と全員の状態も、続けてログに書く (NetTrace)
/// ・試合中なら試合の記録 (/l) にも短く載せる (フレンドコードなどの細かい事は載せない)
/// ・/inc でホストの画面に最近の物を出す。バグの報告の zip にも incidents.txt として付く
/// キックと BAN は、どこから呼ばれたか (放置・入室の見張り・アンチチートなど) を呼び出し元から見分けて書く。
/// </summary>
public static class Incidents
{
    public enum Kind { Blackout, AntiCheat, Kick, Ban, Leave, Server, Network }

    readonly record struct Entry(DateTime At, int Game, string Scene, Kind Kind, string Text, string Detail);

    const int Keep = 300;
    static readonly List<Entry> entries = new();
    static string FilePath => Path.Combine(Environment.CurrentDirectory, "TOHL_DATA", "Incidents.txt");

    static string LabelOf(Kind kind) => GetString($"Incident.{kind}");

    static string Scene()
    {
        try
        {
            if (GameStates.IsLobby) return GetString("Incident.Scene.Lobby");
            if (GameStates.IsMeeting) return string.Format(GetString("Incident.Scene.Meeting"), MeetingStates.Day);
            if (GameStates.IsInGame) return string.Format(GetString("Incident.Scene.Task"), MeetingStates.Day);
        }
        catch { }
        return "-";
    }

    /// <summary>出来事を 1 件残す。text はみんなに見せてよい短い文、detail はホストだけの控え (フレンドコード・呼び出し元など)</summary>
    public static void Add(Kind kind, string text, string detail = null)
    {
        try
        {
            if (string.IsNullOrEmpty(text)) return;
            var e = new Entry(DateTime.Now, GameLog.GameCount, Scene(), kind, text.RemoveHtmlTags(), detail);
            Logger.Warn($"【出来事:{LabelOf(kind)}】{e.Text}{(string.IsNullOrEmpty(detail) ? "" : $" ({detail})")}", "Incident");
            entries.Add(e);
            if (entries.Count > Keep) entries.RemoveAt(0);
            // この起動のログを長めに残し、控えの行にどのファイルのどこかを添える (前後のログをすぐ引けるように)
            LogStore.MarkIncident();
            // 直前に何を送って何が届いていたかと、今の全員の状態をログへ。ロビーのキックと BAN は入室の検査で普通に起きるので書かない
            if (GameSession.Current != null || kind is not (Kind.Kick or Kind.Ban)) NetTrace.Dump($"{LabelOf(kind)}: {e.Text}");
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(FilePath));
                string at = LogStore.CurrentPath != null ? $" [log: {Path.GetFileName(LogStore.CurrentPath)} @{LogStore.Position}]" : "";
                File.AppendAllText(FilePath, Line(e) + at + Environment.NewLine, Encoding.UTF8);
            }
            catch { }
            // 試合中は試合の記録にも (キックや切断は誰が抜けたかが分かれば足りるので、細かい事は書かない)
            if (GameStates.IsInGame) GameLog.Add("Incident", $"{LabelOf(kind)}: {e.Text}");
        }
        catch (Exception ex) { Logger.Exception(ex, "Incident"); }
    }

    static string Line(Entry e)
        => $"[{e.At:yyyy-MM-dd HH:mm:ss}] [{string.Format(GetString("Incident.GameNo"), e.Game)}・{e.Scene}] [{LabelOf(e.Kind)}] {e.Text}{(string.IsNullOrEmpty(e.Detail) ? "" : $" ({e.Detail})")}";

    /// <summary>最近の出来事 (報告の zip・/inc 用)</summary>
    public static string RecentText(int max = 100)
    {
        if (entries.Count == 0) return GetString("Incident.None");
        return string.Join("\n", entries.Skip(Math.Max(0, entries.Count - max)).Select(Line));
    }

    /// <summary>/inc: ホストの画面に、最近の出来事を出す (フレンドコードなども出る)</summary>
    public static void Command(ChatCommandContext c)
    {
        var list = entries.Skip(Math.Max(0, entries.Count - 15)).ToList();
        if (list.Count == 0) { HostNote.Post(GetString("Incident.None")); return; }
        var sb = new StringBuilder(GetString("Incident.Title"));
        foreach (var e in list)
            sb.Append('\n').Append($"{e.At:HH:mm:ss} [{string.Format(GetString("Incident.GameNo"), e.Game)}・{e.Scene}] <b>{LabelOf(e.Kind)}</b> {e.Text}{(string.IsNullOrEmpty(e.Detail) ? "" : $" <size=80%>({e.Detail})</size>")}");
        sb.Append('\n').Append(GetString("Incident.FileNote"));
        HostNote.Post(sb.ToString());
    }

    // ===== 呼び出し元からキックの理由を見分ける =====

    static readonly (string Type, string Key)[] KickSources =
    {
        ("AfkDetector", "Incident.By.Afk"),
        ("BanManager", "Incident.By.BanList"),
        ("Blacklist", "Incident.By.Blacklist"),
        ("ChatGuard", "Incident.By.ChatGuard"),
        ("HostPanel", "Incident.By.HostPanel"),
        ("JoinGuard", "Incident.By.JoinGuard"),
        ("RpcGuard", "Incident.By.RpcGuard"),
        ("LobbyRpcPatch", "Incident.By.LobbyKill"),
        ("ChatCommands", "Incident.By.Command"),
        ("PlayerJoinAndLeftPatch", "Incident.By.JoinCheck"),
        ("OnPlayerJoinedPatch", "Incident.By.JoinCheck"),
    };

    static string KickSource()
    {
        try
        {
            var frames = new System.Diagnostics.StackTrace(2, false).GetFrames();
            if (frames == null) return GetString("Incident.By.Vanilla");
            foreach (var f in frames)
            {
                var t = f.GetMethod()?.DeclaringType;
                for (var x = t; x != null; x = x.DeclaringType)
                {
                    if (x.Namespace == null || !x.Namespace.StartsWith("TownOfHostL") || x == typeof(Incidents) || x.Name.StartsWith("KickPlayerPatch")) continue;
                    foreach (var (type, key) in KickSources)
                        if (x.Name == type) return GetString(key);
                }
            }
        }
        catch { }
        // TOHL のどこからでもない = 本編の画面でホストが手でキックした
        return GetString("Incident.By.Vanilla");
    }

    [PatchBundle(PatchBundles.Core)]
    [HarmonyPatch(typeof(InnerNetClient), nameof(InnerNetClient.KickPlayer))]
    static class KickPlayerPatch
    {
        public static void Prefix([HarmonyArgument(0)] int clientId, [HarmonyArgument(1)] bool ban)
        {
            try
            {
                if (AmongUsClient.Instance == null || !AmongUsClient.Instance.AmHost) return;
                var client = AmongUsClient.Instance.GetClient(clientId);
                var name = client?.PlayerName ?? $"#{clientId}";
                Add(ban ? Kind.Ban : Kind.Kick, string.Format(GetString(ban ? "Incident.Banned" : "Incident.Kicked"), name, KickSource()),
                    client != null ? $"{client.FriendCode} / {client.PlatformData?.Platform}" : null);
            }
            catch (Exception ex) { Logger.Exception(ex, "Incident"); }
        }
    }

    /// <summary>客が抜けた時 (ホストのみ)。いつもの抜け方 (自分で抜けた) とキック・BAN (上で残す) 以外を残す</summary>
    public static void OnPlayerLeft(ClientData data, DisconnectReasons reason)
    {
        if (data == null) return;
        switch (reason)
        {
            case DisconnectReasons.ExitGame:
            case DisconnectReasons.Kicked:
            case DisconnectReasons.Banned:
                return;
            case DisconnectReasons.Hacking:
                Add(Kind.AntiCheat, string.Format(GetString("Incident.ServerAntiCheat"), data.PlayerName), $"{data.FriendCode} / {reason}");
                return;
            default:
                Add(Kind.Leave, string.Format(GetString("Incident.Dropped"), data.PlayerName, reason), data.FriendCode);
                return;
        }
    }
}
