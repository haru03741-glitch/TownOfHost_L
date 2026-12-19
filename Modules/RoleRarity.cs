using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using TownOfHostL.Roles.Core;
using UnityEngine;
using static TownOfHostL.Translator;

namespace TownOfHostL.Modules;

/// <summary>
/// 役職のレアリティのアンケート (試合の後)。
/// ・ホストは試合の終わりに、その試合で 1 人ずつに付いた役職と属性 (バフ・デバフ) を報告の鯖へ送る (POST /rarity/game・フレンドコードのハッシュごと)
/// ・ロビーに戻ったら、ホストが 1 人ずつに「あなたの役職はどれぐらいレアだったと思うか」を S・A・B・C で聞く
///   (/rr で答える。TOHL を入れていない人も、ホストが代わりに鯖へ送る。二つ名の /ti と同じ確かめ方)。Web でも最近の試合の分に答えられる
/// ・答えは鯖で役職ごとに集計し (1 試合で 1 人 1 回・同じ役職への答えは上書き)、役職の説明の From の下に「レアリティ: A (平均 3.2・12 票)」と出す。
///   すべての票の平均から段を出す (1 票でもあれば出す・票の無い役職だけ「—」)。答えた時はその場で、ほかの人の票は 2 分ごとに読み直す
/// 使い方: /rr (さっきの試合の役職と、自分の答え)・/rr A C (上から順に)・/rr 2 S (2 番だけ)
/// フレンドコードの無い人 (ゲスト・空・取れない人) は投票できない (聞かない・/rr も断る。鯖も断る)
/// </summary>
public static class RoleRarity
{
    private const string Tag = "RoleRarity";
    static readonly HttpClient http = new() { Timeout = TimeSpan.FromSeconds(8) };
    static string BaseUrl => BugReport.SendsToDeveloper ? BugReport.RelayUrl : "";
    static readonly string[] Grades = { "S", "A", "B", "C" };
    /// <summary>鯖と同じ形のフレンドコード (名前#4 桁) か。ゲストや空は false</summary>
    static bool HasFriendCode(string fc) => !string.IsNullOrEmpty(fc) && System.Text.RegularExpressions.Regex.IsMatch(fc, @"^[a-z0-9]{2,16}#\d{4}$", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
    static readonly Dictionary<string, string> GradeColor = new() { ["S"] = "#ffcf4d", ["A"] = "#c48bff", ["B"] = "#6fb6ff", ["C"] = "#b8c0cc" };

    // ================= 集計の控え (役職の説明に出す) =================
    sealed class Stat { public string Grade = ""; public int Votes; public double Avg; }
    static volatile Dictionary<string, Stat> stats = new();
    static float nextFetch;
    static bool fetching;

    /// <summary>役職の説明 (Utils.FromLine) に足す 1 行。鯖を使わない時・まだ読んでいない時は空</summary>
    public static string Line(CustomRoles role)
    {
        if (BaseUrl.Length == 0) return "";
        var map = stats;
        if (map.Count == 0 && fetching) return "";
        map.TryGetValue(role.ToString(), out var s);
        if (s == null || s.Grade.Length == 0 || s.Votes == 0)
            return "\n" + GetString("RoleRarity.LineNone");
        return "\n" + string.Format(GetString("RoleRarity.Line"), $"<color={GradeColor[s.Grade]}><b>{s.Grade}</b></color>",
            s.Avg.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture), s.Votes);
    }

    static async void FetchStats()
    {
        if (fetching || BaseUrl.Length == 0) return;
        fetching = true;
        try
        {
            using var res = await http.GetAsync($"{BaseUrl}/rarity").ConfigureAwait(false);
            if (!res.IsSuccessStatusCode) return;
            using var doc = JsonDocument.Parse(await res.Content.ReadAsStringAsync().ConfigureAwait(false));
            var root = doc.RootElement;
            var map = new Dictionary<string, Stat>();
            if (root.TryGetProperty("roles", out var roles) && roles.ValueKind == JsonValueKind.Object)
                foreach (var p in roles.EnumerateObject()) map[p.Name] = ReadStat(p.Value);
            stats = map;
        }
        catch (Exception e) { Logger.Warn($"レアリティを引けない: {e.Message}", Tag); }
        finally { fetching = false; }
    }

    static Stat ReadStat(JsonElement v)
    {
        var g = v.TryGetProperty("g", out var gv) && gv.ValueKind == JsonValueKind.String ? gv.GetString() ?? "" : "";
        var n = v.TryGetProperty("n", out var nv) && nv.ValueKind == JsonValueKind.Number ? nv.GetInt32() : 0;
        var a = v.TryGetProperty("avg", out var av) && av.ValueKind == JsonValueKind.Number ? av.GetDouble() : 0;
        return new Stat { Grade = Array.IndexOf(Grades, g) >= 0 ? g : "", Votes = n, Avg = a };
    }

    /// <summary>答えた返事に入っている、数え直した段を控えに入れる (次の役職の説明からすぐ変わる)</summary>
    static void ApplyStats(JsonElement root)
    {
        if (!root.TryGetProperty("stats", out var st) || st.ValueKind != JsonValueKind.Object) return;
        var map = new Dictionary<string, Stat>(stats);
        foreach (var p in st.EnumerateObject()) map[p.Name] = ReadStat(p.Value);
        stats = map;
    }

    // ================= 試合の終わり (ホスト・PlayerStats.OnGameEnd から) =================
    sealed class Ask { public byte Id; public List<CustomRoles> Roles; }
    static List<Ask> asks;
    static float askAt;

    /// <summary>keysAtStart は試合の始めに控えた PlayerId → フレンドコード (PlayerStats)</summary>
    public static void OnGameEnd(IReadOnlyDictionary<byte, string> keysAtStart)
    {
        try
        {
            if (BaseUrl.Length == 0 || AmongUsClient.Instance == null || !AmongUsClient.Instance.AmHost) return;
            var hostFc = BugReport.LocalFriendCode();
            if (string.IsNullOrWhiteSpace(hostFc)) return;
            var players = new List<Dictionary<string, object>>();
            var list = new List<Ask>();
            foreach (var pc in Main.AllPlayerControls)
            {
                // フレンドコードの無い人は入れない (投票できないので聞かない)
                if (pc == null || !keysAtStart.TryGetValue(pc.PlayerId, out var key) || !HasFriendCode(TitleSystem.NormalizeFriendCode(key))) continue;
                var state = PlayerState.GetByPlayerId(pc.PlayerId);
                if (state == null) continue;
                var roles = new List<CustomRoles>();
                var main = state.GetNowMainRole();
                if (main is not (CustomRoles.NotAssigned or CustomRoles.GM)) roles.Add(main);
                if (state.SubRoles != null)
                    foreach (var sub in state.SubRoles)
                        if (sub != CustomRoles.NotAssigned && !roles.Contains(sub)) roles.Add(sub);
                if (roles.Count == 0) continue;
                if (roles.Count > 6) roles = roles.Take(6).ToList();
                var h = WebLink.HashOf(key);
                if (h == null) continue;
                players.Add(new() { ["h"] = h, ["roles"] = roles.Select(r => r.ToString()).ToList() });
                list.Add(new Ask { Id = pc.PlayerId, Roles = roles });
            }
            if (players.Count == 0) return;
            var body = JsonSerializer.Serialize(new Dictionary<string, object>
            {
                ["hostFc"] = hostFc,
                ["key"] = RelayKey.Of(hostFc),
                ["gameId"] = Guid.NewGuid().ToString("N"),
                ["players"] = players,
            });
            asks = list;
            askAt = Time.realtimeSinceStartup + 7f;
            _ = Post(body);
        }
        catch (Exception e) { Logger.Exception(e, Tag); }
    }

    static async Task Post(string body)
    {
        try
        {
            using var content = new StringContent(body, Encoding.UTF8, "application/json");
            using var res = await http.PostAsync($"{BaseUrl}/rarity/game", content).ConfigureAwait(false);
            Logger.Info($"役職のレアリティのアンケートの試合を送りました: {(int)res.StatusCode}", Tag);
            if (!res.IsSuccessStatusCode) asks = null;
        }
        catch (Exception e) { asks = null; Logger.Warn($"レアリティの試合を送れない: {e.Message}", Tag); }
    }

    static string RoleText(CustomRoles r) => Utils.ColorString(Utils.GetRoleColor(r), Utils.GetRoleName(r))
        + (r.IsBuffAddOn() ? GetString("RoleRarity.Buff") : r.IsDebuffAddOn() ? GetString("RoleRarity.Debuff") : "");

    /// <summary>ロビーに戻ってから、1 人ずつに聞く (ホストの画面が落ち着いてから)</summary>
    static void AskNow()
    {
        var list = asks;
        asks = null;
        if (list == null || !AmongUsClient.Instance.AmHost) return;
        foreach (var a in list)
        {
            var pc = Utils.GetPlayerById(a.Id);
            if (pc == null || pc.Data == null || pc.Data.Disconnected) continue;
            var sb = new StringBuilder(GetString("RoleRarity.Ask")).Append('\n');
            for (int i = 0; i < a.Roles.Count; i++) sb.Append(i + 1).Append(". ").Append(RoleText(a.Roles[i])).Append('\n');
            sb.Append(GetString(a.Roles.Count > 1 ? "RoleRarity.AskHintMany" : "RoleRarity.AskHintOne"));
            if (pc.AmOwner) HostNote.PostSystem(GetString("RoleRarity.Header"), sb.ToString());
            else Utils.SendMessageAutoSplit(sb.ToString(), true, GetString("RoleRarity.Header"), sendTo: a.Id);
        }
    }

    // ================= /rr =================
    /// <summary>TOHL を入れた人 (ホストも) が自分で打った時</summary>
    public static void LocalCommand(ChatCommandContext c)
        => Run(c, TitleSystem.NormalizeFriendCode(BugReport.FriendCodeOf(PlayerControl.LocalPlayer)), null, msg => RunOnMain(() => HostNote.PostSystem(GetString("RoleRarity.Header"), msg)));

    /// <summary>TOHL を入れていない人が打った時 (ホストが代わりに鯖へ送り、返事はその人にだけ送る)</summary>
    public static void RemoteCommand(ChatCommandContext c)
    {
        var to = c.Player.PlayerId;
        Run(c, TitleSystem.NormalizeFriendCode(BugReport.FriendCodeOf(c.Player)), TitleSystem.NormalizeFriendCode(BugReport.LocalFriendCode()),
            msg => RunOnMain(() => Utils.SendMessageAutoSplit(msg, true, GetString("RoleRarity.Header"), sendTo: to)));
    }

    static async void Run(ChatCommandContext c, string fc, string hostFc, Action<string> reply)
    {
        try
        {
            if (BaseUrl.Length == 0) { reply(GetString("Title.NoServer")); return; }
            if (!GameStates.IsLobby) { reply(GetString("Title.LobbyOnly")); return; }
            // フレンドコードの無い人 (ゲスト・空・取れない人) は投票できない
            if (!HasFriendCode(fc)) { reply(GetString("RoleRarity.NoFriendCode")); return; }
            var words = c.Args.Skip(1).SelectMany(w => w.Split(new[] { ' ', ',', '、' }, StringSplitOptions.RemoveEmptyEntries)).ToArray();
            var wait = AntiSpam.Check(fc, "rarity", 1.5, 10);
            if (wait > 0) { reply(string.Format(GetString("AntiSpam.Wait"), wait)); return; }
            // 鍵の読み書きはメインスレッドで (この後はワーカーのスレッド)
            var key = RelayKey.Of(hostFc ?? fc);

            var game = await FetchMine(fc).ConfigureAwait(false);
            if (game == null) { reply(GetString("RoleRarity.NoGame")); return; }
            if (words.Length == 0) { reply(Show(game, false)); return; }

            var votes = ParseVotes(words, game.Roles.Count);
            if (votes == null) { reply(GetString(game.Roles.Count > 1 ? "RoleRarity.AskHintMany" : "RoleRarity.AskHintOne")); return; }
            var body = new Dictionary<string, object>
            {
                ["fc"] = fc, ["hostFc"] = hostFc ?? "", ["key"] = key, ["gameId"] = game.Id,
                ["votes"] = votes.ToDictionary(v => game.Roles[v.Key].Id, v => v.Value),
            };
            using var content = new StringContent(JsonSerializer.Serialize(body), Encoding.UTF8, "application/json");
            using var res = await http.PostAsync($"{BaseUrl}/rarity/vote", content).ConfigureAwait(false);
            var text = await res.Content.ReadAsStringAsync().ConfigureAwait(false);
            if (!res.IsSuccessStatusCode)
            {
                var err = "";
                try { using var d = JsonDocument.Parse(text); err = d.RootElement.TryGetProperty("error", out var e) ? e.GetString() ?? "" : ""; } catch { }
                reply(err switch
                {
                    "key_required" => GetString("Title.KeyRequired"),
                    "no_game" => GetString("RoleRarity.NoGame"),
                    "no_friend_code" => GetString("RoleRarity.NoFriendCode"),
                    "maintenance" => GetString("Title.Maintenance"),
                    _ => GetString((int)res.StatusCode == 429 ? "Title.TooFast" : "Title.ServerError"),
                });
                return;
            }
            using var doc = JsonDocument.Parse(text);
            ApplyStats(doc.RootElement);
            var after = ReadGame(doc.RootElement.GetProperty("game"));
            reply(after == null ? GetString("RoleRarity.Thanks") : Show(after, true));
        }
        catch (Exception e) { Logger.Warn($"レアリティに答えられない: {e.Message}", Tag); reply(GetString("Title.ServerError")); }
    }

    /// <summary>"A C" (上から順に) か "2 S" / "1 A 3 C" (番号と段)。番号は 0 から。読めなければ null</summary>
    static Dictionary<int, string> ParseVotes(string[] words, int count)
    {
        static string G(string w) { var u = w.Trim().ToUpperInvariant(); return Array.IndexOf(Grades, u) >= 0 ? u : null; }
        var votes = new Dictionary<int, string>();
        if (words.All(w => G(w) != null))
        {
            if (words.Length > count) return null;
            for (int i = 0; i < words.Length; i++) votes[i] = G(words[i]);
            return votes;
        }
        if (words.Length % 2 != 0) return null;
        for (int i = 0; i < words.Length; i += 2)
        {
            if (!int.TryParse(words[i], out var n) || n < 1 || n > count) return null;
            var g = G(words[i + 1]);
            if (g == null) return null;
            votes[n - 1] = g;
        }
        return votes.Count > 0 ? votes : null;
    }

    sealed class GameRoles { public string Id = ""; public List<(string Id, string Mine)> Roles = new(); }

    static GameRoles ReadGame(JsonElement g)
    {
        if (g.ValueKind != JsonValueKind.Object) return null;
        var r = new GameRoles { Id = g.TryGetProperty("g", out var id) ? id.GetString() ?? "" : "" };
        if (g.TryGetProperty("roles", out var roles) && roles.ValueKind == JsonValueKind.Array)
            foreach (var x in roles.EnumerateArray())
                r.Roles.Add((x.TryGetProperty("id", out var i) ? i.GetString() ?? "" : "", x.TryGetProperty("mine", out var m) ? m.GetString() ?? "" : ""));
        return r.Roles.Count > 0 ? r : null;
    }

    static async Task<GameRoles> FetchMine(string fc)
    {
        using var res = await http.GetAsync($"{BaseUrl}/rarity/mine?fc={Uri.EscapeDataString(fc)}").ConfigureAwait(false);
        if (!res.IsSuccessStatusCode) return null;
        using var doc = JsonDocument.Parse(await res.Content.ReadAsStringAsync().ConfigureAwait(false));
        return doc.RootElement.TryGetProperty("game", out var g) ? ReadGame(g) : null;
    }

    static string Show(GameRoles game, bool thanks)
    {
        var sb = new StringBuilder(GetString(thanks ? "RoleRarity.Thanks" : "RoleRarity.Ask")).Append('\n');
        for (int i = 0; i < game.Roles.Count; i++)
        {
            var (id, mine) = game.Roles[i];
            var name = Enum.TryParse<CustomRoles>(id, out var role) ? RoleText(role) : id;
            sb.Append(i + 1).Append(". ").Append(name);
            if (mine.Length > 0 && GradeColor.TryGetValue(mine, out var col)) sb.Append($"  <color={col}><b>{mine}</b></color>");
            sb.Append('\n');
        }
        sb.Append(GetString(game.Roles.Count > 1 ? "RoleRarity.AskHintMany" : "RoleRarity.AskHintOne"));
        return sb.ToString();
    }

    // ================= メインスレッドへ戻す・ときどき動く =================
    static readonly ConcurrentQueue<Action> mainQueue = new();
    static void RunOnMain(Action a) => mainQueue.Enqueue(a);

    [HarmonyLib.HarmonyPatch(typeof(HudManager), nameof(HudManager.Update))]
    [TownOfHostL.Core.Modes.PatchBundle(TownOfHostL.Core.Modes.PatchBundles.Core)]
    static class UpdatePatch
    {
        public static void Postfix()
        {
            while (mainQueue.TryDequeue(out var a))
            {
                try { a(); } catch (Exception e) { Logger.Exception(e, Tag); }
            }
            try
            {
                var now = Time.realtimeSinceStartup;
                // 集計は 2 分ごと (ロビーの間)。自分の答えは返事ですぐ入る
                if (now >= nextFetch && GameStates.IsLobby && BaseUrl.Length > 0) { nextFetch = now + 120f; FetchStats(); }
                if (asks != null && GameStates.IsLobby && now >= askAt) AskNow();
            }
            catch (Exception e) { Logger.Exception(e, Tag); asks = null; }
        }
    }
}
