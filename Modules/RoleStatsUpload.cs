using System;
using System.Collections.Generic;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using TownOfHostL.Roles.Core;

namespace TownOfHostL.Modules;

public static class RoleStatsUpload
{
    private const string Tag = "RoleStatsUpload";
    static readonly HttpClient http = new() { Timeout = TimeSpan.FromSeconds(10) };

    public sealed class Entry
    {
        public CustomRoles Role;
        public bool Win;
        public string Hash;
        public int Kills;
        public bool Dead;
    }

    public static void Send(List<Entry> entries, string replay = null)
    {
        try
        {
#if DEBUG
            if (entries != null) return;
#endif
#if !ANDROID
            // 他の MOD の役職を足した試合は、TOHL の役職の集計に混ぜない
            if (GuestMods.GuestHub.Mods.Exists(m => m.Mine.Count > 0)) return;
#endif
            if (entries == null || entries.Count == 0 || !BugReport.SendsToDeveloper) return;
            var fc = BugReport.LocalFriendCode();
            if (string.IsNullOrWhiteSpace(fc)) return;
            var gameId = Guid.NewGuid().ToString("N");
            var players = new List<Dictionary<string, object>>();
            foreach (var e in entries)
            {
                var key = e.Role.Key();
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
                ["gameId"] = gameId,
                ["mode"] = Options.CurrentGameMode.ToString(),
                ["version"] = Main.PluginVersion,
                ["players"] = players,
                ["map"] = GameMap.Base.ToString(),
                ["winner"] = CustomWinnerHolder.WinnerTeam.Key(),
            });
            string replayBody = null;
            if (replay != null)
            {
                var hashes = new List<string>();
                foreach (var e in entries) if (!string.IsNullOrEmpty(e.Hash)) hashes.Add(e.Hash);
                if (hashes.Count > 0) replayBody = JsonSerializer.Serialize(new Dictionary<string, object>
                {
                    ["hostFc"] = fc,
                    ["key"] = RelayKey.Of(fc),
                    ["gameId"] = gameId,
                    ["hashes"] = hashes,
                    ["data"] = replay,
                });
            }
            _ = Post(body, players.Count, replayBody);
        }
        catch (Exception ex) { Logger.Exception(ex, Tag); }
    }

    static async System.Threading.Tasks.Task Post(string body, int count, string replayBody)
    {
        try
        {
            using var content = new StringContent(body, Encoding.UTF8, "application/json");
            using var res = await http.PostAsync(BugReport.RelayUrl + "/stats", content).ConfigureAwait(false);
            Logger.Info($"役職の勝ち負けを送りました ({count} 人): {(int)res.StatusCode}", Tag);
            if (replayBody == null || (int)res.StatusCode != 200) return;
            using var rc = new StringContent(replayBody, Encoding.UTF8, "application/json");
            using var rr = await http.PostAsync(BugReport.RelayUrl + "/replay", rc).ConfigureAwait(false);
            Logger.Info($"リプレイを送りました ({replayBody.Length / 1024} KB): {(int)rr.StatusCode}", Tag);
        }
        catch (Exception ex) { Logger.Warn($"役職の勝ち負け・リプレイを送れない: {ex.Message}", Tag); }
    }
}
