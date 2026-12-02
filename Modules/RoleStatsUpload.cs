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
/// ・ホストの設定 ShareRoleStats で止められる。初めて部屋を立てた時に、送ることと止め方を知らせてから送る
/// </summary>
public static class RoleStatsUpload
{
    private const string Tag = "RoleStatsUpload";
    static readonly HttpClient http = new() { Timeout = TimeSpan.FromSeconds(10) };

    public sealed class Entry
    {
        public CustomRoles Role;
        public bool Win;
    }

    public static void Send(List<Entry> entries)
    {
        try
        {
            if (entries == null || entries.Count == 0 || !BugReport.SendsToDeveloper) return;
            if (Options.ShareRoleStats != null && !Options.ShareRoleStats.GetBool()) return;
            // 送ることと止め方を知らせる前は送らない (BugReport の HostLogNoticePatch が初めて部屋を立てた時に知らせる)
            if (!Main.RoleStatsNoticeShown.Value) return;
            var fc = BugReport.LocalFriendCode();
            if (string.IsNullOrWhiteSpace(fc)) return;
            var players = new List<Dictionary<string, object>>();
            foreach (var e in entries)
            {
                var key = e.Role.ToString();
                // 鯖では日本語の名前で出す (無ければ今の言語の名前)
                var name = Translator.GetString(key, SupportedLangs.Japanese);
                if (string.IsNullOrWhiteSpace(name) || name.StartsWith('*')) name = Utils.GetRoleName(e.Role);
                players.Add(new() { ["role"] = key, ["name"] = name.RemoveHtmlTags(), ["win"] = e.Win });
            }
            var body = JsonSerializer.Serialize(new Dictionary<string, object>
            {
                ["hostFc"] = fc,
                ["key"] = RelayKey.Of(fc),
                ["gameId"] = Guid.NewGuid().ToString("N"),
                ["mode"] = Options.CurrentGameMode.ToString(),
                ["version"] = Main.PluginVersion,
                ["players"] = players,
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
