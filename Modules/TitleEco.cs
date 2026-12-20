using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using static TownOfHostL.Translator;

namespace TownOfHostL.Modules;

/// <summary>
/// L (エル): 二つ名の鯖が持つ 1 人ずつの通貨。決まり (アドベントの中身・売値・LV・SHOP の品物) は鯖の relay/economy.js。
///   /ti l … 残高と最近の記録・使い方 / /ti ad … アドベントカレンダーを開ける (/ti ad ? で日ごとの中身・/ti ad 12/17 で開け忘れた日)
///   /ti sell 番号 [数] … 売る (/ti sell で売値の一覧) / /ti up 番号 … LV 強化 (/ti up で一覧)
///   /ti shop … SHOP の一覧 / /ti buy 番号 … 買う
///   /ti boost … 強化 (ガチャの確率アップ・日替わりの棚の枠) の段階 / /ti boost 番号 … 1 段上げる (1 = 運・2 = 棚)
///   /ti shelf … 日替わりの棚 (自分だけ・毎日 0:00 に並べ直す) / /ti shelf 番号 … 買う
/// 売る・強化・買うは、まず値段を見せ、後ろに ok を付けて打ち直した時だけ行う (間違えて使わないように)。
/// 鯖は /titles/eco で、/titles/select と同じ鍵の確かめをする
/// </summary>
public static partial class TitleSystem
{
    static string FmtL(long n) => n.ToString("#,0", CultureInfo.InvariantCulture) + " L";
    static string LColor(string s) => $"<color=#ffd84d>{s}</color>";
    static string SafeColor(string c) => c != null && c.Length == 7 && c[0] == '#' && c.Skip(1).All(Uri.IsHexDigit) ? c : "#cccccc";
    static string RarityMark(Title t) => t.RarityName.Length > 0 ? $" <size=80%><color={SafeColor(t.RarityColor)}>[{t.RarityName.RemoveHtmlTags()}]</color></size>" : "";
    /// <summary>LV が 2 以上なら「LV3★★」の印</summary>
    static string LvMark(Title t) => t.Lv > 1 ? $" <size=80%><color=#ffd84d>LV{t.Lv}{t.Mark.RemoveHtmlTags()}</color></size>" : "";

    static bool IsEcoWord(string w) => w.ToLowerInvariant() is "l" or "money" or "残高" or "ad" or "advent" or "アドベント" or "sell" or "売る" or "up" or "強化" or "shop" or "ショップ" or "buy" or "買う"
        or "boost" or "bo" or "ブースト" or "shelf" or "tana" or "棚" or "日替わり";
    static bool IsOk(string w) => w.ToLowerInvariant() is "ok" or "y" or "yes" or "はい";

    static async Task<(int code, JsonElement r)> PostEco(string fc, string hostFc, string key, Dictionary<string, object> args)
    {
        var body = new Dictionary<string, object> { ["fc"] = fc, ["hostFc"] = hostFc ?? "", ["key"] = key };
        foreach (var kv in args) body[kv.Key] = kv.Value;
        using var content = new StringContent(JsonSerializer.Serialize(body), Encoding.UTF8, "application/json");
        using var res = await http.PostAsync($"{BaseUrl}/titles/eco", content).ConfigureAwait(false);
        var text = await res.Content.ReadAsStringAsync().ConfigureAwait(false);
        JsonElement root;
        try { using var doc = JsonDocument.Parse(text); root = doc.RootElement.Clone(); }
        catch { using var doc = JsonDocument.Parse("{}"); root = doc.RootElement.Clone(); }
        return ((int)res.StatusCode, root);
    }
    static long Num(JsonElement r, string name) => r.ValueKind == JsonValueKind.Object && r.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number ? (long)v.GetDouble() : 0;
    static bool Flag(JsonElement r, string name) => r.ValueKind == JsonValueKind.Object && r.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.True;
    static string Str(JsonElement r, string name) => r.ValueKind == JsonValueKind.Object && r.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : "";

    /// <summary>メンテナンス中か鯖に聞く (GET /maint)。メンテ中ならその文、そうでない・聞けない時は null (いつもどおり進める)</summary>
    static async Task<string> MaintText()
    {
        try
        {
            using var res = await http.GetAsync($"{BaseUrl}/maint").ConfigureAwait(false);
            if (!res.IsSuccessStatusCode) return null;
            using var doc = JsonDocument.Parse(await res.Content.ReadAsStringAsync().ConfigureAwait(false));
            var r = doc.RootElement;
            return Flag(r, "on") ? MaintText(r) : null;
        }
        catch { return null; }
    }
    /// <summary>メンテナンスの文 (理由・終わる予定)。r は /maint の返事か、断られた時の maint</summary>
    static string MaintText(JsonElement r)
    {
        var reason = Str(r, "reason").RemoveHtmlTags();
        var until = Num(r, "until");
        var text = GetString("Title.Maintenance");
        if (reason.Length > 0) text += "\n" + string.Format(GetString("Title.MaintenanceReason"), reason);
        if (until > 0) text += "\n" + string.Format(GetString("Title.MaintenanceUntil"), DateTimeOffset.FromUnixTimeMilliseconds(until).ToOffset(TimeSpan.FromHours(9)).ToString("M/d HH:mm"));
        return text;
    }
    /// <summary>書き込みがメンテナンスで断られた時 (503 maintenance) の文</summary>
    static string MaintError(JsonElement r) => MaintText(r.ValueKind == JsonValueKind.Object && r.TryGetProperty("maint", out var m) ? m : r);

    /// <summary>鯖の断りを文にする</summary>
    static string EcoError(int code, JsonElement r)
    {
        var e = Str(r, "error");
        return e switch
        {
            "maintenance" => MaintError(r),
            "no_money" => string.Format(GetString("Title.EcoNoMoney"), FmtL(Num(r, "need")), FmtL(Num(r, "balance"))),
            "key_required" => GetString("Title.KeyRequired"),
            "not_owned" => GetString("Title.NotOwned"),
            "too_many" => GetString("Title.CodeTooMany"),
            "blocked" => GetString("Title.ServerError"),
            "sold_out" or "limit" or "not_selling" or "no_item" or "cant_sell" or "worn" or "lv_max"
                or "advent_done" or "advent_none" or "advent_opened" or "advent_future" or "advent_closed"
                or "advent_not_yet" or "advent_over" or "no_advent" => GetString("Title.Eco_" + e),
            "too_many_sell" => string.Format(GetString("Title.Eco_too_many_sell"), Num(r, "most")),
            "boost_max" or "shelf_bought" or "shelf_none" or "bad_kind" => GetString("Title.Eco_" + e),
            _ => GetString(code == 429 ? "Title.TooFast" : "Title.ServerError"),
        };
    }

    /// <summary>強化の効果の書き方 (確率アップ ×1.2 (限定 ×1.1)・売却 ×1.2・棚 4 枠)</summary>
    static string BoostEffect(string kind, JsonElement x)
    {
        static string M(JsonElement e, string n) => e.ValueKind == JsonValueKind.Object && e.TryGetProperty(n, out var v) && v.ValueKind == JsonValueKind.Number ? v.GetDouble().ToString("0.##", CultureInfo.InvariantCulture) : "1";
        return kind switch
        {
            "luck" => string.Format(GetString("Title.EcoBoostLuck"), M(x, "mult"), M(x, "eventMult")),
            _ => string.Format(GetString("Title.EcoBoostSlots"), Num(x, "slots")),
        };
    }

    /// <summary>/ti l・ad・sell・up・shop・buy・boost・shelf。扱った時は true</summary>
    static async Task<bool> EcoCommand(string[] words, Mine mine, string fc, string hostFc, string key, Action<string> reply)
    {
        if (words.Length == 0 || !IsEcoWord(words[0])) return false;
        var w0 = words[0].ToLowerInvariant();
        var rest = words.Skip(1).ToArray();
        bool ok = rest.Length > 0 && IsOk(rest[^1]);
        if (ok) rest = rest[..^1];
        var wait = AntiSpam.Check(fc, "eco", 2, 6);
        if (wait > 0) { reply(string.Format(GetString("AntiSpam.Wait"), wait)); return true; }

        // ---- 残高と記録 ----
        if (w0 is "l" or "money" or "残高")
        {
            var (c, r) = await PostEco(fc, hostFc, key, new() { ["act"] = "view" }).ConfigureAwait(false);
            if (c != 200) { reply(EcoError(c, r)); return true; }
            var sb = new StringBuilder(string.Format(GetString("Title.EcoBalance"), LColor(FmtL(Num(r, "balance"))))).Append('\n');
            if (r.TryGetProperty("log", out var log) && log.ValueKind == JsonValueKind.Array)
                foreach (var x in log.EnumerateArray().Take(6))
                {
                    var n = Num(x, "n");
                    var at = DateTimeOffset.FromUnixTimeMilliseconds(Num(x, "at")).ToLocalTime().ToString("M/d H:mm");
                    sb.Append($"<size=80%><color=#aaaaaa>{at}</color> {Str(x, "why").RemoveHtmlTags()} <color={(n >= 0 ? "#7fd18b" : "#ff6a6a")}>{(n >= 0 ? "+" : "")}{n:#,0} L</color></size>\n");
                }
            sb.Append(GetString("Title.EcoHelp"));
            reply(sb.ToString());
            return true;
        }

        // ---- アドベントカレンダー ----
        if (w0 is "ad" or "advent" or "アドベント")
        {
            var a0 = rest.Length > 0 ? rest[0] : "";
            if (a0 is "?" or "？" or "list" or "l" or "一覧")
            {
                var (c, r) = await PostEco(fc, hostFc, key, new() { ["act"] = "view" }).ConfigureAwait(false);
                if (c != 200) { reply(EcoError(c, r)); return true; }
                if (!r.TryGetProperty("advent", out var adv) || adv.ValueKind != JsonValueKind.Object) { reply(GetString("Title.Eco_no_advent")); return true; }
                var days = adv.GetProperty("days").EnumerateArray().ToList();
                var sb = new StringBuilder($"<b>{string.Format(GetString("Title.EcoAdvHeader"), Str(adv, "name").RemoveHtmlTags(), Num(adv, "opened"), days.Count)}</b>\n");
                foreach (var d in days)
                {
                    var st = Str(d, "status");
                    var mark = st switch { "opened" => "<color=#7fd18b>✓</color>", "open" => "<color=#ff5a6e>●</color>", "future" => "🔒", _ => "<color=#888888>×</color>" };
                    sb.Append(mark).Append(' ').Append(Str(d, "day").Replace('-', '/')).Append(Flag(d, "today") ? GetString("Title.EcoToday") : "").Append(": ");
                    if (Flag(d, "hidden")) sb.Append('？');
                    else
                    {
                        var parts = new List<string>();
                        if (d.TryGetProperty("titles", out var ts)) foreach (var t in ts.EnumerateArray()) parts.Add(Colored(ReadTitle(t)));
                        if (Num(d, "L") > 0) parts.Add(LColor("+" + FmtL(Num(d, "L"))));
                        sb.Append(string.Join(" ", parts));
                    }
                    sb.Append('\n');
                }
                sb.Append(GetString(Flag(adv, "late") ? "Title.EcoAdvLate" : "Title.EcoAdvNoLate"));
                reply(sb.ToString());
                return true;
            }
            var args = new Dictionary<string, object> { ["act"] = "advent" };
            if (a0.Length > 0)
            {
                // 12/17・12-17 の形で開け忘れた日を選ぶ
                var p = a0.Replace('/', '-').Split('-');
                if (p.Length != 2 || !int.TryParse(p[0], out var mo) || !int.TryParse(p[1], out var dd)) { reply(GetString("Title.EcoAdvUsage")); return true; }
                args["day"] = $"{mo:00}-{dd:00}";
            }
            var (ac, ar) = await PostEco(fc, hostFc, key, args).ConfigureAwait(false);
            if (ac != 200) { reply(EcoError(ac, ar)); return true; }
            var got = new List<string>();
            Title first = null;
            if (ar.TryGetProperty("got", out var g))
            {
                if (g.TryGetProperty("titles", out var ts)) foreach (var t in ts.EnumerateArray()) { var tt = ReadTitle(t); first ??= tt; got.Add(Colored(tt) + CountMark(tt)); }
                if (Num(g, "L") > 0) got.Add(LColor("+" + FmtL(Num(g, "L"))));
            }
            RefreshSoon();
            reply(string.Format(GetString("Title.EcoAdvGot"), Str(ar, "day").Replace('-', '/'), string.Join(" ", got), FmtL(Num(ar, "balance"))));
            // ゲームの中では演出を出さない (結果の文だけ。Web の演出はそのまま)
            return true;
        }

        // ---- 売る ----
        if (w0 is "sell" or "売る")
        {
            var owned = mine.Titles;
            if (rest.Length == 0)
            {
                var sb = new StringBuilder($"<b>{GetString("Title.EcoSellHeader")}</b>\n");
                for (int i = 0; i < owned.Count; i++)
                {
                    var t = owned[i];
                    sb.Append(WornMark(mine, t.Id)).Append(i + 1).Append(". ").Append(Colored(t)).Append(CountMark(t)).Append(RarityMark(t))
                      .Append(t.Sell > 0 ? $" {LColor(FmtL(t.Sell))}" : $" <size=80%><color=#888888>{GetString("Title.EcoCantSellShort")}</color></size>").Append('\n');
                }
                sb.Append(GetString("Title.EcoSellUsage"));
                reply(sb.ToString());
                return true;
            }
            var chosen = Pick(owned, rest[0]);
            if (chosen == null) { reply(GetString("Title.NotOwned")); return true; }
            var n = rest.Length > 1 && int.TryParse(rest[1], out var nn) ? Math.Max(1, nn) : 1;
            var (c, r) = await PostEco(fc, hostFc, key, new() { ["act"] = "sell", ["id"] = chosen.Id, ["n"] = n, ["dry"] = !ok }).ConfigureAwait(false);
            if (c != 200) { reply(EcoError(c, r)); return true; }
            if (!ok)
            {
                var msg = string.Format(GetString("Title.EcoSellPreview"), Colored(chosen), n, LColor(FmtL(Num(r, "price"))), Str(r, "rarityName").RemoveHtmlTags(), FmtL(Num(r, "each")));
                if (Num(r, "lvLost") > 1) msg += "\n" + string.Format(GetString("Title.EcoSellLvLost"), Num(r, "lvLost"));
                reply(msg + "\n" + string.Format(GetString("Title.EcoConfirm"), $"/ti sell {rest[0]}{(n > 1 ? " " + n : "")} ok"));
                return true;
            }
            RefreshSoon();
            reply(string.Format(GetString("Title.EcoSold"), Colored(chosen), n, LColor("+" + FmtL(Num(r, "price"))), FmtL(Num(r, "balance"))));
            return true;
        }

        // ---- LV 強化 ----
        if (w0 is "up" or "強化")
        {
            var owned = mine.Titles;
            if (rest.Length == 0)
            {
                var sb = new StringBuilder($"<b>{GetString("Title.EcoUpHeader")}</b>\n");
                for (int i = 0; i < owned.Count; i++)
                {
                    var t = owned[i];
                    sb.Append(WornMark(mine, t.Id)).Append(i + 1).Append(". ").Append(Colored(t)).Append($" <color=#ffd84d>LV{t.Lv}{t.Mark.RemoveHtmlTags()}</color>")
                      .Append(t.UpCost >= 0 ? $" <size=80%>→ LV{t.Lv + 1} {LColor(FmtL(t.UpCost))}</size>" : $" <size=80%><color=#888888>{GetString("Title.EcoLvMaxShort")}</color></size>").Append('\n');
                }
                sb.Append(GetString("Title.EcoUpUsage"));
                reply(sb.ToString());
                return true;
            }
            var chosen = Pick(owned, rest[0]);
            if (chosen == null) { reply(GetString("Title.NotOwned")); return true; }
            var (c, r) = await PostEco(fc, hostFc, key, new() { ["act"] = "up", ["id"] = chosen.Id, ["dry"] = !ok }).ConfigureAwait(false);
            if (c != 200) { reply(EcoError(c, r)); return true; }
            if (!ok)
            {
                reply(string.Format(GetString("Title.EcoUpPreview"), Colored(chosen), Num(r, "from"), Num(r, "to"), LColor(FmtL(Num(r, "cost"))), FmtL(Num(r, "balance")))
                      + "\n" + string.Format(GetString("Title.EcoConfirm"), $"/ti up {rest[0]} ok"));
                return true;
            }
            RefreshSoon();
            reply(string.Format(GetString("Title.EcoUpDone"), Colored(chosen), Num(r, "to"), FmtL(Num(r, "balance"))));
            return true;
        }

        // ---- 強化 (確率アップ・日替わりの棚の枠) ----
        if (w0 is "boost" or "bo" or "ブースト")
        {
            var (vc, vr) = await PostEco(fc, hostFc, key, new() { ["act"] = "view" }).ConfigureAwait(false);
            if (vc != 200) { reply(EcoError(vc, vr)); return true; }
            var boosts = vr.TryGetProperty("boosts", out var bs) && bs.ValueKind == JsonValueKind.Array ? bs.EnumerateArray().ToList() : new List<JsonElement>();
            if (rest.Length == 0)
            {
                var sb = new StringBuilder($"<b>{string.Format(GetString("Title.EcoBoostHeader"), FmtL(Num(vr, "balance")))}</b>\n");
                for (int i = 0; i < boosts.Count; i++)
                {
                    var b = boosts[i];
                    var kind = Str(b, "kind");
                    sb.Append(i + 1).Append(". ").Append(Str(b, "name").RemoveHtmlTags()).Append($" <color=#ffd84d>{Num(b, "lv")}/{Num(b, "max")}</color> ")
                      .Append(BoostEffect(kind, b.GetProperty("now")));
                    if (b.TryGetProperty("next", out var nx) && nx.ValueKind == JsonValueKind.Object)
                        sb.Append($" <size=80%>→ {BoostEffect(kind, nx)} {LColor(FmtL(Num(nx, "cost")))}</size>");
                    else sb.Append($" <size=80%><color=#888888>{GetString("Title.EcoBoostMaxShort")}</color></size>");
                    sb.Append('\n');
                }
                sb.Append(GetString("Title.EcoBoostUsage"));
                reply(sb.ToString());
                return true;
            }
            var kindArg = rest[0].ToLowerInvariant() switch
            {
                "1" or "luck" or "運" or "確率" => "luck",
                "2" or "shelf" or "棚" or "枠" => "shelf",
                _ => "",
            };
            if (kindArg.Length == 0) { reply(GetString("Title.EcoBoostUsage")); return true; }
            var (c, r) = await PostEco(fc, hostFc, key, new() { ["act"] = "boost", ["kind"] = kindArg, ["dry"] = !ok }).ConfigureAwait(false);
            if (c != 200) { reply(EcoError(c, r)); return true; }
            var name = Str(r, "name").RemoveHtmlTags();
            var before = r.TryGetProperty("before", out var bf) ? BoostEffect(kindArg, bf) : "";
            var after = r.TryGetProperty("after", out var af) ? BoostEffect(kindArg, af) : "";
            if (!ok)
            {
                reply(string.Format(GetString("Title.EcoBoostPreview"), name, Num(r, "to"), before, after, LColor(FmtL(Num(r, "cost"))), FmtL(Num(r, "balance")))
                      + "\n" + string.Format(GetString("Title.EcoConfirm"), $"/ti boost {rest[0]} ok"));
                return true;
            }
            reply(string.Format(GetString("Title.EcoBoostDone"), name, Num(r, "to"), Num(r, "max"), after, FmtL(Num(r, "balance"))));
            return true;
        }

        // ---- 日替わりの棚 ----
        if (w0 is "shelf" or "tana" or "棚" or "日替わり")
        {
            var (vc, vr) = await PostEco(fc, hostFc, key, new() { ["act"] = "view" }).ConfigureAwait(false);
            if (vc != 200) { reply(EcoError(vc, vr)); return true; }
            var shelf = vr.TryGetProperty("shelf", out var sf) && sf.ValueKind == JsonValueKind.Object ? sf : default;
            var list = shelf.ValueKind == JsonValueKind.Object && shelf.TryGetProperty("items", out var its) && its.ValueKind == JsonValueKind.Array ? its.EnumerateArray().ToList() : new List<JsonElement>();
            if (rest.Length == 0)
            {
                var sb = new StringBuilder($"<b>{string.Format(GetString("Title.EcoShelfHeader"), Num(shelf, "slots"), FmtL(Num(vr, "balance")))}</b>\n");
                if (list.Count == 0) sb.Append(GetString("Title.EcoShelfEmpty")).Append('\n');
                for (int i = 0; i < list.Count; i++)
                {
                    var t = ReadTitle(list[i]);
                    sb.Append(i + 1).Append(". ").Append(Colored(t)).Append(RarityMark(t)).Append(' ').Append(LColor(FmtL(Num(list[i], "price"))));
                    if (Flag(list[i], "bought")) sb.Append($" <size=80%><color=#888888>{GetString("Title.EcoShelfBoughtShort")}</color></size>");
                    sb.Append('\n');
                }
                sb.Append(GetString("Title.EcoShelfUsage"));
                reply(sb.ToString());
                return true;
            }
            var sn = GachaNumber(rest[0]);
            if (sn == null || sn < 1 || sn > list.Count) { reply(GetString("Title.Eco_shelf_none")); return true; }
            var st = ReadTitle(list[sn.Value - 1]);
            var (c, r) = await PostEco(fc, hostFc, key, new() { ["act"] = "shelf", ["id"] = st.Id, ["dry"] = !ok }).ConfigureAwait(false);
            if (c != 200) { reply(EcoError(c, r)); return true; }
            if (!ok)
            {
                var price = Num(r, "price"); var bal = Num(r, "balance");
                reply(string.Format(GetString("Title.EcoBuyPreview"), Colored(st), LColor(FmtL(price)), FmtL(bal), FmtL(bal - price))
                      + "\n" + string.Format(GetString("Title.EcoConfirm"), $"/ti shelf {sn} ok"));
                return true;
            }
            RefreshSoon();
            reply(string.Format(GetString("Title.EcoBought"), Colored(st), FmtL(Num(r, "balance"))));
            return true;
        }

        // ---- SHOP ----
        var (sc, sr) = await PostEco(fc, hostFc, key, new() { ["act"] = "view" }).ConfigureAwait(false);
        if (sc != 200) { reply(EcoError(sc, sr)); return true; }
        var items = sr.TryGetProperty("shop", out var sh) && sh.ValueKind == JsonValueKind.Array ? sh.EnumerateArray().ToList() : new List<JsonElement>();
        if (w0 is "shop" or "ショップ" || rest.Length == 0)
        {
            if (items.Count == 0) { reply(GetString("Title.EcoShopEmpty")); return true; }
            var sb = new StringBuilder($"<b>{string.Format(GetString("Title.EcoShopHeader"), FmtL(Num(sr, "balance")))}</b>\n");
            for (int i = 0; i < items.Count; i++)
            {
                var it = items[i];
                var t = ReadTitle(it.GetProperty("title"));
                var left = it.TryGetProperty("left", out var lf) && lf.ValueKind == JsonValueKind.Number ? lf.GetInt64() : -1;
                sb.Append(i + 1).Append(". ").Append(Colored(t)).Append(' ').Append(LColor(FmtL(Num(it, "price"))));
                if (Flag(it, "soldOut")) sb.Append($" <color=#ff5a6e>{GetString("Title.EcoSoldOut")}</color>");
                else if (left >= 0) sb.Append($" <size=80%><color=#aaaaaa>{string.Format(GetString("Title.EcoLeft"), left)}</color></size>");
                if (Flag(it, "limit")) sb.Append($" <size=80%><color=#aaaaaa>{GetString("Title.EcoBoughtMax")}</color></size>");
                sb.Append('\n');
            }
            sb.Append(GetString("Title.EcoBuyUsage"));
            reply(sb.ToString());
            return true;
        }
        // 買う
        var num = GachaNumber(rest[0]);
        if (num == null || num < 1 || num > items.Count) { reply(GetString("Title.EcoNoItem")); return true; }
        var item = items[num.Value - 1];
        var title = ReadTitle(item.GetProperty("title"));
        var (bc, br) = await PostEco(fc, hostFc, key, new() { ["act"] = "buy", ["item"] = Str(item, "key"), ["dry"] = !ok }).ConfigureAwait(false);
        if (bc != 200) { reply(EcoError(bc, br)); return true; }
        if (!ok)
        {
            var price = Num(br, "price"); var bal = Num(br, "balance");
            reply(string.Format(GetString("Title.EcoBuyPreview"), Colored(title), LColor(FmtL(price)), FmtL(bal), FmtL(bal - price))
                  + "\n" + string.Format(GetString("Title.EcoConfirm"), $"/ti buy {num} ok"));
            return true;
        }
        RefreshSoon();
        reply(string.Format(GetString("Title.EcoBought"), Colored(title), FmtL(Num(br, "balance"))));
        return true;
    }
}
