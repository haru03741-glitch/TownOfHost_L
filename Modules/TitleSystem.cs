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
        /// <summary>種類: 二つ名 (title) か属性 (attr)。属性は二つ名とは別に持ち、名前の上で二つ名の前に付く</summary>
        public string Kind = "title";
        /// <summary>持っている個数 (かぶると増える)</summary>
        public int Count = 1;
        /// <summary>引いた時に出る割合 (%・全部の一覧の時だけ)</summary>
        public double Chance;
        /// <summary>一緒に付けている属性 (付けている物の一覧の時だけ)</summary>
        public Title Attr;
        /// <summary>Web 限定 (サイトの配布でだけもらえる物)</summary>
        public bool Web;
        public bool IsAttr => Kind == "attr";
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
    internal static void RunOnMain(Action a) => mainQueue.Enqueue(a);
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

    /// <summary>/title の後の、引換コードを打つ言葉 (code・c・redeem・コード)</summary>
    public static bool IsCodeWord(string word) => word?.ToLowerInvariant() is "code" or "c" or "redeem" or "コード";

    public static string NormalizeFriendCode(string raw) => string.IsNullOrWhiteSpace(raw) ? "" : raw.Trim().ToLowerInvariant();
    internal static string FriendCodeOf(PlayerControl pc) => NormalizeFriendCode(BugReport.FriendCodeOf(pc));

    static bool IsValidId(string id)
        => !string.IsNullOrEmpty(id) && id.Length <= 32
           && id.All(c => c is (>= 'a' and <= 'z') or (>= 'A' and <= 'Z') or (>= '0' and <= '9') or '_' or '-');

    /// <summary>付けている物 (属性があれば「属性 二つ名」)</summary>
    static string ColoredWorn(Title t) => t.Attr != null ? Colored(t.Attr) + " " + Colored(t) : Colored(t);

    /// <summary>個数を短く (1000 以上は 1k・1.2k、100 万以上は 1M)</summary>
    public static string ShortCount(long n)
    {
        static string Cut(long v, long unit, string suffix)
        {
            long tenths = v * 10 / unit;
            return (tenths % 10 == 0 ? (tenths / 10).ToString() : (tenths / 10) + "." + (tenths % 10)) + suffix;
        }
        if (n >= 1_000_000) return Cut(n, 1_000_000, "M");
        if (n >= 1000) return Cut(n, 1000, "k");
        return n.ToString();
    }
    static string CountMark(Title t) => t.Count > 1 ? $" <color=#ffd84d>×{ShortCount(t.Count)}</color>" : "";
    static string WebMark(Title t) => t.Web ? $" <size=80%><color=#8cc8ff>{GetString("Title.WebOnly")}</color></size>" : "";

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
        Kind = e.TryGetProperty("kind", out var k) && k.GetString() == "attr" ? "attr" : "title",
        Count = e.TryGetProperty("count", out var cnt) && cnt.ValueKind == JsonValueKind.Number && cnt.TryGetInt32(out var ci) ? Math.Max(1, ci) : 1,
        Chance = e.TryGetProperty("chance", out var ch) && ch.ValueKind == JsonValueKind.Number ? ch.GetDouble() : 0,
        Attr = e.TryGetProperty("attr", out var a) && a.ValueKind == JsonValueKind.Object ? ReadTitle(a) : null,
        Web = e.TryGetProperty("web", out var w) && w.ValueKind == JsonValueKind.True,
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
            // 空にしてから詰め直すと、その間にメインで名前を組み立てた時に全員の二つ名が外れて送られるので、差し替えだけにする
            foreach (var kv in fresh) roomTitles[kv.Key] = kv.Value;
            foreach (var key in roomTitles.Keys) if (!fresh.ContainsKey(key)) roomTitles.TryRemove(key, out _);
            RunOnMain(RebuildShown);
        }
        catch (Exception e) { Logger.Warn($"二つ名を引けない: {e.Message}", Tag); }
        finally
        {
            fetching = false;
            if (refetch) { refetch = false; RefreshSoon(); }
        }
    }

    sealed class Mine
    {
        public List<Title> Titles = new();
        public List<Title> Attrs = new();
        public string Selected = "";
        public string SelectedAttr = "";
    }
    static List<Title> ReadList(JsonElement root, string name)
    {
        var list = new List<Title>();
        if (root.TryGetProperty(name, out var arr) && arr.ValueKind == JsonValueKind.Array)
            foreach (var e in arr.EnumerateArray()) list.Add(ReadTitle(e));
        return list;
    }
    static string ReadString(JsonElement root, string name) => root.TryGetProperty(name, out var s) && s.ValueKind == JsonValueKind.String ? s.GetString() ?? "" : "";

    static async Task<Mine> FetchMine(string fc)
    {
        using var res = await http.GetAsync($"{BaseUrl}/titles/mine?fc={Uri.EscapeDataString(fc)}").ConfigureAwait(false);
        if (!res.IsSuccessStatusCode) return null;
        using var doc = JsonDocument.Parse(await res.Content.ReadAsStringAsync().ConfigureAwait(false));
        var r = doc.RootElement;
        var mine = new Mine { Titles = ReadList(r, "titles"), Attrs = ReadList(r, "attrs"), Selected = ReadString(r, "selected"), SelectedAttr = ReadString(r, "selectedAttr") };
        // 前の鯖は属性を知らないので、二つ名の中に混ざった属性を分けておく
        mine.Attrs.AddRange(mine.Titles.Where(t => t.IsAttr));
        mine.Titles.RemoveAll(t => t.IsAttr);
        return mine;
    }

    /// <summary>全部の一覧 (二つ名と属性・引いた時に出る割合) と、引ける間隔 (秒)</summary>
    static async Task<(List<Title> items, long seconds)> FetchCatalog()
    {
        using var res = await http.GetAsync($"{BaseUrl}/titles/catalog").ConfigureAwait(false);
        if (!res.IsSuccessStatusCode) return (null, 0);
        using var doc = JsonDocument.Parse(await res.Content.ReadAsStringAsync().ConfigureAwait(false));
        var r = doc.RootElement;
        long seconds = r.TryGetProperty("seconds", out var s) && s.ValueKind == JsonValueKind.Number ? (long)s.GetDouble() : 0;
        return (ReadList(r, "items"), seconds);
    }

    /// <param name="hostFc">ホストが代わりに送る時のホストのフレンドコード (自分の分なら null)</param>
    /// <param name="kind">id が空 (外す) の時に、外す種類 (title・attr)</param>
    static async Task<(int code, string error)> PostSelect(string fc, string id, string hostFc, string key, string kind = "title")
    {
        var body = JsonSerializer.Serialize(new Dictionary<string, string> { ["fc"] = fc, ["id"] = id ?? "", ["kind"] = kind, ["hostFc"] = hostFc ?? "", ["key"] = key });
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
            if (title != null && r.TryGetProperty("count", out var cnt) && cnt.ValueKind == JsonValueKind.Number && cnt.TryGetInt32(out var ci)) title.Count = Math.Max(1, ci);
            if (r.TryGetProperty("next", out var n) && n.ValueKind == JsonValueKind.Number) next = n.GetInt64();
            // 鯖と PC の時計がずれていると next (鯖の時刻) では残りが合わない (ずっと「あと 1 秒」になっていた)。
            // 残り (left) が来ていれば、それをこの PC の時刻に足して使う
            if (r.TryGetProperty("left", out var lf) && lf.ValueKind == JsonValueKind.Number && lf.TryGetInt64(out var leftMs) && leftMs > 0)
                next = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() + leftMs;
        }
        catch { }
        return ((int)res.StatusCode, error, title, next);
    }

    /// <summary>コードで受け取る (運営が Discord の /title code_new で発行した物・サイトで 1 人 1 本ずつ配った物)</summary>
    static async Task<(int code, string error, List<Title> got, string kind, int max)> PostRedeem(string fc, string hostFc, string key, string code, string name)
    {
        var body = JsonSerializer.Serialize(new Dictionary<string, string> { ["fc"] = fc, ["hostFc"] = hostFc ?? "", ["key"] = key, ["code"] = code, ["name"] = name ?? "" });
        using var content = new StringContent(body, Encoding.UTF8, "application/json");
        using var res = await http.PostAsync($"{BaseUrl}/titles/redeem", content).ConfigureAwait(false);
        string error = "", kind = "title";
        int max = 16;
        var got = new List<Title>();
        try
        {
            using var doc = JsonDocument.Parse(await res.Content.ReadAsStringAsync().ConfigureAwait(false));
            var r = doc.RootElement;
            error = ReadString(r, "error");
            if (ReadString(r, "kind") == "attr") kind = "attr";
            if (r.TryGetProperty("max", out var m) && m.ValueKind == JsonValueKind.Number && m.TryGetInt32(out var mi)) max = mi;
            got = ReadList(r, "got");
        }
        catch { }
        return ((int)res.StatusCode, error, got, kind, max);
    }

    /// <summary>次に引けるまでの残り (例: 3 時間 20 分・45 秒)</summary>
    static string Remaining(long nextMs) => Duration(DateTimeOffset.FromUnixTimeMilliseconds(nextMs) - DateTimeOffset.UtcNow);
    static string Duration(TimeSpan left)
    {
        if (left < TimeSpan.FromSeconds(1)) left = TimeSpan.FromSeconds(1);
        if (left.TotalHours >= 1) return string.Format(GetString("Title.HoursMinutes"), (int)left.TotalHours, left.Minutes);
        if (left.TotalMinutes >= 1) return string.Format(GetString("Title.MinutesSeconds"), (int)left.TotalMinutes, left.Seconds);
        return string.Format(GetString("Title.Seconds"), (int)Math.Ceiling(left.TotalSeconds));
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

    /// <summary>ホストが名前に載せて送る二つ名 (色付き・無ければ null)。DevTag.Decorate から呼ぶ</summary>
    public static string NameTagOf(PlayerControl pc)
        => pc != null && shown.TryGetValue(pc.PlayerId, out var t) ? ColoredWorn(t) : null;

    /// <summary>その人の付けている二つ名 (色付き・無ければ null)。ウェルカムメッセージなどで使う</summary>
    public static string ShownTitleOf(PlayerControl pc)
        => pc != null && shown.TryGetValue(pc.PlayerId, out var t) ? ColoredWorn(t) : null;

    // =====================================================================
    //  名前の上に出す
    // =====================================================================
    const string ObjectName = "TOHL_TitleText";
#if DEBUG
    /// <summary>DevBridge の titletest: 自分の名前の上に仮の二つ名を出す (見た目を試す)</summary>
    public static string DebugTitle;
#else
    const string DebugTitle = null;
#endif

    /// <summary>二つ名の字を作った名前 (nameText の場所)。作っていない人は探さずに済ませる</summary>
    static readonly HashSet<IntPtr> tagged = new();

    static void UpdateNameTag(PlayerControl pc)
    {
        if (pc == null) return;
        if (pc.AmOwner) Tick();
#if DEBUG
        bool debugTitle = DebugTitle != null && pc.AmOwner;
        bool want = GameStates.IsLobby && (debugTitle || shown.ContainsKey(pc.PlayerId) && !DevTag.HasTitle(pc.Data?.PlayerName));
#else
        const bool debugTitle = false;
        // ホスト (TOHL) が二つ名を名前に載せて送っていれば、それが見えるので、手元では重ねて出さない
        bool want = GameStates.IsLobby && shown.ContainsKey(pc.PlayerId) && !DevTag.HasTitle(pc.Data?.PlayerName);
#endif
        // 二つ名の無い人・ロビーの外で、字を作っていなければ何もしない (ほとんどの時はここで終わる)
        if (!want && tagged.Count == 0) return;
        // 名前の上の字は 1 秒に 10 回直せば足りる。人ごとにずらす
        int step = (int)Math.Round(Time.fixedTime / Time.fixedDeltaTime);
        if ((step + pc.PlayerId) % 5 != 0) return;
        var nameText = pc.cosmetics?.nameText;
        if (nameText == null) return;
        if (!want && !tagged.Contains(nameText.Pointer)) return;

        var tr = nameText.transform.Find(ObjectName);
        string text = want && debugTitle ? DebugTitle : want && shown.TryGetValue(pc.PlayerId, out var t) ? ColoredWorn(t) : null;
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
    //  /title (/ti)  (d・a・c・o・al はそれぞれ draw・attr・code・off・all の省略)
    //  (/title・/title 番号・/title 二つ名の ID か名前・/title off・/title draw で引く・
    //           /title attr [番号|off] で属性・/title all で全部の一覧)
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

            var mine = await FetchMine(fc).ConfigureAwait(false);
            if (mine == null) { reply(GetString("Title.ServerError")); return; }
            var owned = mine.Titles;
            var lower = arg.ToLowerInvariant();

            if (arg.Length == 0 || lower is "list" or "mine" or "持ち物")
            {
                if (owned.Count == 0 && mine.Attrs.Count == 0) { reply(GetString("Title.NoneOwned") + "\n" + GetString("Title.DrawHint")); return; }
                var sb = new StringBuilder($"<b>{GetString("Title.ListHeader")}</b>\n");
                if (owned.Count == 0) sb.Append(GetString("Title.NoneOwned")).Append('\n');
                for (int i = 0; i < owned.Count; i++)
                    sb.Append(owned[i].Id == mine.Selected ? "★ " : "　").Append(i + 1).Append(". ").Append(Colored(owned[i])).Append(CountMark(owned[i])).Append(WebMark(owned[i])).Append('\n');
                if (mine.Attrs.Count > 0)
                {
                    sb.Append($"<b>{GetString("Title.AttrHeader")}</b>\n");
                    AppendAttrs(sb, mine);
                }
                sb.Append(GetString("Title.ListHint")).Append('\n').Append(GetString("Title.DrawHint"));
                reply(sb.ToString());
                return;
            }
            // 全部の一覧 (作られている二つ名・属性と、持っている物・出る割合)
            if (lower is "all" or "al" or "全部" or "一覧" or "catalog")
            {
                var (items, seconds) = await FetchCatalog().ConfigureAwait(false);
                if (items == null) { reply(GetString("Title.ServerError")); return; }
                if (items.Count == 0) { reply(GetString("Title.AllNone")); return; }
                var counts = owned.Concat(mine.Attrs).GroupBy(t => t.Id).ToDictionary(g => g.Key, g => g.First().Count);
                var sb = new StringBuilder($"<b>{string.Format(GetString("Title.AllHeader"), items.Count)}</b>\n");
                foreach (var (kind, header) in new[] { ("title", "Title.AllTitles"), ("attr", "Title.AllAttrs") })
                {
                    var group = items.Where(t => (t.IsAttr ? "attr" : "title") == kind).ToList();
                    if (group.Count == 0) continue;
                    sb.Append(GetString(header)).Append('\n');
                    foreach (var t in group)
                    {
                        bool worn = t.Id == (t.IsAttr ? mine.SelectedAttr : mine.Selected);
                        bool has = counts.TryGetValue(t.Id, out var cnt);
                        sb.Append(worn ? "★ " : has ? "○ " : "・ ").Append(Colored(t));
                        if (has && cnt > 1) sb.Append($" <color=#ffd84d>×{ShortCount(cnt)}</color>");
                        if (t.Chance > 0) sb.Append($" <size=80%><color=#aaaaaa>{t.Chance:0.#}%</color></size>");
                        sb.Append(WebMark(t));
                        sb.Append('\n');
                    }
                }
                sb.Append(GetString("Title.AllLegend")).Append('\n');
                sb.Append(seconds > 0 ? string.Format(GetString("Title.AllCooldown"), Duration(TimeSpan.FromSeconds(seconds))) : GetString("Title.AllNoCooldown"));
                reply(sb.ToString());
                return;
            }
            if (lower is "draw" or "d" or "gacha" or "引く" or "ガチャ")
            {
                var (dc, derr, got, next) = await PostDraw(fc, hostFc, key).ConfigureAwait(false);
                if (dc == 200 && got != null)
                {
                    RefreshSoon();
                    string line;
                    if (got.Count > 1) line = string.Format(GetString("Title.DrewDup"), Colored(got), ShortCount(got.Count));
                    else if (got.IsAttr) line = string.Format(GetString("Title.DrewAttr"), Colored(got), mine.Attrs.Count + 1);
                    else line = string.Format(GetString("Title.Drew"), Colored(got), owned.Count + 1);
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
            // 属性: /title attr (一覧)・/title attr 番号 (付ける)・/title attr off (外す)
            var words = arg.Split(' ', 2, StringSplitOptions.RemoveEmptyEntries);
            // コード: /title code コード [自分で決める名前]
            if (words.Length > 0 && IsCodeWord(words[0]))
            {
                var parts = words.Length > 1 ? words[1].Trim().Split(' ', 2, StringSplitOptions.RemoveEmptyEntries) : Array.Empty<string>();
                if (parts.Length == 0) { reply(GetString("Title.CodeUsage")); return; }
                var codeText = parts[0];
                var name = parts.Length > 1 ? parts[1].Trim() : "";
                var (rc, rerr, got, rkind, max) = await PostRedeem(fc, hostFc, key, codeText, name).ConfigureAwait(false);
                if (rc == 200 && got.Count > 0)
                {
                    RefreshSoon();
                    var names = string.Join(" ", got.Select(t => (t.IsAttr ? GetString("Title.KindAttr") + " " : "") + Colored(t) + CountMark(t)));
                    reply(string.Format(GetString("Title.CodeGot"), names));
                    return;
                }
                reply(rerr switch
                {
                    "bad_code" => GetString("Title.CodeBad"),
                    "expired" => GetString("Title.CodeExpired"),
                    "used_up" => GetString("Title.CodeUsedUp"),
                    "already" => GetString("Title.CodeAlready"),
                    "name_required" => string.Format(GetString("Title.CodeNameRequired"), GetString(rkind == "attr" ? "Title.KindAttr" : "Title.KindTitle"), codeText, max),
                    "bad_name" => string.Format(GetString("Title.CodeBadName"), max),
                    "too_many" => GetString("Title.CodeTooMany"),
                    "too_fast" => GetString("Title.CodeTooFast"),
                    "key_required" => GetString("Title.KeyRequired"),
                    _ => GetString("Title.ServerError"),
                });
                return;
            }
            if (words.Length > 0 && words[0].ToLowerInvariant() is "attr" or "a" or "attribute" or "属性")
            {
                var rest = words.Length > 1 ? words[1].Trim() : "";
                if (rest.Length == 0)
                {
                    if (mine.Attrs.Count == 0) { reply(GetString("Title.AttrNone") + "\n" + GetString("Title.DrawHint")); return; }
                    var sb = new StringBuilder($"<b>{GetString("Title.AttrHeader")}</b>\n");
                    AppendAttrs(sb, mine);
                    sb.Append(GetString("Title.AttrHint"));
                    reply(sb.ToString());
                    return;
                }
                if (rest.ToLowerInvariant() is "off" or "o" or "none" or "なし" or "外す")
                {
                    var (ac, aerr) = await PostSelect(fc, "", hostFc, key, "attr").ConfigureAwait(false);
                    if (ac != 200) { reply(GetString(ac == 429 ? "Title.TooFast" : aerr == "key_required" ? "Title.KeyRequired" : "Title.ServerError")); return; }
                    RefreshSoon();
                    reply(GetString("Title.AttrRemoved"));
                    return;
                }
                var attr = Pick(mine.Attrs, rest);
                if (attr == null) { reply(GetString("Title.AttrNotOwned")); return; }
                var (st, wy) = await PostSelect(fc, attr.Id, hostFc, key).ConfigureAwait(false);
                if (st != 200) { reply(GetString(st == 429 ? "Title.TooFast" : wy == "key_required" ? "Title.KeyRequired" : st == 403 ? "Title.AttrNotOwned" : "Title.ServerError")); return; }
                RefreshSoon();
                reply(string.Format(GetString("Title.AttrSelected"), Colored(attr)));
                return;
            }
            if (lower is "off" or "o" or "none" or "なし" or "外す")
            {
                var (code, error) = await PostSelect(fc, "", hostFc, key).ConfigureAwait(false);
                if (code != 200) { reply(GetString(code == 429 ? "Title.TooFast" : error == "key_required" ? "Title.KeyRequired" : "Title.ServerError")); return; }
                RefreshSoon();
                reply(GetString("Title.Removed"));
                return;
            }
            // 番号は二つ名の番号。ID や名前なら属性でもよい
            Title chosen = Pick(owned, arg);
            if (chosen == null && !int.TryParse(arg, out _)) chosen = Pick(mine.Attrs, arg);
            if (chosen == null) { reply(GetString("Title.NotOwned")); return; }

            var (status, why) = await PostSelect(fc, chosen.Id, hostFc, key).ConfigureAwait(false);
            if (status != 200) { reply(GetString(status == 429 ? "Title.TooFast" : why == "key_required" ? "Title.KeyRequired" : status == 403 ? "Title.NotOwned" : "Title.ServerError")); return; }
            RefreshSoon();
            reply(string.Format(GetString(chosen.IsAttr ? "Title.AttrSelected" : "Title.Selected"), Colored(chosen)));
        }
        catch (Exception e)
        {
            Logger.Warn($"/title で失敗: {e.Message}", Tag);
            reply(GetString("Title.ServerError"));
        }
    }

    /// <summary>番号 (1 から)・ID・名前で選ぶ</summary>
    static Title Pick(List<Title> list, string arg)
    {
        Title chosen = null;
        if (int.TryParse(arg, out var n) && n >= 1 && n <= list.Count) chosen = list[n - 1];
        chosen ??= list.FirstOrDefault(t => t.Id.Equals(arg, StringComparison.OrdinalIgnoreCase))
                ?? list.FirstOrDefault(t => t.Name == arg);
        return chosen != null && IsValidId(chosen.Id) ? chosen : null;
    }

    static void AppendAttrs(StringBuilder sb, Mine mine)
    {
        for (int i = 0; i < mine.Attrs.Count; i++)
            sb.Append(mine.Attrs[i].Id == mine.SelectedAttr ? "★ " : "　").Append(i + 1).Append(". ").Append(Colored(mine.Attrs[i])).Append(CountMark(mine.Attrs[i])).Append(WebMark(mine.Attrs[i])).Append('\n');
    }
}
