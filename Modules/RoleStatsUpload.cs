using System;
using System.Collections.Generic;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using TownOfHostL.Roles.Core;

namespace TownOfHostL.Modules;

/// <summary>
/// 役職ごとの勝ち負けを報告の鯖 (POST /stats) へ送る。Discord の /rolestats で役職の勝率のランキングを見られる。
/// ・ホストが試合の終わりに 1 回だけ送る (PlayerStats.OnGameEnd から呼ぶ)。廃村 (Draw)・全滅 (None) は送らない
/// ・送るのは役職と勝ち負けだけ (人の名前やフレンドコードは送らない。ホストのフレンドコードは本人の確かめにだけ使う)
/// ・サイトのアカウントに結んだ人の試合の履歴のため、フレンドコードのハッシュ・キル数・死んだかも付ける。鯖は結ばれていない人のハッシュを捨てる (Modules/WebLink)
/// ・役職の勝率を知るための物なので、いつも送る (止める設定と、送る前の知らせは無い)
/// </summary>
public static class RoleStatsUpload
{
    private const string Tag = "RoleStatsUpload";
    static readonly HttpClient http = new() { Timeout = TimeSpan.FromSeconds(10) };

    public sealed class Entry
    {
        public CustomRoles Role;
        public bool Win;
        /// <summary>フレンドコードのハッシュ (WebLink.HashOf)。分からなければ null</summary>
        public string Hash;
        public int Kills;
        public bool Dead;
    }

    public static void Send(List<Entry> entries)
    {
        try
        {
            if (entries == null || entries.Count == 0 || !BugReport.SendsToDeveloper) return;
            var fc = BugReport.LocalFriendCode();
            if (string.IsNullOrWhiteSpace(fc)) return;
            var players = new List<Dictionary<string, object>>();
            foreach (var e in entries)
            {
                var key = e.Role.ToString();
                // 鯖では日本語の名前で出す (無ければ今の言語の名前)
                var name = Translator.GetString(key, SupportedLangs.Japanese);
                if (string.IsNullOrWhiteSpace(name) || name.StartsWith('*')) name = Utils.GetRoleName(e.Role);
                var p = new Dictionary<string, object> { ["role"] = key, ["name"] = name.RemoveHtmlTags(), ["win"] = e.Win, ["kills"] = e.Kills, ["dead"] = e.Dead };
                if (!string.IsNullOrEmpty(e.Hash)) p["h"] = e.Hash;
                players.Add(p);
            }
            var body = JsonSerializer.Serialize(new Dictionary<string, object>
            {
                ["hostFc"] = fc,
                ["key"] = RelayKey.Of(fc),
                ["gameId"] = Guid.NewGuid().ToString("N"),
                ["mode"] = Options.CurrentGameMode.ToString(),
                ["version"] = Main.PluginVersion,
                ["players"] = players,
                ["map"] = GameMap.Base.ToString(),
                ["winner"] = CustomWinnerHolder.WinnerTeam.ToString(),
            });
            _ = Post(body, players.Count);
        }
        catch (Exception ex) { Logger.Exception(ex, Tag); }
    }

    static async System.Threading.Tasks.Task Post(string body, int count)
    {
        try
        {
            using var content = new StringContent(body, Encoding.UTF8, "application/json");
            using var res = await http.PostAsync(BugReport.RelayUrl + "/stats", content).ConfigureAwait(false);
            Logger.Info($"役職の勝ち負けを送りました ({count} 人): {(int)res.StatusCode}", Tag);
        }
        catch (Exception ex) { Logger.Warn($"役職の勝ち負けを送れない: {ex.Message}", Tag); }
    }
}
