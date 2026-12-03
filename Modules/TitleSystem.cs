using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using HarmonyLib;
using TMPro;
using UnityEngine;
using static TownOfHostL.Translator;

namespace TownOfHostL.Modules;

/// <summary>
/// 二つ名 (ロビーで名前の上に出る称号)。TownOfHost-hamo の二つ名 (Modules/TitleSystem.cs) を元にした。
/// ・誰が何を持っているかは報告の鯖 (BugReport.RelayUrl) にフレンドコードで覚えてある。
///   作る・配る・外すは運営が Discord の /title (bot との DM でも使える) で行う
/// ・どれを付けるかも鯖に覚える (/title 番号)。付けられるのは持っている物だけで、鯖が確かめる
/// ・TOHL を入れた人の画面では、付けている二つ名の一覧 (フレンドコードのハッシュ → 二つ名) を鯖から引き、
///   部屋の人と手元で照らし合わせて名前の上に出す (ロビーの間だけ・部屋の人のフレンドコードは送らない)。
///   hamo と違い、付けた二つ名を電文で配らないので、TOHL を入れていないホストの部屋でも見える
/// ・TOHL を入れていない人も、ホストが TOHL なら /title で選べる (ホストが代わりに鯖へ送る)
/// </summary>
public static class TitleSystem
{
    private const string Tag = "TitleSystem";

    sealed class Title
    {
        public string Id = "";
        public string Name = "";
        public string Color = "#ffffff";
    }

    static readonly HttpClient http = new() { Timeout = TimeSpan.FromSeconds(8) };
    static string BaseUrl => BugReport.SendsToDeveloper ? BugReport.RelayUrl : "";
    static bool IsConfigured => BaseUrl.Length > 0;

    /// <summary>付けている二つ名 (フレンドコード (小文字) のハッシュ → 二つ名)</summary>
    static readonly ConcurrentDictionary<string, Title> roomTitles = new();
    /// <summary>名前の上に出す物 (PlayerId → 二つ名)。メインスレッドだけで触る</summary>
    static readonly Dictionary<byte, Title> shown = new();

    // 通信の後の続きはワーカーのスレッドで動くので、ゲームの物に触る処理はメインスレッドへ戻す
    static readonly ConcurrentQueue<Action> mainQueue = new();
    static void RunOnMain(Action a) => mainQueue.Enqueue(a);
    static void DrainMain()
    {
        while (mainQueue.TryDequeue(out var a))
        {
            try { a(); } catch (Exception e) { Logger.Exception(e, Tag); }
        }
    }

    static string lastKey = "";
    static float refreshAt = -1f;
    static float nextPoll;
    static bool fetching;
    static bool refetch;
    const float PollSeconds = 60f;

    public static string NormalizeFriendCode(string raw) => string.IsNullOrWhiteSpace(raw) ? "" : raw.Trim().ToLowerInvariant();
    static string FriendCodeOf(PlayerControl pc) => NormalizeFriendCode(BugReport.FriendCodeOf(pc));

    static bool IsValidId(string id)
        => !string.IsNullOrEmpty(id) && id.Length <= 32
           && id.All(c => c is (>= 'a' and <= 'z') or (>= 'A' and <= 'Z') or (>= '0' and <= '9') or '_' or '-');

    static string Colored(Title t)
    {
        var color = (t.Color ?? "#ffffff").Trim();
        if (!color.StartsWith("#")) color = "#" + color;
        // 色の欄に別のタグを入れられないよう、#RRGGBB の形だけ通す
        if (color.Length != 7 || !color.Skip(1).All(Uri.IsHexDigit)) color = "#ffffff";
        return $"<color={color}>{t.Name.RemoveHtmlTags()}</color>";
    }

    // 部屋に来た人のハッシュ (毎回計算し直さない)
    static readonly ConcurrentDictionary<string, string> hashes = new();
    static string HashOf(string fc) => hashes.GetOrAdd(fc, x => HashAuth.CalculateHash("tohl-title:" + x)[..32]);

    // 一覧をまだ配っていない鯖には、しばらく聞かない
    static DateTime listRetryAt = DateTime.MinValue;

    // =====================================================================
    //  鯖との通信
    // =====================================================================
    static Title ReadTitle(JsonElement e) => new()
    {
        Id = e.TryGetProperty("id", out var id) ? id.GetString() ?? "" : "",
        Name = e.TryGetProperty("name", out var n) ? n.GetString() ?? "" : "",
        Color = e.TryGetProperty("color", out var c) ? c.GetString() ?? "#ffffff" : "#ffffff",
    };

    /// <summary>部屋の人の付けている二つ名を引き直す</summary>
    static async void FetchRoom(List<string> fcs)
    {
        // 引いている間に顔ぶれが変わった分は、終わってから引き直す
        if (fetching) { refetch = true; return; }
        if (!IsConfigured) return;
        fetching = true;
        try
        {
            var fresh = new Dictionary<string, Title>();
            if (fcs.Count > 0)
            {
                if (DateTime.UtcNow < listRetryAt) return;
                using var res = await http.GetAsync($"{BaseUrl}/titles/list").ConfigureAwait(false);
                if (res.StatusCode == System.Net.HttpStatusCode.NotFound) listRetryAt = DateTime.UtcNow.AddMinutes(30);
                if (!res.IsSuccessStatusCode) { Logger.Warn($"二つ名を引けない: {(int)res.StatusCode}", Tag); return; }
                using var doc = JsonDocument.Parse(await res.Content.ReadAsStringAsync().ConfigureAwait(false));
                if (doc.RootElement.TryGetProperty("titles", out var titles) && titles.ValueKind == JsonValueKind.Object)
                    foreach (var p in titles.EnumerateObject())
                    {
                        var t = ReadTitle(p.Value);
                        if (t.Name.Length > 0) fresh[p.Name] = t;
                    }
            }
            roomTitles.Clear();
            foreach (var kv in fresh) roomTitles[kv.Key] = kv.Value;
            RunOnMain(RebuildShown);
        }
        catch (Exception e) { Logger.Warn($"二つ名を引けない: {e.Message}", Tag); }
        finally
        {
            fetching = false;
            if (refetch) { refetch = false; RefreshSoon(); }
        }
    }

    static async Task<(List<Title> owned, string selected)> FetchMine(string fc)
    {
        using var res = await http.GetAsync($"{BaseUrl}/titles/mine?fc={Uri.EscapeDataString(fc)}").ConfigureAwait(false);
        if (!res.IsSuccessStatusCode) return (null, "");
        using var doc = JsonDocument.Parse(await res.Content.ReadAsStringAsync().ConfigureAwait(false));
        var list = new List<Title>();
        if (doc.RootElement.TryGetProperty("titles", out var arr) && arr.ValueKind == JsonValueKind.Array)
            foreach (var e in arr.EnumerateArray()) list.Add(ReadTitle(e));
        var sel = doc.RootElement.TryGetProperty("selected", out var s) ? s.GetString() ?? "" : "";
        return (list, sel);
    }

    /// <param name="hostFc">ホストが代わりに送る時のホストのフレンドコード (自分の分なら null)</param>
    static async Task<(int code, string error)> PostSelect(string fc, string id, string hostFc, string key)
    {
        var body = JsonSerializer.Serialize(new Dictionary<string, string> { ["fc"] = fc, ["id"] = id ?? "", ["hostFc"] = hostFc ?? "", ["key"] = key });
        using var content = new StringContent(body, Encoding.UTF8, "application/json");
        using var res = await http.PostAsync($"{BaseUrl}/titles/select", content).ConfigureAwait(false);
        var error = "";
        try
        {
            using var doc = JsonDocument.Parse(await res.Content.ReadAsStringAsync().ConfigureAwait(false));
            if (doc.RootElement.TryGetProperty("error", out var e)) error = e.GetString() ?? "";
        }
        catch { }
        return ((int)res.StatusCode, error);
    }

    /// <summary>二つ名を引く (運営が Discord の /title gacha_add で入れた物から 1 つもらう)</summary>
    static async Task<(int code, string error, Title title, long next)> PostDraw(string fc, string hostFc, string key)
    {
        var body = JsonSerializer.Serialize(new Dictionary<string, string> { ["fc"] = fc, ["hostFc"] = hostFc ?? "", ["key"] = key });
        using var content = new StringContent(body, Encoding.UTF8, "application/json");
        using var res = await http.PostAsync($"{BaseUrl}/titles/draw", content).ConfigureAwait(false);
        string error = "";
        Title title = null;
        long next = 0;
        try
        {
            using var doc = JsonDocument.Parse(await res.Content.ReadAsStringAsync().ConfigureAwait(false));
            var r = doc.RootElement;
            if (r.TryGetProperty("error", out var e)) error = e.GetString() ?? "";
            if (r.TryGetProperty("title", out var t) && t.ValueKind == JsonValueKind.Object) title = ReadTitle(t);
            if (r.TryGetProperty("next", out var n) && n.ValueKind == JsonValueKind.Number) next = n.GetInt64();
        }
        catch { }
        return ((int)res.StatusCode, error, title, next);
    }

    /// <summary>次に引けるまでの残り (例: 3 時間 20 分)</summary>
    static string Remaining(long nextMs)
    {
        var left = DateTimeOffset.FromUnixTimeMilliseconds(nextMs) - DateTimeOffset.UtcNow;
        if (left < TimeSpan.FromMinutes(1)) left = TimeSpan.FromMinutes(1);
        return left.TotalHours >= 1
            ? string.Format(GetString("Title.HoursMinutes"), (int)left.TotalHours, left.Minutes)
            : string.Format(GetString("Title.Minutes"), (int)Math.Ceiling(left.TotalMinutes));
    }

    // =====================================================================
    //  ロビーの間 (自分の FixedUpdate から毎フレーム呼ぶ)
    // =====================================================================
    static float nextRosterCheck;
    static void Tick()
    {
        if (!mainQueue.IsEmpty) DrainMain();
        if (!GameStates.IsLobby)
        {
            lastKey = "";
            refreshAt = -1f;
            return;
        }
        // 顔ぶれの確かめは 0.5 秒ごとで足りる (毎フレームだと全員のフレンドコードを並べ直すことになる)
        bool due = (refreshAt > 0f && Time.time >= refreshAt) || Time.time >= nextPoll;
        if (!due && Time.time < nextRosterCheck) return;
        nextRosterCheck = Time.time + 0.5f;
        // 部屋の顔ぶれが変わったら、少し待ってから引き直す (入ってすぐはフレンドコードがまだ無いことがある)
        var fcs = Main.AllPlayerControls.Select(FriendCodeOf).Where(fc => fc.Length > 0).Distinct().OrderBy(fc => fc, StringComparer.Ordinal).ToList();
        var key = string.Join(",", fcs);
        if (key != lastKey)
        {
            lastKey = key;
            refreshAt = Time.time + 1.5f;
            RebuildShown();
        }
        if ((refreshAt > 0f && Time.time >= refreshAt) || Time.time >= nextPoll)
        {
            refreshAt = -1f;
            nextPoll = Time.time + PollSeconds;
            FetchRoom(fcs.Take(15).ToList());
        }
    }

    /// <summary>引き直しを急ぐ (/title で付け替えた時)</summary>
    static void RefreshSoon() => RunOnMain(() => refreshAt = Time.time + 0.2f);

    static void RebuildShown()
    {
        shown.Clear();
        foreach (var pc in Main.AllPlayerControls)
        {
            if (pc == null) continue;
            var fc = FriendCodeOf(pc);
            if (fc.Length > 0 && roomTitles.TryGetValue(HashOf(fc), out var t)) shown[pc.PlayerId] = t;
        }
    }

    /// <summary>その人の付けている二つ名 (色付き・無ければ null)。ウェルカムメッセージなどで使う</summary>
    public static string ShownTitleOf(PlayerControl pc)
        => pc != null && shown.TryGetValue(pc.PlayerId, out var t) ? Colored(t) : null;

    // =====================================================================
    //  名前の上に出す
    // =====================================================================
    const string ObjectName = "TOHL_TitleText";

    /// <summary>二つ名の字を作った名前 (nameText の場所)。作っていない人は探さずに済ませる</summary>
    static readonly HashSet<IntPtr> tagged = new();

    static void UpdateNameTag(PlayerControl pc)
    {
        if (pc == null) return;
        if (pc.AmOwner) Tick();
        bool want = GameStates.IsLobby && shown.ContainsKey(pc.PlayerId);
        // 二つ名の無い人・ロビーの外で、字を作っていなければ何もしない (ほとんどの時はここで終わる)
        if (!want && tagged.Count == 0) return;
        // 名前の上の字は 1 秒に 10 回直せば足りる。人ごとにずらす
        int step = (int)Math.Round(Time.fixedTime / Time.fixedDeltaTime);
        if ((step + pc.PlayerId) % 5 != 0) return;
        var nameText = pc.cosmetics?.nameText;
        if (nameText == null) return;
        if (!want && !tagged.Contains(nameText.Pointer)) return;

        var tr = nameText.transform.Find(ObjectName);
        string text = want && shown.TryGetValue(pc.PlayerId, out var t) ? Colored(t) : null;
        if (text == null)
        {
            if (tr != null && tr.gameObject.activeSelf) tr.gameObject.SetActive(false);
            tagged.Remove(nameText.Pointer);
            return;
        }
        if (tagged.Count > 64) tagged.Clear();
        tagged.Add(nameText.Pointer);
        TextMeshPro tmp;
        if (tr == null)
        {
            tmp = UnityEngine.Object.Instantiate(nameText, nameText.transform);
            // 写した名前の下の物 (役職の字など) は要らない
            for (int i = tmp.transform.childCount - 1; i >= 0; i--)
                UnityEngine.Object.Destroy(tmp.transform.GetChild(i).gameObject);
            tmp.transform.localScale = Vector3.one * 0.8f;
            tmp.gameObject.name = ObjectName;
        }
        else tmp = tr.GetComponent<TextMeshPro>();
        if (tmp == null) return;
        // 名前は何行にもなる (公開の部屋の版の行・名前の後ろの字など) ので、名前の字の一番上より少し上に置く
        float top = nameText.textBounds.size.y > 0f ? nameText.textBounds.max.y : 0.1f;
        tmp.transform.localPosition = new Vector3(0f, top + 0.12f, 0f);
        tmp.fontSize = nameText.fontSize;
        tmp.gameObject.SetActive(true);
        tmp.enabled = true;
        if (tmp.text != text) tmp.text = text;
    }

    [HarmonyPatch(typeof(PlayerControl), nameof(PlayerControl.FixedUpdate))]
    [TownOfHostL.Core.Modes.PatchBundle(TownOfHostL.Core.Modes.PatchBundles.Core)]
    static class NameTagPatch
    {
        public static void Postfix(PlayerControl __instance)
        {
            try { UpdateNameTag(__instance); }
            catch (Exception e) { Logger.Exception(e, Tag); }
        }
    }

    // =====================================================================
    //  /title  (/title・/title 番号・/title 二つ名の ID か名前・/title off・/title draw で引く)
    // =====================================================================
    /// <summary>TOHL を入れた人 (ホストも) が自分で打った時。返事は自分の画面だけに出る</summary>
    public static void LocalCommand(ChatCommandContext c)
        => Run(c, FriendCodeOf(PlayerControl.LocalPlayer), null, msg => RunOnMain(() => HostNote.Post(msg)));

    /// <summary>TOHL を入れていない人が打った時 (ホストが代わりに鯖へ送り、返事はその人にだけ送る)</summary>
    public static void RemoteCommand(ChatCommandContext c)
    {
        var to = c.Player.PlayerId;
        Run(c, FriendCodeOf(c.Player), NormalizeFriendCode(BugReport.LocalFriendCode()), msg => RunOnMain(() => Utils.SendMessageAutoSplit(msg, true, GetString("Title.Header"), sendTo: to)));
    }

    static async void Run(ChatCommandContext c, string fc, string hostFc, Action<string> reply)
    {
        try
        {
            var arg = string.Join(" ", c.Args.Skip(1)).Trim();
            if (!IsConfigured) { reply(GetString("Title.NoServer")); return; }
            if (!GameStates.IsLobby) { reply(GetString("Title.LobbyOnly")); return; }
            if (fc.Length == 0) { reply(GetString("Title.NoFriendCode")); return; }
            // 鍵の読み書きはメインスレッドで (この後の続きはワーカーのスレッドになる)
            // 代わりに送る時はホストの鍵だけを使う (ホストがゲストなら鍵なし)。その人のフレンドコードをこの PC に結ばない
            var key = RelayKey.Of(hostFc ?? fc);

            var (owned, selected) = await FetchMine(fc).ConfigureAwait(false);
            if (owned == null) { reply(GetString("Title.ServerError")); return; }

            if (arg.Length == 0 || arg.Equals("list", StringComparison.OrdinalIgnoreCase))
            {
                if (owned.Count == 0) { reply(GetString("Title.NoneOwned") + "\n" + GetString("Title.DrawHint")); return; }
                var sb = new StringBuilder($"<b>{GetString("Title.ListHeader")}</b>\n");
                for (int i = 0; i < owned.Count; i++)
                    sb.Append(owned[i].Id == selected ? "★ " : "　").Append(i + 1).Append(". ").Append(Colored(owned[i])).Append('\n');
                sb.Append(GetString("Title.ListHint")).Append('\n').Append(GetString("Title.DrawHint"));
                reply(sb.ToString());
                return;
            }
            if (arg.ToLowerInvariant() is "draw" or "gacha" or "引く" or "ガチャ")
            {
                var (dc, derr, got, next) = await PostDraw(fc, hostFc, key).ConfigureAwait(false);
                if (dc == 200 && got != null)
                {
                    RefreshSoon();
                    var line = string.Format(GetString("Title.Drew"), Colored(got), owned.Count + 1);
                    if (next > 0) line += "\n" + string.Format(GetString("Title.DrawNext"), Remaining(next));
                    reply(line);
                    return;
                }
                reply(derr switch
                {
                    "no_gacha" => GetString("Title.NoGacha"),
                    "all_owned" => GetString("Title.AllOwned"),
                    "wait" => string.Format(GetString("Title.DrawWait"), Remaining(next)),
                    "key_required" => GetString("Title.KeyRequired"),
                    _ => GetString(dc == 429 ? "Title.TooFast" : "Title.ServerError"),
                });
                return;
            }
            if (arg is "off" or "none" or "なし" or "外す")
            {
                var (code, error) = await PostSelect(fc, "", hostFc, key).ConfigureAwait(false);
                if (code != 200) { reply(GetString(code == 429 ? "Title.TooFast" : error == "key_required" ? "Title.KeyRequired" : "Title.ServerError")); return; }
                RefreshSoon();
                reply(GetString("Title.Removed"));
                return;
            }
            Title chosen = null;
            if (int.TryParse(arg, out var n) && n >= 1 && n <= owned.Count) chosen = owned[n - 1];
            chosen ??= owned.FirstOrDefault(t => t.Id.Equals(arg, StringComparison.OrdinalIgnoreCase))
                    ?? owned.FirstOrDefault(t => t.Name == arg);
            if (chosen == null || !IsValidId(chosen.Id)) { reply(GetString("Title.NotOwned")); return; }

            var (status, why) = await PostSelect(fc, chosen.Id, hostFc, key).ConfigureAwait(false);
            if (status != 200) { reply(GetString(status == 429 ? "Title.TooFast" : why == "key_required" ? "Title.KeyRequired" : status == 403 ? "Title.NotOwned" : "Title.ServerError")); return; }
            RefreshSoon();
            reply(string.Format(GetString("Title.Selected"), Colored(chosen)));
        }
        catch (Exception e)
        {
            Logger.Warn($"/title で失敗: {e.Message}", Tag);
            reply(GetString("Title.ServerError"));
        }
    }
}
