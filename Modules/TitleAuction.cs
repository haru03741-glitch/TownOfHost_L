using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using TMPro;
using UnityEngine;
using static TownOfHostL.Translator;
using Object = UnityEngine.Object;

namespace TownOfHostL.Modules;

public static partial class TitleSystem
{
    static bool IsAuctionWord(string w) => w?.ToLowerInvariant() is "au" or "auction" or "オークション" or "競売";

    sealed class AuctionItem
    {
        public long Id, Start, Buy, Bid, Bids, Min;
        public Title Title;
        public bool Mine, Top, Joined;
        public float EndAt;
        public long Price => Bids > 0 ? Bid : Start;
    }

    sealed class AuctionNews
    {
        public string Kind = "";
        public Title Title;
        public long L;
        public bool Seen;
    }

    sealed class AuctionData
    {
        public long Balance, Unread, PerUser, Fee;
        public List<AuctionItem> Items = new();
        public List<AuctionNews> News = new();
        public List<int> Hours = new();
    }

    static AuctionItem ReadAuctionItem(JsonElement e, long now, float at) => new()
    {
        Id = Num(e, "id"), Start = Num(e, "start"), Buy = Num(e, "buy"), Bid = Num(e, "bid"), Bids = Num(e, "bids"), Min = Num(e, "min"),
        Title = ReadTitle(e.GetProperty("title")), Mine = Flag(e, "mine"), Top = Flag(e, "top"), Joined = Flag(e, "joined"),
        EndAt = at + (Num(e, "end") - now) / 1000f,
    };

    static AuctionData ReadAuction(JsonElement r, float at)
    {
        var d = new AuctionData { Balance = Num(r, "balance"), Unread = Num(r, "unread") };
        var now = Num(r, "now");
        if (r.TryGetProperty("items", out var items) && items.ValueKind == JsonValueKind.Array)
            foreach (var x in items.EnumerateArray()) d.Items.Add(ReadAuctionItem(x, now, at));
        if (r.TryGetProperty("news", out var news) && news.ValueKind == JsonValueKind.Array)
            foreach (var x in news.EnumerateArray())
                d.News.Add(new AuctionNews { Kind = Str(x, "kind"), L = Num(x, "L"), Seen = Flag(x, "seen"), Title = new Title { Name = Str(x, "name"), Color = Str(x, "color"), Count = (int)Math.Max(1, Num(x, "n")) } });
        if (r.TryGetProperty("rules", out var rules))
        {
            d.PerUser = Num(rules, "perUser");
            d.Fee = Num(rules, "fee");
            if (rules.TryGetProperty("hours", out var hs) && hs.ValueKind == JsonValueKind.Array)
                foreach (var h in hs.EnumerateArray()) if (h.TryGetInt32(out var i)) d.Hours.Add(i);
        }
        return d;
    }

    static string AuctionError(int code, JsonElement r) => Str(r, "error") switch
    {
        "au_low" => string.Format(GetString("Title.Au_au_low"), FmtL(Num(r, "min"))),
        "au_mine_full" => string.Format(GetString("Title.Au_au_mine_full"), Num(r, "most")),
        "worn" => GetString("Title.Au_worn"),
        "too_many_sell" => string.Format(GetString("Title.Au_too_many_sell"), Num(r, "most")),
        "too_many" => GetString("Title.TradeTooMany"),
        "bad_count" => GetString("Title.TradeBadCount"),
        "au_none" or "au_own" or "au_price" or "au_buy_low" or "au_hours" or "au_cant" or "au_has_bid" or "au_full" or "au_no_buy" or "bad_act" => GetString("Title.Au_" + Str(r, "error")),
        _ => EcoError(code, r),
    };

    static string AuctionLeft(float seconds)
    {
        int s = Mathf.Max(0, Mathf.CeilToInt(seconds));
        if (s >= 3600) return string.Format(GetString("Title.AuLeftH"), s / 3600, s % 3600 / 60);
        return string.Format(GetString("Title.AuLeftM"), s / 60, (s % 60).ToString("00"));
    }

    static string AuctionNewsLine(AuctionNews n) => string.Format(GetString("Title.AuNews_" + n.Kind), Colored(n.Title) + CountMark(n.Title), FmtL(n.L));
    static string AuctionMark(AuctionItem x) => x.Mine ? GetString("Title.AuMine") : x.Top ? $"<color=#7fd18b>{GetString("Title.AuTop")}</color>" : x.Joined ? $"<color=#ff6a6a>{GetString("Title.AuOut")}</color>" : "";

    static async Task AuctionCommand(string arg, string fc, string hostFc, string key, bool local, Action<string> reply)
    {
        var words = arg.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (words.Length == 0 && local)
        {
            RunOnMain(() => { if (AuctionUi.Open()) reply(GetString("Title.AuOpened")); });
            return;
        }
        var wait = AntiSpam.Check(fc, "eco", 2, 6);
        if (wait > 0) { reply(string.Format(GetString("AntiSpam.Wait"), wait)); return; }
        bool ok = words.Length > 0 && IsOk(words[^1]);
        if (ok) words = words[..^1];
        var w0 = words.Length > 0 ? words[0].ToLowerInvariant() : "";

        if (w0 is "sell" or "売る" or "出品")
        {
            var mine = await FetchMine(fc).ConfigureAwait(false);
            if (mine == null) { reply(GetString("Title.ServerError")); return; }
            long price = 0, buy = 0;
            int n = 1, hours = 24;
            if (words.Length < 3 || !long.TryParse(words[2], out price) || (words.Length > 3 && !long.TryParse(words[3], out buy))
                || (words.Length > 4 && !int.TryParse(words[4], out hours)) || (words.Length > 5 && !int.TryParse(words[5], out n)))
            {
                reply(GetString("Title.AuSellUsage"));
                return;
            }
            var t = Pick(mine.Titles, words[1]);
            if (t == null) { reply(GetString("Title.NotOwned")); return; }
            var (sc, sr) = await PostEco(fc, hostFc, key, new() { ["act"] = "au_sell", ["id"] = t.Id, ["n"] = n, ["price"] = price, ["buy"] = buy, ["hours"] = hours, ["dry"] = !ok }).ConfigureAwait(false);
            if (sc != 200) { reply(AuctionError(sc, sr)); return; }
            var what = Colored(t) + (n > 1 ? $" ×{n}" : "");
            if (!ok)
            {
                reply(string.Format(GetString("Title.AuSellPreview"), what, FmtL(price), buy > 0 ? FmtL(buy) : GetString("Title.AuNoBuy"), hours, Num(sr, "fee"))
                      + "\n" + string.Format(GetString("Title.EcoConfirm"), $"/ti au {string.Join(" ", words)} ok"));
                return;
            }
            RefreshSoon();
            reply(string.Format(GetString("Title.AuSold"), what, Num(sr.GetProperty("item"), "id")));
            return;
        }

        if (w0 is "x" or "cancel" or "取り下げ")
        {
            if (words.Length < 2 || !long.TryParse(words[1].TrimStart('#'), out var cid)) { reply(GetString("Title.AuUsage")); return; }
            var (cc, cr) = await PostEco(fc, hostFc, key, new() { ["act"] = "au_cancel", ["aid"] = cid }).ConfigureAwait(false);
            if (cc != 200) { reply(AuctionError(cc, cr)); return; }
            RefreshSoon();
            reply(GetString("Title.AuCancelled"));
            return;
        }

        if (long.TryParse(w0.TrimStart('#'), out var aid) && w0.Length > 0 && !w0.StartsWith("-") && words.Length > 1)
        {
            bool buyNow = words[1].ToLowerInvariant() is "buy" or "b" or "即決";
            long bid = 0;
            if (!buyNow && !long.TryParse(words[1], out bid)) { reply(GetString("Title.AuUsage")); return; }
            var args = new Dictionary<string, object> { ["act"] = buyNow ? "au_buy" : "au_bid", ["aid"] = aid, ["dry"] = !ok };
            if (!buyNow) args["L"] = bid;
            var (bc, br) = await PostEco(fc, hostFc, key, args).ConfigureAwait(false);
            if (bc != 200) { reply(AuctionError(bc, br)); return; }
            var it = ReadAuctionItem(br.GetProperty("item"), 0, 0f);
            var name = Colored(it.Title) + CountMark(it.Title);
            var amount = LColor(FmtL(Num(br, "L")));
            if (!ok)
            {
                reply(string.Format(GetString(Flag(br, "win") ? "Title.AuWinPreview" : "Title.AuBidPreview"), name, amount, FmtL(Num(br, "balance")), FmtL(Num(br, "balance") - Num(br, "pay")))
                      + "\n" + string.Format(GetString("Title.EcoConfirm"), $"/ti au {string.Join(" ", words)} ok"));
                return;
            }
            if (Flag(br, "win")) RefreshSoon();
            reply(string.Format(GetString(Flag(br, "win") ? "Title.AuWon" : "Title.AuBidDone"), name, amount, FmtL(Num(br, "balance"))));
            return;
        }

        var (c, r) = await PostEco(fc, hostFc, key, new() { ["act"] = "au" }).ConfigureAwait(false);
        if (c != 200) { reply(AuctionError(c, r)); return; }
        var d = ReadAuction(r, 0f);
        const int per = 8;
        int page = Math.Max(1, PageArg(w0)), pages = Math.Max(1, (d.Items.Count + per - 1) / per);
        page = Math.Min(page, pages);
        var sb = new StringBuilder($"<b>{string.Format(GetString("Title.AuHeader"), d.Items.Count, FmtL(d.Balance))}</b>{(pages > 1 ? $" <size=80%>({page}/{pages})</size>" : "")}\n");
        foreach (var n in d.News.Where(x => !x.Seen).Take(4)) sb.Append("<size=80%>").Append(AuctionNewsLine(n)).Append("</size>\n");
        if (d.Items.Count == 0) sb.Append(GetString("Title.AuEmpty")).Append('\n');
        foreach (var x in d.Items.Skip((page - 1) * per).Take(per))
        {
            var mark = AuctionMark(x);
            sb.Append($"#{x.Id} ").Append(Colored(x.Title)).Append(CountMark(x.Title)).Append(RarityMark(x.Title)).Append(' ').Append(LColor(FmtL(x.Price)))
              .Append($" <size=80%>{(x.Buy > 0 ? string.Format(GetString("Title.AuBuyShort"), FmtL(x.Buy)) + " " : "")}{AuctionLeft(x.EndAt)}{(mark.Length > 0 ? " " + mark : "")}</size>\n");
        }
        sb.Append(GetString("Title.AuUsage"));
        reply(sb.ToString());
        if (d.Unread > 0) await PostAuctionRead(fc, hostFc, key).ConfigureAwait(false);
    }

    static async Task PostAuctionRead(string fc, string hostFc, string key)
    {
        await Task.Delay(1200).ConfigureAwait(false);
        await PostEco(fc, hostFc, key, new() { ["act"] = "au_read" }).ConfigureAwait(false);
    }

    internal static Transform UiRoot => TradeUi.OpenRoot ?? AuctionUi.OpenRoot;

    internal static class AuctionUi
    {
        enum Page { List, Mine, Sell, News, Item }

        const int RowsPerPage = 7;
        const float RowH = 0.44f;
        static readonly long[] Steps = { 1, 10, 100, 1000 };

        static GameObject root;
        static Transform content;
        static readonly List<int> slots = new();
        static bool open, busy, loading, confirming;
        static Page page = Page.List, from = Page.List;
        static string status = "";
        static AuctionData data;
        static List<Title> mine;
        static string mineFront = "", mineBack = "";
        static int listPage, sellPage, sellSel = -1, sellCount = 1;
        static long itemId, amount, price = 10, buyout;
        static int hours = 24;
        static float nextPoll, nextCount;
        static int asked;
        static readonly List<(TextMeshPro text, float end)> clocks = new();
        static int clockShown = -1;

        internal static bool Supported { get; private set; }
        internal static long Unread { get; private set; }
        internal static Transform OpenRoot => open && root ? root.transform : null;

        static string Fc => PlayerControl.LocalPlayer ? FriendCodeOf(PlayerControl.LocalPlayer) : "";
        static bool Usable => IsConfigured && GameStates.IsLobby && PlayerControl.LocalPlayer && HudManager.Instance && Fc.Length > 0;

        public static bool Open()
        {
            if (!Usable) return false;
            TradeUi.Close();
            open = true;
            page = Page.List;
            listPage = 0;
            status = "";
            confirming = busy = false;
            loading = data == null;
            nextPoll = 0f;
            Rebuild();
            return true;
        }

        public static void Close()
        {
            open = false;
            Clear();
            if (root) Object.Destroy(root);
            root = null;
            content = null;
        }

        internal static void Update()
        {
            if (!Usable)
            {
                if (open) Close();
                data = null;
                nextCount = 0f;
                return;
            }
            if (Time.unscaledTime >= nextCount)
            {
                nextCount = Time.unscaledTime + 60f;
                FetchCount(Fc);
            }
            if (!open) return;
            if (Input.GetKeyDown(KeyCode.Escape) || !root) { Close(); return; }
            if (Time.unscaledTime >= nextPoll && !busy)
            {
                nextPoll = Time.unscaledTime + 15f;
                Fetch();
            }
            int now = (int)Time.unscaledTime;
            if (now == clockShown) return;
            clockShown = now;
            bool over = false;
            foreach (var (text, end) in clocks)
            {
                if (!text) continue;
                float left = end - Time.unscaledTime;
                text.text = left > 0f ? AuctionLeft(left) : GetString("Title.AuOver");
                text.color = left < 600f ? Print.Shu : Print.Dim;
                over |= left <= 0f && left > -1f;
            }
            if (over) nextPoll = Math.Min(nextPoll, Time.unscaledTime + 1.5f);
        }

        static async void FetchCount(string fc)
        {
            try
            {
                using var res = await http.GetAsync($"{BaseUrl}/titles/auction?fc={Uri.EscapeDataString(fc)}").ConfigureAwait(false);
                if (!res.IsSuccessStatusCode) { if ((int)res.StatusCode == 404) RunOnMain(() => Supported = false); return; }
                using var doc = JsonDocument.Parse(await res.Content.ReadAsStringAsync().ConfigureAwait(false));
                var n = Num(doc.RootElement, "unread");
                RunOnMain(() => { Supported = true; Unread = n; });
            }
            catch (Exception e) { Logger.Warn($"オークションの数を引けない: {e.Message}", Tag); }
        }

        static async void Fetch()
        {
            var fc = Fc;
            var key = RelayKey.Of(fc);
            int id = ++asked;
            try
            {
                var (code, r) = await PostEco(fc, null, key, new() { ["act"] = "au" }).ConfigureAwait(false);
                RunOnMain(() =>
                {
                    if (id != asked) return;
                    loading = false;
                    if (code != 200) { if (data == null) Say(AuctionError(code, r)); return; }
                    var next = ReadAuction(r, Time.unscaledTime);
                    bool same = data != null && Key(data) == Key(next);
                    data = next;
                    Unread = data.Unread;
                    if (data.Hours.Count > 0 && !data.Hours.Contains(hours)) hours = data.Hours[data.Hours.Count / 2];
                    if (page == Page.Item && Item() is { } x && amount < x.Min) { amount = x.Min; confirming = false; }
                    if (open && !same) Rebuild();
                });
            }
            catch (Exception e)
            {
                Logger.Warn($"オークションを引けない: {e.Message}", Tag);
                RunOnMain(() => { if (id != asked) return; loading = false; Say(GetString("Title.ServerError")); });
            }
        }

        static string Key(AuctionData d) => $"{d.Balance}/{d.News.Count}/{d.Unread}/" + string.Join(",", d.Items.Select(x => $"{x.Id}:{x.Bid}:{x.Bids}:{x.Top}:{Mathf.RoundToInt(x.EndAt / 5f)}"));

        static async void FetchTitles()
        {
            var fc = Fc;
            mine = null;
            try
            {
                var m = await FetchMine(fc).ConfigureAwait(false);
                RunOnMain(() =>
                {
                    mine = m?.Titles ?? new List<Title>();
                    mineFront = m?.Front ?? "";
                    mineBack = m?.Back ?? "";
                    if (open && page == Page.Sell) Rebuild();
                });
            }
            catch (Exception e)
            {
                Logger.Warn($"二つ名を引けない: {e.Message}", Tag);
                RunOnMain(() => { mine = new List<Title>(); Say(GetString("Title.ServerError")); });
            }
        }

        static async void Send(Dictionary<string, object> args, Func<JsonElement, string> done)
        {
            if (busy) return;
            var fc = Fc;
            var key = RelayKey.Of(fc);
            busy = true;
            asked++;
            status = GetString("Title.UiSending");
            Rebuild();
            int code = 0;
            JsonElement r = default;
            try { (code, r) = await PostEco(fc, null, key, args).ConfigureAwait(false); }
            catch (Exception e) { Logger.Warn($"オークションへ送れない: {e.Message}", Tag); }
            RunOnMain(() =>
            {
                busy = false;
                confirming = false;
                nextPoll = Time.unscaledTime + 1.1f;
                if (code == 200)
                {
                    var text = done(r);
                    RefreshSoon();
                    HostNote.Post(text);
                    Say(text);
                }
                else Say(code == 0 ? GetString("Title.ServerError") : AuctionError(code, r));
            });
        }

        static void Say(string text)
        {
            status = (text ?? "").Split('\n')[0];
            if (open) Rebuild();
        }

        static AuctionItem Item() => data?.Items.FirstOrDefault(x => x.Id == itemId);

        static void Clear()
        {
            clocks.Clear();
            clockShown = -1;
            if (slots.Count > 0) SettingsUI.UiActions.Release(slots);
            if (!content) return;
            TradeUi.ForgetHover(content);
            for (int i = content.childCount - 1; i >= 0; i--)
            {
                var c = content.GetChild(i).gameObject;
                c.transform.SetParent(null, false);
                Object.Destroy(c);
            }
        }

        static void Btn(Vector2 c, Vector2 size, string label, bool primary, Action click, TextAlignmentOptions align = TextAlignmentOptions.Center)
            => TradeUi.Button(c, size, label, primary, click, align, content, slots);

        static TextMeshPro Txt(string s, Vector2 at, float size, Color color, float width, TextAlignmentOptions align = TextAlignmentOptions.Left, bool bold = false)
        {
            var t = Print.Text(content, s, at, size, color, 10, align, width, 0.5f, bold);
            Print.Fit(t, Mathf.Min(1.1f, size), size);
            return t;
        }

        static void Go(Page to)
        {
            page = to;
            status = "";
            confirming = false;
            listPage = 0;
            if (to == Page.Sell) { sellSel = -1; sellPage = 0; FetchTitles(); }
            if (to == Page.News && data is { Unread: > 0 })
            {
                data.Unread = Unread = 0;
                var fc = Fc;
                var key = RelayKey.Of(fc);
                nextPoll = Time.unscaledTime + 15f;
                _ = Read();
                async Task Read()
                {
                    try { await PostAuctionRead(fc, null, key).ConfigureAwait(false); }
                    catch (Exception e) { Logger.Warn($"知らせを読んだ印を送れない: {e.Message}", Tag); }
                }
            }
            Rebuild();
        }

        static void Rebuild()
        {
            if (!open || !HudManager.Instance) return;
            if (!root)
            {
                root = Print.Node("TohlTitleAuctionUi", HudManager.Instance.transform);
                root.transform.localPosition = new Vector3(0f, 0f, -60f);
                root.AddComponent<UnityEngine.Rendering.SortingGroup>().sortingOrder = 560;
                Print.Rect(root.transform, Vector2.zero, new Vector2(30f, 20f), Print.WithA(Color.black, 0.97f), 0, 0f, "Back");
                content = Print.Node("Content", root.transform).transform;
                content.localPosition = new Vector3(0f, 0f, -1f);
            }
            Clear();
            TradeUi.Hit(content, Vector2.zero, new Vector2(30f, 20f), null, 0.5f, null, slots);
            var b = Print.Block(content, new Vector2(-3.1f, 2.42f), new Vector2(4.5f, 0.95f), Print.Ai, 2, -1.2f);
            Print.Text(b.transform, GetString("Title.AuTitle"), new Vector2(-1.95f + 0.07f, -0.06f), 4.8f, Print.Shu, 3, TextAlignmentOptions.Left, 4f, 0.9f, true);
            Print.Text(b.transform, GetString("Title.AuTitle"), new Vector2(-1.95f, 0f), 4.8f, Print.Paper, 4, TextAlignmentOptions.Left, 4f, 0.9f, true);
            if (data != null) Txt(string.Format(GetString("Title.AuBalance"), FmtL(data.Balance)), new Vector2(-0.6f, 2.42f), 2.2f, Print.Ki, 4.2f, TextAlignmentOptions.Left, true);
            Btn(new Vector2(4.55f, 2.45f), new Vector2(1.3f, 0.5f), GetString("Title.UiClose"), false, Close);
            var tabs = new (Page p, string s)[]
            {
                (Page.List, GetString("Title.AuTabList")), (Page.Mine, GetString("Title.AuTabMine")), (Page.Sell, GetString("Title.AuTabSell")),
                (Page.News, GetString("Title.AuTabNews") + (data is { Unread: > 0 } ? $" ({data.Unread})" : "")),
            };
            var now = page == Page.Item ? from : page;
            for (int i = 0; i < tabs.Length; i++)
            {
                var (p, s) = tabs[i];
                Btn(new Vector2(-3.95f + i * 2.63f, 1.6f), new Vector2(2.45f, 0.48f), s, now == p, busy ? null : () => Go(p));
            }
            if (page == Page.Sell) BuildSell();
            else if (data == null)
                Txt(GetString(loading ? "Title.AuLoading" : "Title.ServerError"), new Vector2(0f, 0.3f), 2.2f, Print.Dim, 9f, TextAlignmentOptions.Center);
            else if (page == Page.News) BuildNews();
            else if (page == Page.Item) BuildItem();
            else BuildList(page == Page.Mine ? data.Items.Where(x => x.Mine || x.Joined).ToList() : data.Items);
            if (status.Length > 0) Txt(status, new Vector2(-5.1f, -2.72f), 1.8f, Print.Paper, page == Page.Item || page == Page.Sell ? 5.6f : 7.2f);
        }

        static void Pager(int count, int per, ref int at, Action<int> set)
        {
            int pages = Mathf.Max(1, (count + per - 1) / per);
            at = Mathf.Clamp(at, 0, pages - 1);
            if (pages <= 1) return;
            int p = at;
            Btn(new Vector2(3.3f, -2.72f), new Vector2(0.6f, 0.46f), "◀", false, p > 0 ? () => { set(p - 1); Rebuild(); } : null);
            Txt($"{p + 1}/{pages}", new Vector2(4.05f, -2.72f), 1.8f, Print.Paper, 0.8f, TextAlignmentOptions.Center, true);
            Btn(new Vector2(4.8f, -2.72f), new Vector2(0.6f, 0.46f), "▶", false, p < pages - 1 ? () => { set(p + 1); Rebuild(); } : null);
        }

        static void BuildList(List<AuctionItem> list)
        {
            if (list.Count == 0)
            {
                Txt(GetString(page == Page.Mine ? "Title.AuMineEmpty" : "Title.AuEmpty"), new Vector2(0f, 0.3f), 2.2f, Print.Dim, 9f, TextAlignmentOptions.Center);
                return;
            }
            Pager(list.Count, RowsPerPage, ref listPage, p => listPage = p);
            for (int r = 0; r < RowsPerPage; r++)
            {
                int i = listPage * RowsPerPage + r;
                if (i >= list.Count) break;
                var x = list[i];
                float y = 0.95f - r * RowH;
                Print.Rect(content, new Vector2(0f, y - RowH / 2f), new Vector2(10.3f, 0.012f), Print.WithA(Print.Paper, 0.18f), 8);
                Txt(Colored(x.Title) + CountMark(x.Title) + RarityMark(x.Title), new Vector2(-5.1f, y), 2f, Color.white, 4.9f);
                Txt(AuctionMark(x), new Vector2(-0.1f, y), 1.6f, Print.Paper, 1.6f);
                Txt(FmtL(x.Price), new Vector2(3.1f, y), 2.1f, Print.Ki, 1.8f, TextAlignmentOptions.Right, true);
                clocks.Add((Txt("", new Vector2(5.1f, y), 1.6f, Print.Dim, 1.8f, TextAlignmentOptions.Right), x.EndAt));
                TradeUi.Hit(content, new Vector2(0f, y), new Vector2(10.3f, RowH), () =>
                {
                    from = page;
                    page = Page.Item;
                    itemId = x.Id;
                    amount = x.Min;
                    status = "";
                    confirming = false;
                    Rebuild();
                }, -0.3f, null, slots);
            }
        }

        static void BuildNews()
        {
            if (data.News.Count == 0) { Txt(GetString("Title.AuNewsEmpty"), new Vector2(0f, 0.3f), 2.2f, Print.Dim, 9f, TextAlignmentOptions.Center); return; }
            Pager(data.News.Count, RowsPerPage, ref listPage, p => listPage = p);
            for (int r = 0; r < RowsPerPage; r++)
            {
                int i = listPage * RowsPerPage + r;
                if (i >= data.News.Count) break;
                Txt(AuctionNewsLine(data.News[i]), new Vector2(-5.1f, 0.95f - r * RowH), 1.9f, Print.Paper, 10.2f);
            }
        }

        static void BuildItem()
        {
            var x = Item();
            Btn(new Vector2(4.45f, 0.95f), new Vector2(1.5f, 0.46f), GetString("Title.UiBack"), false, busy ? null : () => { page = from; status = ""; confirming = false; Rebuild(); });
            if (x == null) { Txt(GetString("Title.Au_au_none"), new Vector2(-5.1f, 0.95f), 2.2f, Print.Paper, 8f); return; }
            var ink = Print.InkOf(x.Title.Color, Print.Ai);
            var b = Print.Block(content, new Vector2(-1.2f, 0.55f), new Vector2(7.6f, 1.15f), ink, 8, -0.8f);
            var name = Print.Text(b.transform, Print.Plain(x.Title) + (x.Title.Count > 1 ? $" ×{ShortCount(x.Title.Count)}" : ""), new Vector2(-3.5f, 0f), 4.2f, Print.TextOn(ink), 9, TextAlignmentOptions.Left, 7f, 1f, true);
            Print.Fit(name, 1.6f, 4.2f);
            Txt($"#{x.Id}{RarityMark(x.Title)}  {AuctionMark(x)}", new Vector2(-5.0f, -0.3f), 1.8f, Print.Paper, 5f);
            clocks.Add((Txt("", new Vector2(5.1f, -0.3f), 2f, Print.Dim, 4f, TextAlignmentOptions.Right), x.EndAt));
            Txt(string.Format(GetString(x.Bids > 0 ? "Title.AuNow" : "Title.AuStart"), FmtL(x.Price), x.Bids), new Vector2(-5.0f, -0.8f), 2.6f, Print.Ki, 9f, TextAlignmentOptions.Left, true);
            if (x.Mine)
            {
                if (x.Bids > 0) Txt(GetString("Title.AuMineBid"), new Vector2(-5.0f, -1.5f), 1.9f, Print.Dim, 9f);
                else Btn(new Vector2(3.95f, -2.62f), new Vector2(2.5f, 0.6f), GetString("Title.AuCancelBtn"), true, busy ? null : () => Send(new() { ["act"] = "au_cancel", ["aid"] = x.Id }, _ => { page = from; return GetString("Title.AuCancelled"); }));
                return;
            }
            amount = Math.Max(amount, x.Min);
            long own = x.Top ? x.Bid : 0;
            long most = data.Balance + own;
            Txt(GetString("Title.AuYourBid"), new Vector2(-5.0f, -1.4f), 1.9f, Print.Paper, 1.8f);
            Txt(FmtL(amount), new Vector2(-1.75f, -1.4f), 2.8f, amount > most ? Print.Shu : Print.Paper, 2.6f, TextAlignmentOptions.Center, true);
            Btn(new Vector2(0.45f, -1.4f), new Vector2(1.5f, 0.44f), GetString("Title.AuMin"), false, busy ? null : () => { amount = x.Min; confirming = false; Rebuild(); });
            for (int i = 0; i < Steps.Length; i++)
            {
                long s = Steps[i];
                Btn(new Vector2(1.75f + i * 0.96f, -1.4f), new Vector2(0.9f, 0.44f), "+" + s, false, !busy && amount + s <= most ? () => { amount += s; confirming = false; Rebuild(); } : null);
            }
            if (amount > most) Txt(string.Format(GetString("Title.AuShort"), FmtL(amount - most)), new Vector2(-5.0f, -1.95f), 1.8f, Print.Shu, 9f);
            else if (confirming) Txt(GetString("Title.AuConfirmNote"), new Vector2(-5.0f, -1.95f), 1.8f, Print.Paper, 9f);
            bool win = x.Buy > 0 && amount >= x.Buy;
            Btn(new Vector2(3.95f, -2.62f), new Vector2(2.5f, 0.6f), GetString(confirming ? "Title.AuAgain" : "Title.AuBid"), true, busy || amount > most || win ? null : () =>
            {
                if (!confirming) { confirming = true; status = ""; Rebuild(); return; }
                Send(new() { ["act"] = "au_bid", ["aid"] = x.Id, ["L"] = amount }, r => string.Format(GetString("Title.AuBidDone"), Colored(x.Title), FmtL(Num(r, "L")), FmtL(Num(r, "balance"))));
            });
            if (x.Buy > 0)
                Btn(new Vector2(1.35f, -2.62f), new Vector2(2.5f, 0.6f), string.Format(GetString("Title.AuBuyBtn"), FmtL(x.Buy)), win, busy || x.Buy > most ? null : () =>
                {
                    if (!win || !confirming) { amount = x.Buy; confirming = true; status = GetString("Title.AuBuyAgain"); Rebuild(); return; }
                    Send(new() { ["act"] = "au_buy", ["aid"] = x.Id }, r => { page = from; return string.Format(GetString("Title.AuWon"), Colored(x.Title), FmtL(x.Buy), FmtL(Num(r, "balance"))); });
                });
        }

        static void BuildSell()
        {
            if (mine == null) { Txt(GetString("Title.UiLoading"), new Vector2(0f, 0.3f), 2.2f, Print.Dim, 9f, TextAlignmentOptions.Center); return; }
            if (mine.Count == 0) { Txt(GetString("Title.UiNone"), new Vector2(0f, 0.3f), 2.2f, Print.Dim, 9f, TextAlignmentOptions.Center); return; }
            int pages = (mine.Count + RowsPerPage - 1) / RowsPerPage;
            sellPage = Mathf.Clamp(sellPage, 0, pages - 1);
            for (int r = 0; r < RowsPerPage; r++)
            {
                int i = sellPage * RowsPerPage + r;
                if (i >= mine.Count) break;
                var t = mine[i];
                float y = 0.95f - r * RowH;
                bool on = i == sellSel;
                if (on) Print.Block(content, new Vector2(-2.75f, y), new Vector2(4.8f, RowH - 0.02f), Print.Ai, 8, 0.4f);
                else Print.Rect(content, new Vector2(-2.75f, y - RowH / 2f), new Vector2(4.7f, 0.012f), Print.WithA(Print.Paper, 0.18f), 8);
                Txt(on ? $"{Print.Swatch(t)} {Print.Plain(t)}{(t.Count > 1 ? $" ×{ShortCount(t.Count)}" : "")}" : Colored(t) + CountMark(t), new Vector2(-5.05f, y), 1.9f, on ? Print.Paper : Color.white, 4.6f);
                TradeUi.Hit(content, new Vector2(-2.75f, y), new Vector2(4.8f, RowH), () => { sellSel = i; sellCount = 1; price = Math.Max(1, t.Sell); buyout = 0; confirming = false; status = ""; Rebuild(); }, -0.3f, null, slots);
            }
            if (pages > 1)
            {
                Btn(new Vector2(-3.5f, -2.2f), new Vector2(0.6f, 0.42f), "◀", false, sellPage > 0 ? () => { sellPage--; Rebuild(); } : null);
                Txt($"{sellPage + 1}/{pages}", new Vector2(-2.75f, -2.2f), 1.8f, Print.Paper, 0.9f, TextAlignmentOptions.Center, true);
                Btn(new Vector2(-2.0f, -2.2f), new Vector2(0.6f, 0.42f), "▶", false, sellPage < pages - 1 ? () => { sellPage++; Rebuild(); } : null);
            }
            if (sellSel < 0 || sellSel >= mine.Count) { Txt(GetString("Title.AuPick"), new Vector2(0.1f, 0.95f), 2f, Print.Dim, 5f); return; }
            var pick = mine[sellSel];
            int most = pick.Id == mineFront || pick.Id == mineBack ? pick.Count - 1 : pick.Count;
            if (most <= 0) { Txt(GetString("Title.Au_worn"), new Vector2(0.1f, 0.95f), 2f, Print.Paper, 5f); return; }

            Txt(GetString("Title.UiCount"), new Vector2(0.1f, 0.95f), 1.8f, Print.Paper, 1.4f);
            Btn(new Vector2(1.75f, 0.95f), new Vector2(0.46f, 0.4f), "−", false, sellCount > 1 ? () => { sellCount--; Changed(); } : null);
            Txt($"{ShortCount(sellCount)} / {ShortCount(most)}", new Vector2(2.75f, 0.95f), 1.9f, Print.Paper, 1.4f, TextAlignmentOptions.Center, true);
            Btn(new Vector2(3.75f, 0.95f), new Vector2(0.46f, 0.4f), "+", false, sellCount < most ? () => { sellCount++; Changed(); } : null);

            PriceRow(0.35f, GetString("Title.AuStartPrice"), price, 1, v => { price = v; if (buyout > 0 && buyout < price) buyout = price; });
            PriceRow(-0.6f, GetString("Title.AuBuyPrice"), buyout, 0, v => buyout = v > 0 ? Math.Max(v, price) : 0);

            Txt(GetString("Title.AuHours"), new Vector2(0.1f, -1.55f), 1.8f, Print.Paper, 1.4f);
            var hs = data?.Hours is { Count: > 0 } list ? list : new List<int> { 24 };
            for (int i = 0; i < hs.Count && i < 6; i++)
            {
                int h = hs[i];
                Btn(new Vector2(1.75f + i * 0.78f, -1.55f), new Vector2(0.7f, 0.4f), string.Format(GetString("Title.AuHour"), h), h == hours, () => { hours = h; Changed(); });
            }
            Txt(string.Format(GetString(confirming ? "Title.AuSellConfirm" : "Title.AuFee"), data?.Fee ?? 0), new Vector2(0.1f, -2.05f), 1.6f, Print.Dim, 5.1f);
            Btn(new Vector2(3.95f, -2.62f), new Vector2(2.5f, 0.6f), GetString(confirming ? "Title.AuAgain" : "Title.AuSellBtn"), true, busy ? null : () =>
            {
                if (!confirming) { confirming = true; status = ""; Rebuild(); return; }
                Send(new() { ["act"] = "au_sell", ["id"] = pick.Id, ["n"] = sellCount, ["price"] = price, ["buy"] = buyout, ["hours"] = hours }, r =>
                {
                    page = Page.Mine;
                    listPage = 0;
                    return string.Format(GetString("Title.AuSold"), Colored(pick), r.TryGetProperty("item", out var it) ? Num(it, "id") : 0);
                });
            });
        }

        static void Changed()
        {
            confirming = false;
            status = "";
            Rebuild();
        }

        static void PriceRow(float y, string label, long value, long min, Action<long> set)
        {
            Txt(label, new Vector2(0.1f, y), 1.8f, Print.Paper, 2.4f);
            Txt(value > 0 ? FmtL(value) : GetString("Title.AuNoBuy"), new Vector2(5.1f, y), 2.3f, value > 0 ? Print.Ki : Print.Dim, 2.5f, TextAlignmentOptions.Right, true);
            Btn(new Vector2(0.5f, y - 0.45f), new Vector2(0.85f, 0.4f), GetString("Title.AuReset"), false, value > min ? () => { set(min); Changed(); } : null);
            for (int i = 0; i < Steps.Length; i++)
            {
                long s = Steps[i];
                Btn(new Vector2(1.55f + i * 1.0f, y - 0.45f), new Vector2(0.92f, 0.4f), "+" + s, false, value + s <= 100000000 ? () => { set(value == 1 && s > 1 ? s : value + s); Changed(); } : null);
            }
        }
    }
}
