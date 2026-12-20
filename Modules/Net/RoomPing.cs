using System;
using System.Collections.Generic;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using HarmonyLib;
using UnityEngine;
using TownOfHostL.Core.Modes;

namespace TownOfHostL.Modules.Net;

/// <summary>
/// サイトの「今 TOHL で遊んでいる人数」「これまでの参加人数」のため、TOHL を入れたホストの部屋の人数を報告の鯖へ送る (POST /rooms/ping)。
/// ・ホストがオンラインの部屋 (ロビー・試合) にいる間だけ、1 分ごとに送る。人数が変わった時は 15 秒おいてすぐ送る
/// ・送るのは人数・ロビーか試合か・部屋の人のフレンドコードのハッシュ (WebLink.HashOf。フレンドコードそのものと名前は送らない)
/// ・鯖は 3 分送られて来ない部屋を数えない (部屋を閉じた時に送れなくても、そのうち消える)
/// ・送る物は起動時の知らせ (DataNotice の Report.HostLogNotice) に書いてある
/// </summary>
public static class RoomPing
{
    private const string Tag = "RoomPing";
    static readonly HttpClient http = new() { Timeout = TimeSpan.FromSeconds(10) };
    const float Interval = 60f, Quick = 15f;

    static float lastSent = -999f;
    static int lastCount = -1;
    static bool lastGame;
    static bool sending;

    static void Tick()
    {
        if (!BugReport.SendsToDeveloper || AmongUsClient.Instance == null || !AmongUsClient.Instance.AmHost || !GameStates.IsOnlineGame) { lastCount = -1; return; }
        if (!GameStates.IsLobby && !GameStates.IsInGame) return;
        var now = Time.realtimeSinceStartup;
        var players = Main.AllPlayerControls;
        int n = 0;
        foreach (var pc in players) if (pc != null && pc.Data != null && !pc.Data.Disconnected) n++;
        bool game = GameStates.IsInGame;
        var wait = n != lastCount || game != lastGame ? Quick : Interval;
        if (sending || now - lastSent < wait) return;
        var fc = BugReport.LocalFriendCode();
        if (string.IsNullOrWhiteSpace(fc)) return;
        var hashes = new List<string>();
        foreach (var pc in players)
        {
            if (pc == null || pc.Data == null || pc.Data.Disconnected) continue;
            var h = WebLink.HashOf(BugReport.FriendCodeOf(pc));
            if (!string.IsNullOrEmpty(h)) hashes.Add(h);
        }
        lastSent = now;
        lastCount = n;
        lastGame = game;
        var body = JsonSerializer.Serialize(new Dictionary<string, object>
        {
            ["hostFc"] = fc,
            ["key"] = RelayKey.Of(fc),
            ["n"] = n,
            ["st"] = game ? "game" : "lobby",
            ["hashes"] = hashes,
            ["version"] = Main.PluginVersion,
        });
        _ = Post(body, n);
    }

    static async System.Threading.Tasks.Task Post(string body, int n)
    {
        sending = true;
        try
        {
            using var content = new StringContent(body, Encoding.UTF8, "application/json");
            using var res = await http.PostAsync(BugReport.RelayUrl + "/rooms/ping", content).ConfigureAwait(false);
            Logger.Info($"部屋の人数を送りました ({n} 人): {(int)res.StatusCode}", Tag);
        }
        catch (Exception ex) { Logger.Warn($"部屋の人数を送れない: {ex.Message}", Tag); }
        finally { sending = false; }
    }

    [PatchBundle(PatchBundles.Core)]
    [HarmonyPatch(typeof(HudManager), nameof(HudManager.Update))]
    static class HudPatch
    {
        public static void Postfix()
        {
            try { Tick(); }
            catch (Exception e) { Logger.Exception(e, Tag); }
        }
    }
}
