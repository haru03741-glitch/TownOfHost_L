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

/// 二つ名 (ロビーで名前の上に出る称号)。TownOfHost-hamo の二つ名 (Modules/TitleSystem.cs) を元にした。
public static partial class TitleSystem
{
    private const string Tag = "TitleSystem";

    internal sealed class Title
    {
        public string Id = "";
        public string Name = "";
        public string Color = "#ffffff";
        public string Kind = "title";
        public int Count = 1;
        public double Chance;
        public Title Attr;
        public bool Web;
        public string Gacha = "";
        public string RarityName = "";
        public string RarityColor = "";
        public long Sell;
    }

    static readonly HttpClient http = new() { Timeout = TimeSpan.FromSeconds(8) };
    static string BaseUrl => BugReport.SendsToDeveloper ? BugReport.RelayUrl : "";
    static bool IsConfigured => BaseUrl.Length > 0;

    static readonly ConcurrentDictionary<string, Title> roomTitles = new();
    static readonly Dictionary<byte, Title> shown = new();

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

    public static bool IsCodeWord(string word) => word?.ToLowerInvariant() is "code" or "c" or "redeem" or "コード";

    public static bool IsPcWord(string word) => word?.ToLowerInvariant() is "pc" or "ｐｃ" or "rekey" or "鍵";

    public static string NormalizeFriendCode(string raw) => string.IsNullOrWhiteSpace(raw) ? "" : raw.Trim().ToLowerInvariant();
    internal static string FriendCodeOf(PlayerControl pc) => NormalizeFriendCode(BugReport.FriendCodeOf(pc));

    static bool IsValidId(string id)
        => !string.IsNullOrEmpty(id) && id.Length <= 32
           && id.All(c => c is (>= 'a' and <= 'z') or (>= 'A' and <= 'Z') or (>= '0' and <= '9') or '_' or '-');

    static string ColoredWorn(Title t) => t.Attr != null ? Colored(t.Attr) + " " + Colored(t) : Colored(t);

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
        if (color.Length != 7 || !color.Skip(1).All(Uri.IsHexDigit)) color = "#ffffff";
        return $"<color={color}>{t.Name.RemoveHtmlTags()}</color>";
    }

    static readonly ConcurrentDictionary<string, string> hashes = new();
    static string HashOf(string fc) => hashes.GetOrAdd(fc, x => HashAuth.CalculateHash("tohl-title:" + x)[..32]);

    static DateTime listRetryAt = DateTime.MinValue;

    static Title ReadTitle(JsonElement e) => new()
    {
        Id = e.TryGetProperty("id", out var id) ? id.GetString() ?? "" : "",
        Name = e.TryGetProperty("name", out var n) ? n.GetString() ?? "" : "",
        Color = e.TryGetProperty("color", out var c) ? c.GetString() ?? "#ffffff" : "#ffffff",
        Count = e.TryGetProperty("count", out var cnt) && cnt.ValueKind == JsonValueKind.Number && cnt.TryGetInt32(out var ci) ? Math.Max(1, ci) : 1,
        Chance = e.TryGetProperty("chance", out var ch) && ch.ValueKind == JsonValueKind.Number ? ch.GetDouble() : 0,
        Attr = e.TryGetProperty("attr", out var a) && a.ValueKind == JsonValueKind.Object ? ReadTitle(a) : null,
        Web = e.TryGetProperty("web", out var w) && w.ValueKind == JsonValueKind.True,
        Gacha = e.TryGetProperty("gacha", out var g) && g.ValueKind == JsonValueKind.String ? g.GetString() ?? "" : "",
        RarityName = e.TryGetProperty("rarityName", out var rn) && rn.ValueKind == JsonValueKind.String ? rn.GetString() ?? "" : "",
        RarityColor = e.TryGetProperty("rarityColor", out var rc) && rc.ValueKind == JsonValueKind.String ? rc.GetString() ?? "" : "",
        Sell = e.TryGetProperty("sell", out var se) && se.ValueKind == JsonValueKind.Number ? (long)se.GetDouble() : 0,
    };

    internal sealed class Gacha
    {
        public string Id = "";
        public string Name = "";
        public bool Open;
        public bool Event;
        public bool Revival;
        public long Until;
        public double Rate;
        public long Price;
    }
    static List<Gacha> ReadGachas(JsonElement root)
    {
        var list = new List<Gacha>();
        if (!root.TryGetProperty("gachas", out var arr) || arr.ValueKind != JsonValueKind.Array) return list;
        foreach (var e in arr.EnumerateArray())
            list.Add(new Gacha
            {
                Id = e.TryGetProperty("id", out var id) ? id.GetString() ?? "" : "",
                Name = e.TryGetProperty("name", out var n) ? n.GetString() ?? "" : "",
                Open = e.TryGetProperty("open", out var o) && o.ValueKind == JsonValueKind.True,
                Event = e.TryGetProperty("event", out var ev) && ev.ValueKind == JsonValueKind.True,
                Revival = e.TryGetProperty("revival", out var rv) && rv.ValueKind == JsonValueKind.True,
                Until = e.TryGetProperty("until", out var u) && u.ValueKind == JsonValueKind.Number ? (long)u.GetDouble() : 0,
                Rate = e.TryGetProperty("rate", out var r) && r.ValueKind == JsonValueKind.Number ? r.GetDouble() : 0,
                Price = e.TryGetProperty("price", out var pr) && pr.ValueKind == JsonValueKind.Number ? (long)pr.GetDouble() : 0,
            });
        return list;
    }
    static int? GachaNumber(string s)
    {
        var t = new string(s.Trim().Select(c => c is >= '０' and <= '９' ? (char)('0' + (c - '０')) : c).ToArray()).ToLowerInvariant();
        t = t.TrimStart('#', '＃').Replace("no.", "").Replace("番", "").Trim();
        return t.Length is > 0 and <= 4 && t.All(c => c is >= '0' and <= '9') ? int.Parse(t) : null;
    }
    static string GachaLabel(Gacha g)
    {
        if (!g.Event) return GetString("Title.GachaNormal");
        var until = g.Until > 0 ? DateTimeOffset.FromUnixTimeMilliseconds(g.Until).ToLocalTime().ToString("M/d H:mm") : "";
        return $"<color=#ffb84d>{g.Name}</color>" + (g.Price > 0 ? $" <b>{g.Price:#,0} L</b>" : "") + (until.Length > 0 ? $" <size=80%><color=#aaaaaa>{string.Format(GetString("Title.GachaUntil"), until)}</color></size>" : "");
    }
    static string GachaMark(Title t) => t.Gacha.Length > 0 ? $" <size=80%><color=#ffb84d>[{t.Gacha}]</color></size>" : "";

    static async void FetchRoom(List<string> fcs)
    {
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
        public string Back = "";
        public string Front = "";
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
        var mine = new Mine { Titles = ReadList(r, "titles"), Back = ReadString(r, "selected"), Front = ReadString(r, "selectedAttr") };
        foreach (var a in ReadList(r, "attrs")) if (!mine.Titles.Any(t => t.Id == a.Id)) mine.Titles.Add(a);
        return mine;
    }

    static async Task<(List<Title> items, long seconds, List<Gacha> gachas)> FetchCatalog()
    {
        using var res = await http.GetAsync($"{BaseUrl}/titles/catalog").ConfigureAwait(false);
        if (!res.IsSuccessStatusCode) return (null, 0, null);
        using var doc = JsonDocument.Parse(await res.Content.ReadAsStringAsync().ConfigureAwait(false));
        var r = doc.RootElement;
        long seconds = r.TryGetProperty("seconds", out var s) && s.ValueKind == JsonValueKind.Number ? (long)s.GetDouble() : 0;
        return (ReadList(r, "items"), seconds, ReadGachas(r));
    }

    static async Task<(int code, string error)> PostSelect(string fc, string id, string hostFc, string key, bool front)
    {
        var body = JsonSerializer.Serialize(new Dictionary<string, string> { ["fc"] = fc, ["id"] = id ?? "", ["slot"] = front ? "front" : "back", ["kind"] = front ? "attr" : "title", ["hostFc"] = hostFc ?? "", ["key"] = key });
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

    static async Task<(int code, string error, Title title, long next, long balance)> PostDraw(string fc, string hostFc, string key, string gacha = "", long pay = 0)
    {
        var body = JsonSerializer.Serialize(new Dictionary<string, string> { ["fc"] = fc, ["hostFc"] = hostFc ?? "", ["key"] = key, ["gacha"] = gacha ?? "", ["pay"] = pay > 0 ? pay.ToString() : "" });
        using var content = new StringContent(body, Encoding.UTF8, "application/json");
        using var res = await http.PostAsync($"{BaseUrl}/titles/draw", content).ConfigureAwait(false);
        string error = "";
        Title title = null;
        long next = 0, balance = 0;
        try
        {
            using var doc = JsonDocument.Parse(await res.Content.ReadAsStringAsync().ConfigureAwait(false));
            var r = doc.RootElement;
            if (r.TryGetProperty("error", out var e)) error = e.GetString() ?? "";
            if (r.TryGetProperty("balance", out var bl) && bl.ValueKind == JsonValueKind.Number) balance = (long)bl.GetDouble();
            if (r.TryGetProperty("title", out var t) && t.ValueKind == JsonValueKind.Object) title = ReadTitle(t);
            if (title != null && r.TryGetProperty("count", out var cnt) && cnt.ValueKind == JsonValueKind.Number && cnt.TryGetInt32(out var ci)) title.Count = Math.Max(1, ci);
            if (title != null && r.TryGetProperty("chance", out var chv) && chv.ValueKind == JsonValueKind.Number) title.Chance = chv.GetDouble();
            if (r.TryGetProperty("next", out var n) && n.ValueKind == JsonValueKind.Number) next = n.GetInt64();
            if (r.TryGetProperty("left", out var lf) && lf.ValueKind == JsonValueKind.Number && lf.TryGetInt64(out var leftMs) && leftMs > 0)
                next = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() + leftMs;
        }
        catch { }
        return ((int)res.StatusCode, error, title, next, balance);
    }

    static async Task<(int code, string error)> PostRekey(string fc, string key, string code)
    {
        var body = JsonSerializer.Serialize(new Dictionary<string, string> { ["fc"] = fc, ["key"] = key, ["code"] = code });
        using var content = new StringContent(body, Encoding.UTF8, "application/json");
        using var res = await http.PostAsync($"{BaseUrl}/titles/rekey", content).ConfigureAwait(false);
        string error = "";
        try
        {
            using var doc = JsonDocument.Parse(await res.Content.ReadAsStringAsync().ConfigureAwait(false));
            error = ReadString(doc.RootElement, "error");
        }
        catch { }
        return ((int)res.StatusCode, error);
    }

    static async Task<(int code, string error, List<Title> got, int max)> PostRedeem(string fc, string hostFc, string key, string code, string name)
    {
        var body = JsonSerializer.Serialize(new Dictionary<string, string> { ["fc"] = fc, ["hostFc"] = hostFc ?? "", ["key"] = key, ["code"] = code, ["name"] = name ?? "" });
        using var content = new StringContent(body, Encoding.UTF8, "application/json");
        using var res = await http.PostAsync($"{BaseUrl}/titles/redeem", content).ConfigureAwait(false);
        string error = "";
        int max = 16;
        var got = new List<Title>();
        try
        {
            using var doc = JsonDocument.Parse(await res.Content.ReadAsStringAsync().ConfigureAwait(false));
            var r = doc.RootElement;
            error = ReadString(r, "error");
            if (r.TryGetProperty("max", out var m) && m.ValueKind == JsonValueKind.Number && m.TryGetInt32(out var mi)) max = mi;
            got = ReadList(r, "got");
        }
        catch { }
        return ((int)res.StatusCode, error, got, max);
    }

    static string Remaining(long nextMs) => Duration(DateTimeOffset.FromUnixTimeMilliseconds(nextMs) - DateTimeOffset.UtcNow);
    static string Duration(TimeSpan left)
    {
        if (left < TimeSpan.FromSeconds(1)) left = TimeSpan.FromSeconds(1);
        if (left.TotalHours >= 1) return string.Format(GetString("Title.HoursMinutes"), (int)left.TotalHours, left.Minutes);
        if (left.TotalMinutes >= 1) return string.Format(GetString("Title.MinutesSeconds"), (int)left.TotalMinutes, left.Seconds);
        return string.Format(GetString("Title.Seconds"), (int)Math.Ceiling(left.TotalSeconds));
    }

    static float nextRosterCheck;
    static void Tick()
    {
        if (!mainQueue.IsEmpty) DrainMain();
        TradeTick();
        if (!GameStates.IsLobby)
        {
            lastKey = "";
            refreshAt = -1f;
            return;
        }
        bool due = (refreshAt > 0f && Time.time >= refreshAt) || Time.time >= nextPoll;
        if (!due && Time.time < nextRosterCheck) return;
        nextRosterCheck = Time.time + 0.5f;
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

    public static string NameTagOf(PlayerControl pc)
        => pc != null && shown.TryGetValue(pc.PlayerId, out var t) ? ColoredWorn(t) : null;

    public static string ShownTitleOf(PlayerControl pc)
        => pc != null && shown.TryGetValue(pc.PlayerId, out var t) ? ColoredWorn(t) : null;

    const string ObjectName = "TOHL_TitleText";
#if DEBUG
    public static string DebugTitle;
#else
    const string DebugTitle = null;
#endif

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
        bool want = GameStates.IsLobby && shown.ContainsKey(pc.PlayerId) && !DevTag.HasTitle(pc.Data?.PlayerName);
#endif
        if (!want && tagged.Count == 0) return;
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
            for (int i = tmp.transform.childCount - 1; i >= 0; i--)
                UnityEngine.Object.Destroy(tmp.transform.GetChild(i).gameObject);
            tmp.transform.localScale = Vector3.one * 0.8f;
            tmp.gameObject.name = ObjectName;
        }
        else tmp = tr.GetComponent<TextMeshPro>();
        if (tmp == null) return;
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

    const int ListPageSize = 15, AllPageSize = 25;
    static int PageArg(string w)
    {
        var m = System.Text.RegularExpressions.Regex.Match(w ?? "", @"^(?:p|page|ページ|ぺーじ)\s*(\d{1,3})$", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        return m.Success ? Math.Max(1, int.Parse(m.Groups[1].Value)) : 0;
    }

    public static void LocalCommand(ChatCommandContext c)
        => Run(c, FriendCodeOf(PlayerControl.LocalPlayer), null, PlayerControl.LocalPlayer, msg => RunOnMain(() => HostNote.Post(msg)));

    public static void RemoteCommand(ChatCommandContext c)
    {
        var to = c.Player.PlayerId;
        Run(c, FriendCodeOf(c.Player), NormalizeFriendCode(BugReport.LocalFriendCode()), c.Player, msg => RunOnMain(() => Utils.SendMessageAutoSplit(msg, true, GetString("Title.Header"), sendTo: to)));
    }

    static bool IsHelpWord(string a) => a is "h" or "help" or "?" or "？" or "使い方" or "ヘルプ";
    static string HelpText() => GetString("Title.Help");
    public static void HelpLocal(ChatCommandContext c) => HostNote.Post(HelpText());
    public static void HelpRemote(ChatCommandContext c) => Utils.SendMessageAutoSplit(HelpText(), true, GetString("Title.Header"), sendTo: c.Player.PlayerId);

    static async void Run(ChatCommandContext c, string fc, string hostFc, PlayerControl self, Action<string> reply)
    {
        try
        {
            var arg = string.Join(" ", c.Args.Skip(1)).Trim();
            if (IsHelpWord(arg.ToLowerInvariant())) { reply(HelpText()); return; }
            if (!IsConfigured) { reply(GetString("Title.NoServer")); return; }
            if (!GameStates.IsLobby) { reply(GetString("Title.LobbyOnly")); return; }
            if (fc.Length == 0) { reply(GetString("Title.NoFriendCode")); return; }
            var key = RelayKey.Of(hostFc ?? fc);

            var maint = await MaintText().ConfigureAwait(false);
            if (maint != null) { reply(maint); return; }

            var head = arg.Split(' ', 2, StringSplitOptions.RemoveEmptyEntries);
            if (head.Length > 0 && IsPcWord(head[0]))
            {
                if (hostFc != null || self == null || !self.AmOwner) { reply(GetString("Title.PcOwnOnly")); return; }
                if (head.Length < 2) { reply(GetString("Title.PcUsage")); return; }
                var (pc, perr) = await PostRekey(fc, key, head[1].Trim()).ConfigureAwait(false);
                if (pc == 200) { RefreshSoon(); reply(GetString("Title.PcDone")); return; }
                reply(GetString(perr == "bad_code" ? "Title.PcBadCode" : pc == 429 ? "Title.TooFast" : perr == "own_only" ? "Title.PcOwnOnly" : "Title.ServerError"));
                return;
            }
            if (head.Length > 0 && IsTradeWord(head[0]))
            {
                RunOnMain(() => TradeCommand(head.Length > 1 ? head[1].Trim() : "", fc, hostFc, key, self, reply));
                return;
            }

            if (head.Length > 0 && IsAuctionWord(head[0]))
            {
                await AuctionCommand(head.Length > 1 ? head[1].Trim() : "", fc, hostFc, key, hostFc == null && self != null && self.AmOwner, reply).ConfigureAwait(false);
                return;
            }

            var mine = await FetchMine(fc).ConfigureAwait(false);
            if (mine == null) { reply(GetString("Title.ServerError")); return; }
            var owned = mine.Titles;
            var lower = arg.ToLowerInvariant();

            if (await EcoCommand(arg.Split(' ', StringSplitOptions.RemoveEmptyEntries), mine, fc, hostFc, key, reply).ConfigureAwait(false)) return;

            var listPage = PageArg(lower);
            if (arg.Length == 0 || lower is "list" or "mine" or "持ち物" || listPage > 0)
            {
                if (owned.Count == 0) { reply(GetString("Title.NoneOwned") + "\n" + GetString("Title.DrawHint")); return; }
                int pages = (owned.Count + ListPageSize - 1) / ListPageSize;
                int pg = Math.Clamp(listPage > 0 ? listPage : 1, 1, pages);
                var sb = new StringBuilder($"<b>{GetString("Title.ListHeader")}</b>");
                if (pages > 1) sb.Append($" <size=80%>({string.Format(GetString("Title.ListPage"), pg, pages, owned.Count)})</size>");
                sb.Append('\n');
                for (int i = (pg - 1) * ListPageSize; i < Math.Min(owned.Count, pg * ListPageSize); i++)
                    sb.Append(WornMark(mine, owned[i].Id)).Append(i + 1).Append(". ").Append(Colored(owned[i])).Append(CountMark(owned[i])).Append(RarityMark(owned[i])).Append(WebMark(owned[i])).Append('\n');
                if (pages > 1) sb.Append(string.Format(GetString(pg < pages ? "Title.ListNext" : "Title.ListFirst"), pg < pages ? pg + 1 : 1)).Append('\n');
                sb.Append(GetString("Title.HelpHint"));
                reply(sb.ToString());
                return;
            }
            var allWords = lower.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (allWords.Length is 1 or 2 && allWords[0] is "all" or "al" or "全部" or "一覧" or "catalog" && (allWords.Length == 1 || PageArg(allWords[1]) > 0 || int.TryParse(allWords[1], out _)))
            {
                int allPage = allWords.Length == 2 ? (PageArg(allWords[1]) is > 0 and var ap ? ap : int.Parse(allWords[1])) : 1;
                var (items, seconds, _) = await FetchCatalog().ConfigureAwait(false);
                if (items == null) { reply(GetString("Title.ServerError")); return; }
                if (items.Count == 0) { reply(GetString("Title.AllNone")); return; }
                var counts = owned.GroupBy(t => t.Id).ToDictionary(g => g.Key, g => g.First().Count);
                int allPages = (items.Count + AllPageSize - 1) / AllPageSize;
                allPage = Math.Clamp(allPage, 1, allPages);
                var sb = new StringBuilder($"<b>{string.Format(GetString("Title.AllHeader"), items.Count)}</b>");
                if (allPages > 1) sb.Append($" <size=80%>({string.Format(GetString("Title.ListPage"), allPage, allPages, items.Count)})</size>");
                sb.Append('\n');
                foreach (var t in items.Skip((allPage - 1) * AllPageSize).Take(AllPageSize))
                {
                    bool worn = t.Id == mine.Front || t.Id == mine.Back;
                    bool has = counts.TryGetValue(t.Id, out var cnt);
                    sb.Append(worn ? "★ " : has ? "○ " : "・ ").Append(Colored(t));
                    if (has && cnt > 1) sb.Append($" <color=#ffd84d>×{ShortCount(cnt)}</color>");
                    if (t.Chance > 0) sb.Append($" <size=80%><color=#aaaaaa>{t.Chance.ToString(t.Chance < 0.01 ? "0.######" : "0.##")}%</color></size>");
                    sb.Append(WebMark(t)).Append(GachaMark(t));
                    sb.Append('\n');
                }
                if (allPages > 1) sb.Append(string.Format(GetString(allPage < allPages ? "Title.AllNext" : "Title.AllFirst"), allPage < allPages ? allPage + 1 : 1)).Append('\n');
                sb.Append(GetString("Title.AllLegend")).Append('\n');
                sb.Append(seconds > 0 ? string.Format(GetString("Title.AllCooldown"), Duration(TimeSpan.FromSeconds(seconds))) : GetString("Title.AllNoCooldown"));
                reply(sb.ToString());
                return;
            }
            var drawWords = arg.Split(' ', 2, StringSplitOptions.RemoveEmptyEntries);
            if (drawWords.Length > 0 && drawWords[0].ToLowerInvariant() is "draw" or "d" or "gacha" or "引く" or "ガチャ")
            {
                var pickArg = drawWords.Length > 1 ? drawWords[1].Trim() : "";
                var pickWords = pickArg.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                var payOk = pickWords.Length > 1 && IsOk(pickWords[^1]);
                if (payOk) pickArg = string.Join(" ", pickWords[..^1]);
                var (_, _, gachas) = await FetchCatalog().ConfigureAwait(false);
                gachas ??= new List<Gacha>();
                var open = gachas.Where(g => g.Open).ToList();
                if (pickArg is "?" or "？" or "list" or "l" or "一覧")
                {
                    if (open.Count == 0) { reply(GetString("Title.NoGacha")); return; }
                    var lb = new StringBuilder($"<b>{GetString("Title.GachaListHeader")}</b>\n");
                    for (int i = 0; i < gachas.Count; i++)
                    {
                        if (!gachas[i].Open) continue;
                        lb.Append(i + 1).Append(". ").Append(GachaLabel(gachas[i])).Append(gachas[i].Event && gachas[i].Price == 0 ? $" <size=80%><color=#aaaaaa>{string.Format(GetString("Title.GachaRate"), gachas[i].Rate.ToString("0.##"))}</color></size>" : "").Append('\n');
                    }
                    lb.Append(GetString("Title.GachaPickHint"));
                    if (open.Any(g => g.Price > 0)) lb.Append('\n').Append(GetString("Title.GachaPayHint"));
                    reply(lb.ToString());
                    return;
                }
                var gachaId = "";
                long price = 0;
                if (pickArg.Length > 0)
                {
                    var num = GachaNumber(pickArg);
                    Gacha chosenGacha;
                    if (num != null)
                    {
                        if (num < 1 || num > gachas.Count) { reply(string.Format(GetString("Title.GachaNoNumber"), num, Math.Max(1, gachas.Count))); return; }
                        chosenGacha = gachas[num.Value - 1];
                        if (!chosenGacha.Open) { reply(GetString("Title.GachaClosed")); return; }
                    }
                    else chosenGacha = open.FirstOrDefault(g => string.Equals(g.Id, pickArg, StringComparison.OrdinalIgnoreCase) || g.Name == pickArg);
                    if (chosenGacha == null) { reply(GetString("Title.GachaUnknown")); return; }
                    gachaId = chosenGacha.Id == "normal" ? "" : chosenGacha.Id;
                    price = chosenGacha.Price;
                    if (price > 0 && !payOk)
                    {
                        reply(string.Format(GetString("Title.GachaPayAsk"), GachaLabel(chosenGacha)) + "\n" + string.Format(GetString("Title.EcoConfirm"), $"/ti d {pickArg} ok"));
                        return;
                    }
                }
                var wait = AntiSpam.Check(fc, "draw", 3, 6);
                if (wait > 0) { reply(string.Format(GetString("AntiSpam.Wait"), wait)); return; }
                var (dc, derr, got, next, balance) = await PostDraw(fc, hostFc, key, gachaId, price).ConfigureAwait(false);
                if (dc == 200 && got != null)
                {
                    RefreshSoon();
                    string line;
                    if (got.Count > 1) line = string.Format(GetString("Title.DrewDup"), Colored(got), ShortCount(got.Count));
                    else line = string.Format(GetString("Title.Drew"), Colored(got), owned.Count + 1);
                    var picked = gachas.FirstOrDefault(g => g.Id == (gachaId.Length > 0 ? gachaId : "normal"));
                    if (picked != null && picked.Event) line = $"[{picked.Name}] " + line;
                    if (price > 0) line += "\n" + string.Format(GetString("Title.GachaPaid"), price.ToString("#,0"), balance.ToString("#,0"));
                    if (next > 0) line += "\n" + string.Format(GetString("Title.DrawNext"), Remaining(next));
                    var evs = open.Where(g => g.Event && g.Price == 0).ToList();
                    if (gachaId.Length == 0 && evs.Count > 0)
                        line += "\n" + string.Format(GetString("Title.GachaEventHint"), string.Join("・", evs.Select(g => $"<color=#ffb84d>{g.Name}</color>")));
                    reply(line);
                    return;
                }
                reply(derr switch
                {
                    "no_gacha" => GetString("Title.NoGacha"),
                    "gacha_closed" => GetString("Title.GachaClosed"),
                    "need_pay" => GetString("Title.GachaPriceChanged"),
                    "no_money" => string.Format(GetString("Title.GachaNoMoney"), price.ToString("#,0"), balance.ToString("#,0")),
                    "all_owned" => GetString("Title.AllOwned"),
                    "wait" => string.Format(GetString("Title.DrawWait"), Remaining(next)),
                    "key_required" => GetString("Title.KeyRequired"),
                    "maintenance" => GetString("Title.Maintenance"),
                    _ => GetString(dc == 429 ? "Title.TooFast" : "Title.ServerError"),
                });
                return;
            }
            var words = arg.Split(' ', 2, StringSplitOptions.RemoveEmptyEntries);
            if (words.Length > 0 && IsCodeWord(words[0]))
            {
                var parts = words.Length > 1 ? words[1].Trim().Split(' ', 2, StringSplitOptions.RemoveEmptyEntries) : Array.Empty<string>();
                if (parts.Length == 0) { reply(GetString("Title.CodeUsage")); return; }
                var codeText = parts[0];
                var name = parts.Length > 1 ? parts[1].Trim() : "";
                var (rc, rerr, got, max) = await PostRedeem(fc, hostFc, key, codeText, name).ConfigureAwait(false);
                if (rc == 200 && got.Count > 0)
                {
                    RefreshSoon();
                    var names = string.Join(" ", got.Select(t => Colored(t) + CountMark(t)));
                    reply(string.Format(GetString("Title.CodeGot"), names));
                    return;
                }
                reply(rerr switch
                {
                    "bad_code" => GetString("Title.CodeBad"),
                    "expired" => GetString("Title.CodeExpired"),
                    "used_up" => GetString("Title.CodeUsedUp"),
                    "already" => GetString("Title.CodeAlready"),
                    "name_required" => string.Format(GetString("Title.CodeNameRequired"), GetString("Title.KindTitle"), codeText, max),
                    "bad_name" => string.Format(GetString("Title.CodeBadName"), max),
                    "too_many" => GetString("Title.CodeTooMany"),
                    "too_fast" => GetString("Title.CodeTooFast"),
                    "key_required" => GetString("Title.KeyRequired"),
                    "maintenance" => GetString("Title.Maintenance"),
                    _ => GetString("Title.ServerError"),
                });
                return;
            }
            bool? slot = null;
            var rest = arg;
            if (words.Length > 0)
            {
                var w0 = words[0].ToLowerInvariant();
                if (w0 is "前" or "まえ" or "f" or "front" or "a" or "attr" or "attribute" or "属性") slot = true;
                else if (w0 is "後" or "後ろ" or "うしろ" or "b" or "back") slot = false;
                if (slot != null) rest = words.Length > 1 ? words[1].Trim() : "";
            }
            bool IsOff(string x) => x.ToLowerInvariant() is "off" or "o" or "none" or "なし" or "外す";
            if (slot != null && rest.Length == 0)
            {
                var sb = new StringBuilder($"<b>{GetString("Title.ListHeader")}</b>\n");
                for (int i = 0; i < owned.Count; i++)
                    sb.Append(WornMark(mine, owned[i].Id)).Append(i + 1).Append(". ").Append(Colored(owned[i])).Append(CountMark(owned[i])).Append('\n');
                sb.Append(GetString("Title.ListHint"));
                reply(sb.ToString());
                return;
            }
            if (IsOff(rest))
            {
                foreach (var front in slot is bool one ? new[] { one } : new[] { false, true })
                {
                    if ((front ? mine.Front : mine.Back).Length == 0 && slot == null) continue;
                    var (code, error) = await PostSelect(fc, "", hostFc, key, front).ConfigureAwait(false);
                    if (code != 200) { reply(GetString(code == 429 ? "Title.TooFast" : error == "maintenance" ? "Title.Maintenance" : error == "key_required" ? "Title.KeyRequired" : "Title.ServerError")); return; }
                }
                RefreshSoon();
                reply(GetString(slot == true ? "Title.FrontRemoved" : slot == false ? "Title.BackRemoved" : "Title.Removed"));
                return;
            }
            Title chosen = Pick(owned, rest);
            if (chosen == null) { reply(GetString("Title.NotOwned")); return; }
            bool toFront = slot == true;
            var (status, why) = await PostSelect(fc, chosen.Id, hostFc, key, toFront).ConfigureAwait(false);
            if (status != 200) { reply(GetString(status == 429 ? "Title.TooFast" : why == "maintenance" ? "Title.Maintenance" : why == "key_required" ? "Title.KeyRequired" : status == 403 ? "Title.NotOwned" : "Title.ServerError")); return; }
            RefreshSoon();
            reply(string.Format(GetString(toFront ? "Title.FrontSelected" : "Title.Selected"), Colored(chosen)));
        }
        catch (Exception e)
        {
            Logger.Warn($"/title で失敗: {e.Message}", Tag);
            reply(GetString("Title.ServerError"));
        }
    }

    static Title Pick(List<Title> list, string arg)
    {
        Title chosen = null;
        if (int.TryParse(arg, out var n) && n >= 1 && n <= list.Count) chosen = list[n - 1];
        chosen ??= list.FirstOrDefault(t => t.Id.Equals(arg, StringComparison.OrdinalIgnoreCase))
                ?? list.FirstOrDefault(t => t.Name == arg);
        return chosen != null && IsValidId(chosen.Id) ? chosen : null;
    }

    static string WornMark(Mine mine, string id)
    {
        bool f = id == mine.Front, b = id == mine.Back;
        if (!f && !b) return "　";
        return $"<color=#ffd84d>★{(f ? GetString("Title.MarkFront") : "")}{(b ? GetString("Title.MarkBack") : "")}</color> ";
    }
}
