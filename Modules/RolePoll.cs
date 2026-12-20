using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using static TownOfHostL.Translator;

namespace TownOfHostL.Modules;

/// <summary>
/// 役職アンケート。運営が Discord の /poll roles で作り、「ゲームでも答える」を ON にした物だけ、部屋の中で /rolepoll で答えられる。
/// ・票は Discord のボタンと同じ所に入る (ゲームの票はフレンドコードで 1 人 1 役職 1 票。フレンドコードが無い人は答えられない)
/// ・TOHL を入れていない人も、ホストが TOHL なら答えられる (ホストが代わりに鯖へ送る。/survey と同じ確かめ方)
/// 使い方: /rolepoll (一覧)・/rolepoll 番号 (役職の一覧)・/rolepoll 番号 3+ 5- 7? 9x (3 ほしい・5 いらない・7 どっちでも・9 取り消し)
///        番号は「3,4,5+」でまとめられる。受付中が 1 つだけなら アンケートの番号は省ける
/// </summary>
public static class RolePoll
{
    private const string Tag = "RolePoll";
    static readonly HttpClient http = new() { Timeout = TimeSpan.FromSeconds(8) };
    static string BaseUrl => BugReport.SendsToDeveloper ? BugReport.RelayUrl : "";

    sealed class Role { public string N = "", D = "", T = ""; public int W, X, M; }
    sealed class Poll
    {
        public int Id, Voters;
        public string Title = "", Desc = "";
        public bool Neutral;
        /// <summary>リストラの役職アンケート (残す / 消す)</summary>
        public bool Cut;
        public long Until;
        public List<Role> Roles = new();
        public Dictionary<int, int> Mine = new();
    }

    static Poll ReadPoll(JsonElement e)
    {
        static string Str(JsonElement e, string name) => e.TryGetProperty(name, out var s) && s.ValueKind == JsonValueKind.String ? (s.GetString() ?? "").RemoveHtmlTags() : "";
        static int Int(JsonElement e, string name) => e.TryGetProperty(name, out var n) && n.ValueKind == JsonValueKind.Number ? n.GetInt32() : 0;
        var p = new Poll
        {
            Id = Int(e, "id"),
            Voters = Int(e, "voters"),
            Title = Str(e, "title"),
            Desc = Str(e, "desc"),
            Neutral = e.TryGetProperty("neutral", out var nt) && nt.ValueKind == JsonValueKind.True,
            Cut = e.TryGetProperty("mode", out var md) && md.ValueKind == JsonValueKind.String && md.GetString() == "cut",
            Until = e.TryGetProperty("until", out var u) && u.ValueKind == JsonValueKind.Number ? u.GetInt64() : 0,
        };
        if (e.TryGetProperty("roles", out var rs) && rs.ValueKind == JsonValueKind.Array)
            foreach (var r in rs.EnumerateArray())
                p.Roles.Add(new Role { N = Str(r, "n"), D = Str(r, "d"), T = Str(r, "t"), W = Int(r, "w"), X = Int(r, "x"), M = Int(r, "m") });
        if (e.TryGetProperty("mine", out var mine) && mine.ValueKind == JsonValueKind.Object)
            foreach (var kv in mine.EnumerateObject())
                if (int.TryParse(kv.Name, out var i) && kv.Value.ValueKind == JsonValueKind.Number) p.Mine[i] = kv.Value.GetInt32();
        return p;
    }

    static async Task<List<Poll>> FetchPolls(string fc)
    {
        using var res = await http.GetAsync($"{BaseUrl}/rolepolls?fc={Uri.EscapeDataString(fc)}").ConfigureAwait(false);
        if (!res.IsSuccessStatusCode) return null;
        using var doc = JsonDocument.Parse(await res.Content.ReadAsStringAsync().ConfigureAwait(false));
        var list = new List<Poll>();
        if (doc.RootElement.TryGetProperty("polls", out var arr) && arr.ValueKind == JsonValueKind.Array)
            foreach (var e in arr.EnumerateArray()) list.Add(ReadPoll(e));
        return list;
    }

    static async Task<(int code, string error, Poll poll)> PostVote(string fc, string hostFc, string key, int id, Dictionary<string, string> votes)
    {
        var body = JsonSerializer.Serialize(new Dictionary<string, object> { ["fc"] = fc, ["hostFc"] = hostFc ?? "", ["key"] = key, ["id"] = id, ["votes"] = votes });
        using var content = new StringContent(body, Encoding.UTF8, "application/json");
        using var res = await http.PostAsync($"{BaseUrl}/rolepolls/vote", content).ConfigureAwait(false);
        string error = "";
        Poll poll = null;
        try
        {
            using var doc = JsonDocument.Parse(await res.Content.ReadAsStringAsync().ConfigureAwait(false));
            var r = doc.RootElement;
            if (r.TryGetProperty("error", out var e)) error = e.GetString() ?? "";
            if (r.TryGetProperty("poll", out var p) && p.ValueKind == JsonValueKind.Object) poll = ReadPoll(p);
        }
        catch { }
        return ((int)res.StatusCode, error, poll);
    }

    // =====================================================================
    //  文を作る
    // =====================================================================
    static string Mark(Poll p, int i) => p.Mine.TryGetValue(i, out var v)
        ? v switch { 1 => "<color=#7cff7c>◎</color>", -1 => "<color=#ff7c7c>×</color>", _ => "<color=#cccccc>△</color>" }
        : "<color=#ffd27c>□</color>";

    static string ListText(List<Poll> polls)
    {
        if (polls.Count == 0) return GetString("RolePoll.None");
        var sb = new StringBuilder($"<b>{GetString("RolePoll.ListHeader")}</b>\n");
        foreach (var p in polls)
            sb.Append($"<b>#{p.Id}</b> {p.Title} <size=80%><color=#aaaaaa>({string.Format(GetString("RolePoll.Progress"), p.Mine.Count, p.Roles.Count)})</color></size>\n");
        sb.Append(GetString("RolePoll.ListHint"));
        return sb.ToString();
    }

    static string RoleLine(Poll p, int i)
    {
        var r = p.Roles[i];
        var d = r.D.Length > 40 ? r.D.Substring(0, 40) + "…" : r.D;
        var sb = new StringBuilder();
        sb.Append(Mark(p, i)).Append(' ').Append(i + 1).Append(". ");
        if (r.T.Length > 0) sb.Append("<color=#ffd27c>[").Append(r.T).Append("]</color> ");
        sb.Append("<b>").Append(r.N).Append("</b>");
        sb.Append($" <size=80%><color=#7cff7c>+{r.W}</color> <color=#ff7c7c>-{r.X}</color>{(p.Neutral ? $" <color=#cccccc>?{r.M}</color>" : "")}</size>");
        if (d.Length > 0) sb.Append($"\n　　<size=70%><color=#aaaaaa>{d}</color></size>");
        return sb.ToString();
    }

    /// <summary>まだ答えていない役職: 「あと 3 個: 2, 5, 9」 (多い時は前の 25 個)。全部答えていればお礼</summary>
    static string Unanswered(Poll p)
    {
        var left = Enumerable.Range(0, p.Roles.Count).Where(i => !p.Mine.ContainsKey(i)).ToList();
        if (left.Count == 0) return $"<color=#7cff7c>{GetString("RolePoll.AllDone")}</color>";
        var nums = string.Join(", ", left.Take(25).Select(i => (i + 1).ToString())) + (left.Count > 25 ? " …" : "");
        return $"<color=#ffd27c>{string.Format(GetString("RolePoll.Left"), left.Count, nums)}</color>";
    }

    static string HowTo(Poll p) => string.Format(GetString(p.Cut ? "RolePoll.CutHowTo" : "RolePoll.HowTo"), p.Id, p.Neutral ? GetString("RolePoll.HowToNeutral") : "");

    static string DetailText(Poll p)
    {
        var sb = new StringBuilder($"<b>#{p.Id} {p.Title}</b>\n");
        if (p.Desc.Length > 0) sb.Append("<size=80%>").Append(p.Desc).Append("</size>\n");
        sb.Append("<size=75%>").Append(GetString((p.Cut ? "RolePoll.Cut" : "RolePoll.") + (p.Neutral ? "LegendNeutral" : "Legend"))).Append("</size>\n");
        for (int i = 0; i < p.Roles.Count; i++) sb.Append(RoleLine(p, i)).Append('\n');
        sb.Append("<b>").Append(string.Format(GetString("RolePoll.Progress"), p.Mine.Count, p.Roles.Count)).Append("</b>").Append(GetString("Survey.RuleSep"))
          .Append(string.Format(GetString("Survey.Voters"), p.Voters)).Append('\n');
        sb.Append(Unanswered(p)).Append('\n');
        sb.Append("<size=80%>").Append(HowTo(p)).Append("</size>");
        return sb.ToString();
    }

    // =====================================================================
    //  /rolepoll
    // =====================================================================
    /// <summary>TOHL を入れた人 (ホストも) が自分で打った時。返事は自分の画面だけに出る</summary>
    public static void LocalCommand(ChatCommandContext c)
        => Run(c, TitleSystem.NormalizeFriendCode(BugReport.FriendCodeOf(PlayerControl.LocalPlayer)), null, msg => RunOnMain(() => HostNote.Post(msg)));

    /// <summary>TOHL を入れていない人が打った時 (ホストが代わりに鯖へ送り、返事はその人にだけ送る)</summary>
    public static void RemoteCommand(ChatCommandContext c)
    {
        var to = c.Player.PlayerId;
        Run(c, TitleSystem.NormalizeFriendCode(BugReport.FriendCodeOf(c.Player)), TitleSystem.NormalizeFriendCode(BugReport.LocalFriendCode()),
            msg => RunOnMain(() => Utils.SendMessageAutoSplit(msg, true, GetString("RolePoll.Header"), sendTo: to)));
    }

    // 通信の後はワーカーのスレッドなので、ゲームの物に触る返事はメインスレッドへ戻す
    static readonly System.Collections.Concurrent.ConcurrentQueue<Action> mainQueue = new();
    static void RunOnMain(Action a) => mainQueue.Enqueue(a);
    [HarmonyLib.HarmonyPatch(typeof(HudManager), nameof(HudManager.Update))]
    [TownOfHostL.Core.Modes.PatchBundle(TownOfHostL.Core.Modes.PatchBundles.Core)]
    static class DrainPatch
    {
        public static void Postfix()
        {
            while (mainQueue.TryDequeue(out var a))
            {
                try { a(); } catch (Exception e) { Logger.Exception(e, Tag); }
            }
        }
    }

    // 「3+」「+3」「3,4-」「5?」「7x」「3ほしい」の形。値: w ほしい・n いらない・m どっちでも・x 取り消し
    static readonly Regex VoteWord = new(@"^(?<pre>[+\-?x×])?(?<nums>\d+(?:[,、，]\d+)*)(?<post>[+\-?x×]|ほしい|いらない|どっちでも|取り消し|とりけし)?$", RegexOptions.Compiled);
    static string ValueOf(string s) => s switch
    {
        "+" or "ほしい" => "w",
        "-" or "いらない" => "n",
        "?" or "どっちでも" => "m",
        "x" or "×" or "取り消し" or "とりけし" => "x",
        _ => "",
    };
    static bool LooksLikeVote(string w) => VoteWord.IsMatch(w) && !w.All(char.IsDigit);

    static async void Run(ChatCommandContext c, string fc, string hostFc, Action<string> reply)
    {
        try
        {
            if (BaseUrl.Length == 0) { reply(GetString("Survey.NoServer")); return; }
            if (fc.Length == 0) { reply(GetString("RolePoll.NoFriendCode")); return; }
            var key = RelayKey.Of(hostFc ?? fc);
            var words = c.Args.Skip(1).Where(w => w.Length > 0).Select(w => w.Normalize(NormalizationForm.FormKC).ToLowerInvariant()).ToArray();

            var polls = await FetchPolls(fc).ConfigureAwait(false);
            if (polls == null) { reply(GetString("Survey.ServerError")); return; }
            if (words.Length == 0) { reply(ListText(polls)); return; }

            var first = words[0].TrimStart('#');
            if (!(first.Length > 0 && first.All(char.IsDigit) && int.TryParse(first, out var id)))
            {
                // アンケートの番号を省いた時: 受付中が 1 つだけなら、それへの答えとみなす
                if (polls.Count != 1 || !LooksLikeVote(words[0])) { reply(GetString("RolePoll.NeedNumber") + "\n" + ListText(polls)); return; }
                id = polls[0].Id;
                words = new[] { id.ToString() }.Concat(words).ToArray();
            }
            var p = polls.FirstOrDefault(x => x.Id == id);
            if (p == null) { reply(string.Format(GetString("RolePoll.NotFound"), id) + "\n" + ListText(polls)); return; }
            if (words.Length == 1) { reply(DetailText(p)); return; }

            var votes = new Dictionary<string, string>();
            foreach (var w in words.Skip(1))
            {
                var m = VoteWord.Match(w);
                var pre = m.Groups["pre"].Success ? m.Groups["pre"].Value : "";
                var post = m.Groups["post"].Success ? m.Groups["post"].Value : "";
                // 頭と後ろのどちらか片方にだけ印がある物
                if (!m.Success || (pre.Length > 0) == (post.Length > 0)) { reply(string.Format(GetString("RolePoll.BadWord"), w) + "\n" + HowTo(p)); return; }
                var val = ValueOf(pre.Length > 0 ? pre : post);
                if (val == "m" && !p.Neutral) { reply(GetString("RolePoll.NoNeutral") + "\n" + HowTo(p)); return; }
                foreach (var n in m.Groups["nums"].Value.Split(new[] { ',', '、', '，' }, StringSplitOptions.RemoveEmptyEntries))
                {
                    var i = int.Parse(n) - 1;
                    if (i < 0 || i >= p.Roles.Count) { reply(string.Format(GetString("RolePoll.BadRole"), p.Roles.Count)); return; }
                    votes[i.ToString()] = val;
                }
            }

            var wait = AntiSpam.Check(fc, "rolepoll", 2, 15);
            if (wait > 0) { reply(string.Format(GetString("AntiSpam.Wait"), wait)); return; }
            var (code, error, after) = await PostVote(fc, hostFc, key, p.Id, votes).ConfigureAwait(false);
            if (code == 200 && after != null)
            {
                var sb = new StringBuilder($"<b>{GetString("RolePoll.Voted")}</b> #{after.Id} {after.Title}\n");
                foreach (var i in votes.Keys.Select(int.Parse).Distinct().OrderBy(x => x))
                    if (i < after.Roles.Count) sb.Append(RoleLine(after, i)).Append('\n');
                sb.Append("<b>").Append(string.Format(GetString("RolePoll.Progress"), after.Mine.Count, after.Roles.Count)).Append("</b>\n").Append(Unanswered(after));
                if (after.Mine.Count < after.Roles.Count) sb.Append("\n<size=80%>").Append(string.Format(GetString("RolePoll.SeeAll"), after.Id)).Append("</size>");
                reply(sb.ToString());
                return;
            }
            reply(error switch
            {
                "closed" => GetString("Survey.Closed"),
                "bad_role" => string.Format(GetString("RolePoll.BadRole"), p.Roles.Count),
                "no_neutral" => GetString("RolePoll.NoNeutral"),
                "key_required" => GetString("Title.KeyRequired"),
                "bad_friend_code" => GetString("RolePoll.NoFriendCode"),
                "no_poll" => string.Format(GetString("RolePoll.NotFound"), p.Id),
                _ => GetString(code == 429 ? "Survey.TooFast" : "Survey.ServerError"),
            });
        }
        catch (Exception e)
        {
            Logger.Warn($"/rolepoll で失敗: {e.Message}", Tag);
            reply(GetString("Survey.ServerError"));
        }
    }
}
