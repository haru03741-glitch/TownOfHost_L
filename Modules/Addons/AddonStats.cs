using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using TownOfHostL.SettingsUI;

namespace TownOfHostL.Modules;

/// <summary>
/// アドオンと役職パックの、ダウンロード数と ♥。数えるのは鯖 (src/addonstats.js) で、1 人 1 回。
/// 自分が ♥ を付けた物は TOHL_DATA/addons_like.txt に置く
/// </summary>
internal static class AddonStats
{
    private const string Tag = "AddonStats";
    private static readonly HttpClient http = new() { Timeout = TimeSpan.FromSeconds(8) };
    private static string LikePath => Path.Combine(".", "TOHL_DATA", "addons_like.txt");

    private static Dictionary<string, (int dl, int like)> stats = new();
    private static HashSet<string> liked;
    private static DateTime nextLoad;
    private static Task<Dictionary<string, (int, int)>> loading;
    private static readonly Queue<(string id, string act)> waiting = new();
    private static Task<(string id, string act, string error, int dl, int like)> sending;
    private static DateTime nextSend;

    /// <summary>♥ を押せなかった理由など。無ければ空</summary>
    public static string Error { get; private set; } = "";

    public static (int dl, int like) Of(string id) => stats.GetValueOrDefault(id);

    private static HashSet<string> Liked
    {
        get
        {
            if (liked != null) return liked;
            try { liked = File.Exists(LikePath) ? File.ReadAllLines(LikePath).Where(l => l.Length > 0).ToHashSet() : new(); }
            catch { liked = new(); }
            return liked;
        }
    }
    public static bool IsLiked(string id) => Liked.Contains(id);

    /// <summary>数を読み直す (1 分に 1 回まで)。画面を開いた時に呼ぶ</summary>
    public static void Refresh()
    {
        if (!BugReport.SendsToDeveloper || loading != null || DateTime.UtcNow < nextLoad) return;
        nextLoad = DateTime.UtcNow.AddMinutes(1);
        loading = Task.Run(async () =>
        {
            using var doc = JsonDocument.Parse(await http.GetStringAsync(Addons.Server + "/addons/stats").ConfigureAwait(false));
            return doc.RootElement.GetProperty("s").EnumerateObject().ToDictionary(p => p.Name, p => (p.Value[0].GetInt32(), p.Value[1].GetInt32()));
        });
    }

    /// <summary>入れた (小さなアドオンは、初めて使った) 時に数える。同じ人は鯖が 1 回だけにする</summary>
    public static void Installed(string id) => waiting.Enqueue((id, "dl"));

    /// <summary>♥ を付ける・外す。見た目はすぐ変え、断られたら戻す</summary>
    public static void ToggleLike(string id)
    {
        Error = "";
        bool on = !IsLiked(id);
        // 続けて押した時は、最後の 1 回だけを送る
        var rest = waiting.Where(w => w.id != id || w.act == "dl").ToArray();
        waiting.Clear();
        foreach (var w in rest) waiting.Enqueue(w);
        waiting.Enqueue((id, on ? "like" : "unlike"));
        Mark(id, on);
        var (dl, like) = Of(id);
        stats[id] = (dl, Math.Max(0, like + (on ? 1 : -1)));
    }

    private static void Mark(string id, bool on)
    {
        if (!(on ? Liked.Add(id) : Liked.Remove(id))) return;
        try { File.WriteAllLines(LikePath, Liked); }
        catch (Exception e) { Logger.Warn($"♥ を書けません: {e.Message}", Tag); }
    }

    /// <summary>毎フレーム (メインスレッド)</summary>
    public static void Poll()
    {
        if (loading is { IsCompleted: true })
        {
            if (loading.Status == TaskStatus.RanToCompletion) { stats = loading.Result; AddonsPage.Show(); }
            loading = null;
        }
        if (sending is { IsCompleted: true })
        {
            var (id, act, error, dl, like) = sending.Status == TaskStatus.RanToCompletion ? sending.Result : ("", "", "network", 0, 0);
            sending = null;
            if (error.Length == 0) stats[id] = (dl, like);
            else
            {
                Logger.Warn($"{act} {id}: {error}", Tag);
                if (act is "like" or "unlike")
                {
                    Mark(id, act == "unlike");
                    var (d, l) = Of(id);
                    stats[id] = (d, Math.Max(0, l + (act == "like" ? -1 : 1)));
                    Error = Translator.GetString(error == "key_required" ? "Packs.LikeKey" : "Packs.LikeFailed");
                }
            }
            AddonsPage.Show();
        }
        if (waiting.Count == 0 || sending != null || DateTime.UtcNow < nextSend || !BugReport.SendsToDeveloper) return;
        // フレンドコードはログインが済むまで読めない。読めるまで待つ
        var fc = TitleSystem.NormalizeFriendCode(BugReport.LocalFriendCode());
        if (fc.Length == 0)
        {
            nextSend = DateTime.UtcNow.AddSeconds(5);
            if (waiting.Peek().act == "dl") return;
            var (id, act) = waiting.Dequeue();
            sending = Task.FromResult((id, act, "no_friend_code", 0, 0));
            return;
        }
        nextSend = DateTime.UtcNow.AddSeconds(1.2);
        var (wid, wact) = waiting.Dequeue();
        var body = JsonSerializer.Serialize(new Dictionary<string, string> { ["fc"] = fc, ["key"] = RelayKey.Of(fc), ["id"] = wid, ["act"] = wact });
        sending = Task.Run(async () =>
        {
            try
            {
                using var content = new StringContent(body, Encoding.UTF8, "application/json");
                using var res = await http.PostAsync(Addons.Server + "/addons/act", content).ConfigureAwait(false);
                using var doc = JsonDocument.Parse(await res.Content.ReadAsStringAsync().ConfigureAwait(false));
                var r = doc.RootElement;
                if (!res.IsSuccessStatusCode) return (wid, wact, r.TryGetProperty("error", out var e) ? e.GetString() ?? "error" : "error", 0, 0);
                return (wid, wact, "", r.GetProperty("s")[0].GetInt32(), r.GetProperty("s")[1].GetInt32());
            }
            catch (Exception e) { return (wid, wact, e.Message.Length > 0 ? e.Message : "network", 0, 0); }
        });
    }
}
