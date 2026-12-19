using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using static TownOfHostL.Translator;

namespace TownOfHostL.Modules;

/// <summary>
/// アンケート。運営が Discord の /survey (bot との DM) で作り、部屋の中で /survey で答える。
/// ・答えは報告の鯖 (BugReport.RelayUrl) にフレンドコードごとに 1 つ覚える (1 人 1 回か、後から変えられるかは運営が決める)
/// ・選択肢を 1 つ / 何個でも (上限あり) 選ぶ・自由な文で答える、を運営が決める
/// ・TOHL を入れていない人も、ホストが TOHL なら答えられる (ホストが代わりに鯖へ送る。二つ名の /title と同じ確かめ方)
/// 使い方: /survey (一覧)・/survey 番号 (中身)・/survey 番号 1 3 (選ぶ)・/survey 番号 好きな文 (自由な答え)
///        /survey 番号 +A (ほかの人の自由な答え A に 1 票。もう一度で取り消し)
/// 自由な答えは中身に「みんなの自由な答え」として A・B・C… の印で出る (匿名なら書いた人は出さない)
/// </summary>
public static class Survey
{
    private const string Tag = "Survey";
    static readonly HttpClient http = new() { Timeout = TimeSpan.FromSeconds(8) };
    static string BaseUrl => BugReport.SendsToDeveloper ? BugReport.RelayUrl : "";

    sealed class Poll
    {
        public int Id;
        public string Q = "", QEn = "";
        public List<string> Choices = new(), ChoicesEn = new();
        public bool Multi, Free, Revote, Results;
        public int Max;
        public long Until;
        public List<int> Counts;
        public int Texts, Voters;
        public List<int> MyChoices;
        public string MyText;
        /// <summary>自分の自由な答え (何個も書けるアンケートでは全部)</summary>
        public List<string> MyTexts = new();
        /// <summary>1 人が書ける自由な答えの数</summary>
        public int FreeMax = 1;
        public bool Anon = true;
        public List<FreeAnswer> Frees = new();
        public int FreeCount;
    }
    /// <summary>みんなの自由な答え (K: A・B…の印・N: 票 = 書いた人 + 1 票入れた人・By: 書いた人 (匿名なら空))</summary>
    sealed class FreeAnswer
    {
        public string K = "", T = "", By = "";
        public int N;
        public bool Mine, Liked;
    }

    static Poll ReadPoll(JsonElement e)
    {
        static List<string> Strs(JsonElement e, string name)
            => e.TryGetProperty(name, out var a) && a.ValueKind == JsonValueKind.Array ? a.EnumerateArray().Select(x => (x.GetString() ?? "").RemoveHtmlTags()).ToList() : new();
        static List<int> Ints(JsonElement e, string name)
            => e.TryGetProperty(name, out var a) && a.ValueKind == JsonValueKind.Array ? a.EnumerateArray().Where(x => x.ValueKind == JsonValueKind.Number).Select(x => x.GetInt32()).ToList() : null;
        static bool Bool(JsonElement e, string name) => e.TryGetProperty(name, out var b) && b.ValueKind == JsonValueKind.True;
        static string Str(JsonElement e, string name) => e.TryGetProperty(name, out var s) && s.ValueKind == JsonValueKind.String ? (s.GetString() ?? "").RemoveHtmlTags() : "";
        var p = new Poll
        {
            Id = e.TryGetProperty("id", out var id) && id.ValueKind == JsonValueKind.Number ? id.GetInt32() : 0,
            Q = Str(e, "q"),
            QEn = Str(e, "qEn"),
            Choices = Strs(e, "choices"),
            ChoicesEn = Strs(e, "choicesEn"),
            Multi = Bool(e, "multi"),
            Free = Bool(e, "free"),
            Revote = Bool(e, "revote"),
            Results = Bool(e, "results"),
            Max = e.TryGetProperty("max", out var m) && m.ValueKind == JsonValueKind.Number ? m.GetInt32() : 0,
            FreeMax = e.TryGetProperty("fmax", out var fm) && fm.ValueKind == JsonValueKind.Number ? Math.Max(1, fm.GetInt32()) : 1,
            Until = e.TryGetProperty("until", out var u) && u.ValueKind == JsonValueKind.Number ? u.GetInt64() : 0,
            Counts = Ints(e, "counts"),
            Texts = e.TryGetProperty("texts", out var t) && t.ValueKind == JsonValueKind.Number ? t.GetInt32() : 0,
            Voters = e.TryGetProperty("voters", out var v) && v.ValueKind == JsonValueKind.Number ? v.GetInt32() : 0,
        };
        if (e.TryGetProperty("mine", out var mine) && mine.ValueKind == JsonValueKind.Object)
        {
            p.MyChoices = Ints(mine, "c") ?? new();
            p.MyText = Str(mine, "t");
            p.MyTexts = Strs(mine, "ts");
            if (p.MyTexts.Count == 0 && !string.IsNullOrEmpty(p.MyText)) p.MyTexts.Add(p.MyText);
        }
        if (p.ChoicesEn.Count != p.Choices.Count) p.ChoicesEn = new();
        p.Anon = !e.TryGetProperty("anon", out var an) || an.ValueKind != JsonValueKind.False;
        if (e.TryGetProperty("frees", out var fr) && fr.ValueKind == JsonValueKind.Array)
            foreach (var f in fr.EnumerateArray())
                p.Frees.Add(new FreeAnswer
                {
                    K = Str(f, "k"), T = Str(f, "t"), By = Str(f, "by"),
                    N = f.TryGetProperty("n", out var fn) && fn.ValueKind == JsonValueKind.Number ? fn.GetInt32() : 1,
                    Mine = Bool(f, "mine"), Liked = Bool(f, "liked"),
                });
        p.FreeCount = e.TryGetProperty("freeCount", out var fcn) && fcn.ValueKind == JsonValueKind.Number ? fcn.GetInt32() : p.Frees.Count;
        return p;
    }

    static async Task<List<Poll>> FetchPolls(string fc)
    {
        using var res = await http.GetAsync($"{BaseUrl}/polls?fc={Uri.EscapeDataString(fc)}").ConfigureAwait(false);
        if (!res.IsSuccessStatusCode) return null;
        using var doc = JsonDocument.Parse(await res.Content.ReadAsStringAsync().ConfigureAwait(false));
        var list = new List<Poll>();
        if (doc.RootElement.TryGetProperty("polls", out var arr) && arr.ValueKind == JsonValueKind.Array)
            foreach (var e in arr.EnumerateArray()) list.Add(ReadPoll(e));
        return list;
    }

    /// <summary>ほかの人の自由な答えに 1 票 (もう一度で取り消し)。liked: 入れたか・n: 今の票</summary>
    static async Task<(int code, string error, bool liked, int n, string t, Poll poll)> PostLike(string fc, string hostFc, string key, int id, string k)
    {
        var body = JsonSerializer.Serialize(new Dictionary<string, object> { ["fc"] = fc, ["hostFc"] = hostFc ?? "", ["key"] = key, ["id"] = id, ["k"] = k });
        using var content = new StringContent(body, Encoding.UTF8, "application/json");
        using var res = await http.PostAsync($"{BaseUrl}/polls/like", content).ConfigureAwait(false);
        string error = "", t = "";
        bool liked = false;
        int n = 0;
        Poll poll = null;
        try
        {
            using var doc = JsonDocument.Parse(await res.Content.ReadAsStringAsync().ConfigureAwait(false));
            var r = doc.RootElement;
            if (r.TryGetProperty("error", out var e)) error = e.GetString() ?? "";
            liked = r.TryGetProperty("liked", out var l) && l.ValueKind == JsonValueKind.True;
            if (r.TryGetProperty("n", out var nn) && nn.ValueKind == JsonValueKind.Number) n = nn.GetInt32();
            if (r.TryGetProperty("t", out var tt) && tt.ValueKind == JsonValueKind.String) t = (tt.GetString() ?? "").RemoveHtmlTags();
            if (r.TryGetProperty("poll", out var p) && p.ValueKind == JsonValueKind.Object) poll = ReadPoll(p);
        }
        catch { }
        return ((int)res.StatusCode, error, liked, n, t, poll);
    }

    static async Task<(int code, string error, int max, Poll poll)> PostVote(string fc, string hostFc, string key, int id, List<int> choices, string text, string name)
    {
        var body = JsonSerializer.Serialize(new Dictionary<string, object>
        {
            ["fc"] = fc,
            ["hostFc"] = hostFc ?? "",
            ["key"] = key,
            ["id"] = id,
            ["choices"] = choices,
            ["text"] = text ?? "",
            ["name"] = name ?? "",
        });
        using var content = new StringContent(body, Encoding.UTF8, "application/json");
        using var res = await http.PostAsync($"{BaseUrl}/polls/vote", content).ConfigureAwait(false);
        string error = "";
        int max = 0;
        Poll poll = null;
        try
        {
            using var doc = JsonDocument.Parse(await res.Content.ReadAsStringAsync().ConfigureAwait(false));
            var r = doc.RootElement;
            if (r.TryGetProperty("error", out var e)) error = e.GetString() ?? "";
            if (r.TryGetProperty("max", out var m) && m.ValueKind == JsonValueKind.Number) max = m.GetInt32();
            if (r.TryGetProperty("poll", out var p) && p.ValueKind == JsonValueKind.Object) poll = ReadPoll(p);
        }
        catch { }
        return ((int)res.StatusCode, error, max, poll);
    }

    // =====================================================================
    //  文を作る
    // =====================================================================
    /// <summary>
    /// 質問と選択肢の言葉。自分の画面なら自分の言語で、ほかの人へ送る時は (その人の言語が分からないので) 英語もあれば並べる
    /// </summary>
    static string Question(Poll p, bool forOther)
        => p.QEn.Length == 0 ? p.Q : forOther ? $"{p.Q} <size=80%>/ {p.QEn}</size>" : IsJapanese() ? p.Q : p.QEn;
    static string Choice(Poll p, int i, bool forOther)
        => p.ChoicesEn.Count == 0 ? p.Choices[i] : forOther ? $"{p.Choices[i]} <size=80%>/ {p.ChoicesEn[i]}</size>" : IsJapanese() ? p.Choices[i] : p.ChoicesEn[i];

    static string Rules(Poll p)
    {
        var parts = new List<string>();
        if (p.Choices.Count > 0)
            parts.Add(p.Multi ? (p.Max > 0 ? string.Format(GetString("Survey.RuleMultiMax"), p.Max) : GetString("Survey.RuleMulti")) : GetString("Survey.RuleOne"));
        if (p.Free) parts.Add(p.FreeMax > 1 ? string.Format(GetString("Survey.RuleFreeMax"), p.FreeMax) : GetString("Survey.RuleFree"));
        parts.Add(GetString(p.Revote ? "Survey.RuleRevote" : "Survey.RuleOnce"));
        if (p.Until > 0)
        {
            var left = DateTimeOffset.FromUnixTimeMilliseconds(p.Until) - DateTimeOffset.UtcNow;
            parts.Add(string.Format(GetString("Survey.RuleUntil"), left.TotalHours >= 1 ? $"{(int)left.TotalHours}h{left.Minutes:00}m" : $"{Math.Max(1, (int)Math.Ceiling(left.TotalMinutes))}m"));
        }
        return string.Join(GetString("Survey.RuleSep"), parts);
    }

    static string ListText(List<Poll> polls, bool forOther)
    {
        if (polls.Count == 0) return GetString("Survey.None");
        var sb = new StringBuilder($"<b>{GetString("Survey.ListHeader")}</b>\n");
        foreach (var p in polls)
        {
            sb.Append($"<b>#{p.Id}</b> {Question(p, forOther)}");
            if (p.MyChoices != null) sb.Append(" <color=#7cff7c>✔</color>");
            sb.Append('\n');
        }
        sb.Append(GetString("Survey.ListHint"));
        return sb.ToString();
    }

    static string DetailText(Poll p, bool forOther)
    {
        var sb = new StringBuilder($"<b>#{p.Id} {Question(p, forOther)}</b>\n");
        sb.Append("<size=80%>").Append(Rules(p)).Append("</size>\n");
        bool showCounts = p.Results && p.Counts != null && p.Counts.Count == p.Choices.Count;
        for (int i = 0; i < p.Choices.Count; i++)
        {
            bool mine = p.MyChoices != null && p.MyChoices.Contains(i);
            sb.Append(mine ? "<color=#7cff7c>★</color> " : "　").Append(i + 1).Append(". ").Append(Choice(p, i, forOther));
            if (showCounts) sb.Append($" <color=#aaaaaa>({p.Counts[i]})</color>");
            sb.Append('\n');
        }
        if (p.Results) sb.Append(string.Format(GetString("Survey.Voters"), p.Voters)).Append('\n');
        if (p.Free && p.Frees.Count > 0)
        {
            // みんなの自由な答え: ★ 自分の答え・+1 自分が 1 票入れた答え (匿名なら書いた人は出さない)
            sb.Append("<b>").Append(GetString(p.Anon ? "Survey.FreeHeaderAnon" : "Survey.FreeHeader")).Append("</b>\n");
            foreach (var f in p.Frees)
            {
                sb.Append(f.Mine ? "<color=#7cff7c>★</color> " : f.Liked ? "<color=#ff7cb0>+1</color> " : "　");
                sb.Append("<b>").Append(f.K).Append("</b>. ").Append(f.T.Length > 60 ? f.T.Substring(0, 60) + "…" : f.T);
                sb.Append($" <color=#ffd27c>({string.Format(GetString("Survey.FreeVotes"), f.N)})</color>");
                if (!p.Anon && f.By.Length > 0) sb.Append($" <size=80%><color=#aaaaaa>― {f.By}</color></size>");
                sb.Append('\n');
            }
            if (p.FreeCount > p.Frees.Count) sb.Append(string.Format(GetString("Survey.FreeMore"), p.FreeCount - p.Frees.Count)).Append('\n');
            sb.Append("<size=80%>").Append(string.Format(GetString("Survey.LikeHint"), p.Id, p.Frees.FirstOrDefault(f => !f.Mine)?.K ?? "A")).Append("</size>\n");
        }
        if (p.MyChoices != null)
        {
            foreach (var t in p.MyTexts) sb.Append(string.Format(GetString("Survey.MyText"), t)).Append('\n');
            sb.Append(GetString(p.Revote ? "Survey.AnsweredCanChange" : "Survey.Answered"));
            // 何個も書けるアンケート: あと何個書けるか
            if (p.Free && p.FreeMax > 1 && p.MyTexts.Count < p.FreeMax)
                sb.Append('\n').Append(string.Format(GetString("Survey.FreeLeft"), p.FreeMax - p.MyTexts.Count, p.Id));
        }
        else sb.Append(string.Format(GetString(p.Choices.Count == 0 ? "Survey.HowToFree" : p.Free ? "Survey.HowToBoth" : "Survey.HowTo"), p.Id));
        return sb.ToString();
    }

    // =====================================================================
    //  /survey
    // =====================================================================
    /// <summary>TOHL を入れた人 (ホストも) が自分で打った時。返事は自分の画面だけに出る</summary>
    public static void LocalCommand(ChatCommandContext c)
        => Run(c, TitleSystem.NormalizeFriendCode(BugReport.FriendCodeOf(PlayerControl.LocalPlayer)), null, false, msg => RunOnMain(() => HostNote.Post(msg)));

    /// <summary>TOHL を入れていない人が打った時 (ホストが代わりに鯖へ送り、返事はその人にだけ送る)</summary>
    public static void RemoteCommand(ChatCommandContext c)
    {
        var to = c.Player.PlayerId;
        Run(c, TitleSystem.NormalizeFriendCode(BugReport.FriendCodeOf(c.Player)), TitleSystem.NormalizeFriendCode(BugReport.LocalFriendCode()), true,
            msg => RunOnMain(() => Utils.SendMessageAutoSplit(msg, true, GetString("Survey.Header"), sendTo: to)));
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

    /// <summary>"1 3"・"1,3" の後ろに文が続く形を、選んだ番号 (0 から) と文に分ける</summary>
    static (List<int> choices, string text) ParseAnswer(string[] words, Poll p)
    {
        var choices = new List<int>();
        int i = 0;
        for (; i < words.Length; i++)
        {
            var nums = words[i].Split(new[] { ',', '、', '，' }, StringSplitOptions.RemoveEmptyEntries);
            if (nums.Length == 0 || !nums.All(n => int.TryParse(n, out _))) break;
            // 選択肢の無い (自由に書くだけの) アンケートでは、数字も文として扱う
            if (p.Choices.Count == 0) break;
            choices.AddRange(nums.Select(n => int.Parse(n) - 1));
        }
        var text = string.Join(" ", words.Skip(i)).Trim();
        return (choices, text);
    }

    static async void Run(ChatCommandContext c, string fc, string hostFc, bool forOther, Action<string> reply)
    {
        try
        {
            if (BaseUrl.Length == 0) { reply(GetString("Survey.NoServer")); return; }
            if (fc.Length == 0) { reply(GetString("Survey.NoFriendCode")); return; }
            // 代わりに送る時はホストの鍵 (二つ名と同じ)。鍵の読み書きはメインスレッドで
            var key = RelayKey.Of(hostFc ?? fc);
            var words = c.Args.Skip(1).Where(w => w.Length > 0).Select(w => w.Normalize(NormalizationForm.FormKC)).ToArray();
            // 自由な答えを書いた人の名前 (匿名でないアンケートで出す)。ゲームの物なので、待つ前 (メインスレッド) に読む
            var name = (c.Player?.Data?.PlayerName ?? "").RemoveHtmlTags();

            var polls = await FetchPolls(fc).ConfigureAwait(false);
            if (polls == null) { reply(GetString("Survey.ServerError")); return; }
            if (words.Length == 0) { reply(ListText(polls, forOther)); return; }

            if (!int.TryParse(words[0].TrimStart('#'), out var id))
            {
                // 番号を省いた時: 受付中が 1 つだけなら、それへの答えとみなす
                if (polls.Count != 1) { reply(GetString("Survey.NeedNumber") + "\n" + ListText(polls, forOther)); return; }
                id = polls[0].Id;
                words = new[] { id.ToString() }.Concat(words).ToArray();
            }
            var p = polls.FirstOrDefault(x => x.Id == id);
            if (p == null) { reply(string.Format(GetString("Survey.NotFound"), id) + "\n" + ListText(polls, forOther)); return; }
            if (words.Length == 1) { reply(DetailText(p, forOther)); return; }

            // /survey 番号 +A … ほかの人の自由な答えに 1 票 (もう一度で取り消し)
            if (words.Length == 2 && words[1].Length >= 2 && words[1][0] == '+' && words[1].Skip(1).All(char.IsLetter))
            {
                var k = words[1].Substring(1).ToUpperInvariant();
                if (!p.Free) { reply(string.Format(GetString("Survey.NoFree"), p.Choices.Count)); return; }
                var (lcode, lerror, liked, n, t, lafter) = await PostLike(fc, hostFc, key, p.Id, k).ConfigureAwait(false);
                if (lcode == 200)
                {
                    reply(string.Format(GetString(liked ? "Survey.Liked" : "Survey.Unliked"), k, t, n) + "\n" + DetailText(lafter ?? p, forOther));
                    return;
                }
                reply(lerror switch
                {
                    "own_answer" => GetString("Survey.LikeOwn"),
                    "no_answer" => string.Format(GetString("Survey.LikeNone"), k, p.Id),
                    "closed" => GetString("Survey.Closed"),
                    "key_required" => GetString("Title.KeyRequired"),
                    "no_poll" => string.Format(GetString("Survey.NotFound"), p.Id),
                    _ => GetString(lcode == 429 ? "Survey.TooFast" : "Survey.ServerError"),
                });
                return;
            }

            var (choices, text) = ParseAnswer(words.Skip(1).ToArray(), p);
            if (choices.Any(x => x < 0 || x >= p.Choices.Count)) { reply(string.Format(GetString("Survey.BadChoice"), p.Choices.Count)); return; }
            if (text.Length > 0 && !p.Free) { reply(string.Format(GetString("Survey.NoFree"), p.Choices.Count)); return; }

            var wait = AntiSpam.Check(fc, "survey", 2, 10);
            if (wait > 0) { reply(string.Format(GetString("AntiSpam.Wait"), wait)); return; }
            var (code, error, max, after) = await PostVote(fc, hostFc, key, p.Id, choices.Distinct().ToList(), text, name).ConfigureAwait(false);
            if (code == 200)
            {
                var head = p.FreeMax > 1 && p.MyChoices != null && text.Length > 0
                    ? string.Format(GetString("Survey.FreeAdded"), after?.MyTexts.Count ?? p.MyTexts.Count + 1, p.FreeMax)
                    : GetString(error == "" && after != null && p.MyChoices != null ? "Survey.Changed" : "Survey.Voted");
                reply(head + "\n" + DetailText(after ?? p, forOther));
                return;
            }
            reply(error switch
            {
                "already_voted" => GetString("Survey.AlreadyVoted"),
                "closed" => GetString("Survey.Closed"),
                "one_only" => GetString("Survey.OneOnly"),
                "too_many" => string.Format(GetString("Survey.TooMany"), max),
                "free_full" => string.Format(GetString("Survey.FreeFull"), max),
                "free_same" => GetString("Survey.FreeSame"),
                "empty" => string.Format(GetString("Survey.HowTo"), p.Id),
                "no_free" => string.Format(GetString("Survey.NoFree"), p.Choices.Count),
                "bad_choice" => string.Format(GetString("Survey.BadChoice"), p.Choices.Count),
                "key_required" => GetString("Title.KeyRequired"),
                "no_poll" => string.Format(GetString("Survey.NotFound"), p.Id),
                _ => GetString(code == 429 ? "Survey.TooFast" : "Survey.ServerError"),
            });
        }
        catch (Exception e)
        {
            Logger.Warn($"/survey で失敗: {e.Message}", Tag);
            reply(GetString("Survey.ServerError"));
        }
    }
}
