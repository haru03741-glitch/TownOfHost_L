using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using Hazel;
using UnityEngine;
using static TownOfHostL.Translator;

namespace TownOfHostL.Modules;

/// <summary>
/// 二つ名の交換 (/title trade・/ti t)。TownOfHost-hamo の /cmd nit (Modules/TitleHostTrade.cs) を元にした。
/// ・/ti t 名前 で相手の持ち物を見て、/ti t 名前 a b [x y] で「自分の a 番を x 個と相手の b 番を y 個」の交換を申し込む (数を省くと 1 個ずつ)
/// ・相手が /ti t y で承諾 → 両方がそろってから 3 秒後に、2 人ともがもう一度 /ti t y を打つと成立。/ti t n でキャンセル・断る
/// ・申し込みと入れ替えは報告の鯖 (/titles/trade) が受け持つ。持ち物は鯖が確かめ直してから 1 回の書き込みで両方を直すので、
///   片方だけ消える・増えることは無い。2 分たつと鯖の申し込みは消える
/// ・TOHL を入れた人は、同じ流れを交換の画面 (<see cref="TradeUi"/>) で行える。成立した時は演出 (<see cref="Fx"/>) が出る
/// ・相手への知らせ: 自分がホストならその人にだけ送る。同じ版の TOHL を入れた相手には、その人だけへの電文 (TitleTradeNote) で出す。
///   どちらでもなければ、相手に /ti t と打ってもらうと申し込みが見られる (鯖に覚えてあるので)。
///   TOHL を入れた人はロビーの間、鯖の申し込みをときどき見に行くので、電文が届かなくても申し込みの札が出る
/// ・ロビーだけ。試合が始まる・相手がいなくなると、この PC から送った交換は取り消す
/// </summary>
public static partial class TitleSystem
{
    const float TradeConfirmSeconds = 3f;
    const float TradeTimeoutSeconds = 120f;

    /// <summary>/title の後の、交換の言葉</summary>
    static bool IsTradeWord(string word) => word?.ToLowerInvariant() is "t" or "trade" or "tr" or "交換";
    static bool IsYesWord(string w) => w.ToLowerInvariant() is "y" or "yes" or "ok" or "はい" or "承諾" or "accept";
    static bool IsNoWord(string w) => w.ToLowerInvariant() is "n" or "no" or "いいえ" or "キャンセル" or "cancel" or "断る";

    internal sealed class TradeView
    {
        public string Id = "";
        public string Stage = "";
        /// <summary>相手のフレンドコードのハッシュ (/titles/list と同じ)</summary>
        public string Partner = "";
        /// <summary>自分が渡す物・もらう物 (Count は交換する数)</summary>
        public Title Give, Get;
        public bool Accepted, Confirmed, PartnerConfirmed, PartnerAccepted;
        public long WaitMs, ExpiresMs;
        /// <summary>相手からの申し込みで、まだ承諾していない</summary>
        public bool Incoming => Stage == "offered" && PartnerAccepted && !Accepted;
    }

    /// <summary>この PC から鯖へ送った交換 (試合が始まった・相手がいなくなった時に取り消す)。メインスレッドだけで触る</summary>
    sealed class LocalTrade
    {
        public string Fc = "", HostFc, Key = "";
        public byte PartnerId;
        public float At;
        public Action<string> Reply;
    }
    static readonly Dictionary<string, LocalTrade> localTrades = new();

    static TradeView ReadTrade(JsonElement root)
    {
        if (!root.TryGetProperty("trade", out var t) || t.ValueKind != JsonValueKind.Object) return null;
        static int Num(JsonElement e, string name) => e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetInt32(out var i) ? Math.Max(1, i) : 1;
        static bool Yes(JsonElement e, string name) => e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.True;
        var view = new TradeView
        {
            Id = ReadString(t, "id"),
            Stage = ReadString(t, "stage"),
            Partner = ReadString(t, "partner"),
            Give = t.TryGetProperty("give", out var g) && g.ValueKind == JsonValueKind.Object ? ReadTitle(g) : null,
            Get = t.TryGetProperty("get", out var r) && r.ValueKind == JsonValueKind.Object ? ReadTitle(r) : null,
            Accepted = Yes(t, "accepted"),
            Confirmed = Yes(t, "confirmed"),
            PartnerConfirmed = Yes(t, "partnerConfirmed"),
            PartnerAccepted = Yes(t, "partnerAccepted"),
            WaitMs = t.TryGetProperty("wait", out var w) && w.ValueKind == JsonValueKind.Number ? (long)w.GetDouble() : 0,
            ExpiresMs = t.TryGetProperty("expires", out var x) && x.ValueKind == JsonValueKind.Number ? (long)x.GetDouble() : 0,
        };
        if (view.Give != null) view.Give.Count = Num(t, "giveCount");
        if (view.Get != null) view.Get.Count = Num(t, "getCount");
        return view;
    }

    static async Task<TradeView> FetchTrade(string fc)
    {
        using var res = await http.GetAsync($"{BaseUrl}/titles/trade?fc={Uri.EscapeDataString(fc)}").ConfigureAwait(false);
        if (!res.IsSuccessStatusCode) throw new HttpRequestException(((int)res.StatusCode).ToString());
        using var doc = JsonDocument.Parse(await res.Content.ReadAsStringAsync().ConfigureAwait(false));
        return ReadTrade(doc.RootElement);
    }

    static async Task<(int code, string error, string stage, TradeView trade, long left)> PostTrade(string fc, string hostFc, string key, string action,
        string to = "", string give = "", string get = "", int giveCount = 1, int getCount = 1)
    {
        var body = JsonSerializer.Serialize(new Dictionary<string, object>
        {
            ["fc"] = fc, ["hostFc"] = hostFc ?? "", ["key"] = key, ["action"] = action, ["to"] = to, ["give"] = give, ["get"] = get,
            ["giveCount"] = giveCount, ["getCount"] = getCount,
        });
        using var content = new StringContent(body, Encoding.UTF8, "application/json");
        using var res = await http.PostAsync($"{BaseUrl}/titles/trade", content).ConfigureAwait(false);
        string error = "", stage = "";
        TradeView trade = null;
        long left = 0;
        try
        {
            using var doc = JsonDocument.Parse(await res.Content.ReadAsStringAsync().ConfigureAwait(false));
            var r = doc.RootElement;
            error = ReadString(r, "error");
            stage = ReadString(r, "stage");
            trade = ReadTrade(r);
            if (r.TryGetProperty("left", out var l) && l.ValueKind == JsonValueKind.Number) left = (long)l.GetDouble();
        }
        catch { }
        return ((int)res.StatusCode, error, stage, trade, left);
    }

    /// <summary>交換する数を付けた名前 (2 個以上なら ×2・×1.2k)</summary>
    static string WithCount(Title t) => t == null ? "?" : Colored(t) + CountMark(t);

    /// <summary>
    /// /ti t …。Run の始め (メインスレッド・まだ待っていない所) から呼ぶ。部屋の人はここで引いておき、待った後はゲームの物に触らない
    /// </summary>
    static void TradeCommand(string arg, string fc, string hostFc, string key, PlayerControl self, Action<string> reply)
    {
        var parts = arg.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var selfId = self != null ? self.PlayerId : byte.MaxValue;
        // TOHL を入れた人が /ti t だけを打った時は、交換の画面を開く
        if (parts.Length == 0 && hostFc == null && self != null && self.AmOwner && TradeUi.Open())
        {
            reply(GetString("Title.TradeUiOpened"));
            return;
        }
        // 自動で回されないよう、見るだけの時も数える (y を 2 回打つので、間は短め)
        var wait = AntiSpam.Check(fc, "trade", 1.5, 12);
        if (wait > 0) { reply(string.Format(GetString("AntiSpam.Wait"), wait)); return; }
        var room = RoomByHash();
        bool local = hostFc == null;

        if (parts.Length == 0) { TradeStatusAsync(fc, room, reply); return; }
        if (parts.Length == 1 && IsYesWord(parts[0])) { TradeAcceptAsync(fc, hostFc, key, selfId, room, local, reply); return; }
        if (parts.Length == 1 && IsNoWord(parts[0])) { TradeCancelAsync(fc, hostFc, key, selfId, room, local, reply); return; }

        // 名前 a b x y (数つき) か 名前 a b (1 個ずつ)
        int mine = 0, theirs = 0, giveN = 1, getN = 1;
        int numbers = 0;
        if (parts.Length >= 5 && int.TryParse(parts[^4], out mine) && int.TryParse(parts[^3], out theirs) && int.TryParse(parts[^2], out giveN) && int.TryParse(parts[^1], out getN)) numbers = 4;
        else if (parts.Length >= 3 && int.TryParse(parts[^2], out mine) && int.TryParse(parts[^1], out theirs)) { numbers = 2; giveN = getN = 1; }
        // 相手の持ち物を見る時のページ (/ti t 名前 p2)
        int showPage = 0;
        if (numbers == 0 && parts.Length >= 2 && PageArg(parts[^1]) > 0) { showPage = PageArg(parts[^1]); parts = parts[..^1]; }
        var name = string.Join(" ", parts[..^numbers]);
        var target = FindTradePartner(name);
        if (target == null || target.Data == null || target.Data.Disconnected)
        {
            reply(string.Format(GetString("Title.TradeNoPlayer"), ChatPushOut.Escape(name)));
            return;
        }
        if (target.PlayerId == selfId) { reply(GetString("Title.TradeSelf")); return; }
        var targetFc = FriendCodeOf(target);
        if (targetFc.Length == 0) { reply(GetString("Title.NoFriendCode")); return; }
        var targetName = ChatPushOut.Escape(target.GetPlainName() ?? "?");
        if (numbers == 0) { TradeShowAsync(targetFc, targetName, name, Math.Max(1, showPage), reply); return; }
        if (giveN < 1 || getN < 1) { reply(GetString("Title.TradeBadCount")); return; }
        TradeOfferByIndexAsync(fc, hostFc, key, selfId, target.PlayerId, targetFc, targetName, mine, theirs, giveN, getN, reply);
    }

    /// <summary>相手は ID の数字か名前 (名前の一部が 1 人だけに当たればそれ)</summary>
    static PlayerControl FindTradePartner(string name)
    {
        if (byte.TryParse(name, out var id) && Utils.GetPlayerById(id) is { } byId) return byId;
        return ChatCommands.FindPlayer(name);
    }

    /// <summary>部屋の人 (フレンドコードのハッシュ → (PlayerId, 名前))。メインスレッドで呼ぶ</summary>
    static Dictionary<string, (byte id, string name)> RoomByHash()
    {
        var map = new Dictionary<string, (byte, string)>();
        foreach (var pc in Main.AllPlayerControls)
        {
            if (pc == null || pc.Data == null || pc.Data.Disconnected) continue;
            var pfc = FriendCodeOf(pc);
            if (pfc.Length > 0) map[HashOf(pfc)] = (pc.PlayerId, ChatPushOut.Escape(pc.GetPlainName() ?? "?"));
        }
        return map;
    }

    static string PartnerName(Dictionary<string, (byte id, string name)> room, TradeView t)
        => t != null && room.TryGetValue(t.Partner, out var p) ? p.name : "?";
    static byte PartnerId(Dictionary<string, (byte id, string name)> room, TradeView t)
        => t != null && room.TryGetValue(t.Partner, out var p) ? p.id : byte.MaxValue;

    static async void TradeStatusAsync(string fc, Dictionary<string, (byte id, string name)> room, Action<string> reply)
    {
        try
        {
            var t = await FetchTrade(fc).ConfigureAwait(false);
            var sb = new StringBuilder($"<b>{GetString("Title.TradeHeader")}</b>\n");
            if (t != null)
            {
                sb.Append(string.Format(GetString("Title.TradeNow"), PartnerName(room, t), WithCount(t.Give), WithCount(t.Get))).Append('\n');
                sb.Append(GetString(TradeStateKey(t))).Append("\n\n");
            }
            sb.Append(GetString("Title.TradeUsage"));
            reply(sb.ToString());
        }
        catch (Exception e) { Logger.Warn($"交換を引けない: {e.Message}", Tag); reply(GetString("Title.ServerError")); }
    }

    /// <summary>今の交換の様子を言う文の名前</summary>
    static string TradeStateKey(TradeView t) => t.Stage == "accepted"
        ? (t.Confirmed ? "Title.TradeStateConfirmed" : "Title.TradeStateConfirm")
        : t.Incoming ? "Title.TradeStateIncoming" : "Title.TradeStateWaiting";

    static async void TradeShowAsync(string targetFc, string targetName, string typed, int page, Action<string> reply)
    {
        try
        {
            var theirs = await FetchMine(targetFc).ConfigureAwait(false);
            if (theirs == null) { reply(GetString("Title.ServerError")); return; }
            if (theirs.Titles.Count == 0) { reply(string.Format(GetString("Title.TradeTheyNone"), targetName)); return; }
            int pages = (theirs.Titles.Count + ListPageSize - 1) / ListPageSize;
            page = Math.Clamp(page, 1, pages);
            var sb = new StringBuilder($"<b>{string.Format(GetString("Title.TradeTheirList"), targetName, theirs.Titles.Count)}</b>");
            if (pages > 1) sb.Append($" <size=80%>({string.Format(GetString("Title.ListPage"), page, pages, theirs.Titles.Count)})</size>");
            sb.Append('\n');
            for (int i = (page - 1) * ListPageSize; i < Math.Min(theirs.Titles.Count, page * ListPageSize); i++)
                sb.Append(i + 1).Append(". ").Append(Colored(theirs.Titles[i])).Append(CountMark(theirs.Titles[i])).Append('\n');
            if (pages > 1) sb.Append(string.Format(GetString("Title.TradeListNext"), ChatPushOut.Escape(typed), page < pages ? page + 1 : 1)).Append('\n');
            sb.Append(string.Format(GetString("Title.TradeOfferHint"), targetName));
            reply(sb.ToString());
        }
        catch (Exception e) { Logger.Warn($"相手の二つ名を引けない: {e.Message}", Tag); reply(GetString("Title.ServerError")); }
    }

    static async void TradeOfferByIndexAsync(string fc, string hostFc, string key, byte selfId, byte targetId, string targetFc, string targetName,
        int mine, int theirs, int giveN, int getN, Action<string> reply)
    {
        try
        {
            var my = await FetchMine(fc).ConfigureAwait(false);
            var their = await FetchMine(targetFc).ConfigureAwait(false);
            if (my == null || their == null) { reply(GetString("Title.ServerError")); return; }
            if (mine < 1 || mine > my.Titles.Count) { reply(my.Titles.Count == 0 ? GetString("Title.NoneOwned") : string.Format(GetString("Title.TradeBadMine"), my.Titles.Count)); return; }
            if (theirs < 1 || theirs > their.Titles.Count) { reply(their.Titles.Count == 0 ? string.Format(GetString("Title.TradeTheyNone"), targetName) : string.Format(GetString("Title.TradeBadTheirs"), their.Titles.Count, targetName)); return; }
            var give = my.Titles[mine - 1];
            var get = their.Titles[theirs - 1];
            if (giveN > give.Count) { reply(string.Format(GetString("Title.TradeNotEnough"), Colored(give), ShortCount(give.Count))); return; }
            if (getN > get.Count) { reply(string.Format(GetString("Title.TradePartnerNotEnough"), Colored(get), ShortCount(get.Count))); return; }
            await TradeOfferCore(fc, hostFc, key, selfId, targetId, targetFc, targetName, give, giveN, get, getN, reply).ConfigureAwait(false);
        }
        catch (Exception e) { Logger.Warn($"交換を申し込めない: {e.Message}", Tag); reply(GetString("Title.ServerError")); }
    }

    /// <summary>申し込みの中身 (コマンドと画面で共通)。give・get は自分と相手の持ち物の 1 つ</summary>
    static async Task TradeOfferCore(string fc, string hostFc, string key, byte selfId, byte targetId, string targetFc, string targetName,
        Title give, int giveN, Title get, int getN, Action<string> reply)
    {
        if (!IsValidId(give.Id) || !IsValidId(get.Id)) { reply(GetString("Title.ServerError")); return; }
        var (code, error, _, trade, _) = await PostTrade(fc, hostFc, key, "offer", targetFc, give.Id, get.Id, giveN, getN).ConfigureAwait(false);
        if (code != 200 || trade == null) { reply(TradeError(code, error, 0)); return; }
        RunOnMain(() =>
        {
            Track(fc, hostFc, key, targetId, reply);
            var selfName = NameOf(selfId);
            // TOHL を入れていない人とホストの交換も、相手はゲームの /ti t y で承諾できる (ホストが代わりに送る)
            var offered = string.Format(GetString("Title.TradeOffered"), selfName, WithCount(trade.Get), WithCount(trade.Give));
            bool told = Tell(targetId, offered, TradeNoteOffer, trade.Get, trade.Give);
            reply(string.Format(GetString("Title.TradeSent"), targetName, WithCount(trade.Give), WithCount(trade.Get))
                  + (told ? "" : "\n" + string.Format(GetString("Title.TradeTellPartner"), targetName)));
            if (hostFc == null) TradeUi.OnTrade(trade);
        });
    }

    static async void TradeAcceptAsync(string fc, string hostFc, string key, byte selfId, Dictionary<string, (byte id, string name)> room, bool local, Action<string> reply)
    {
        try
        {
            var (code, error, stage, t, left) = await PostTrade(fc, hostFc, key, "accept").ConfigureAwait(false);
            if (code != 200 || t == null)
            {
                // 成立の時に持ち物が変わっていた (どちらも消えない)。相手にも知らせる
                if (error is "not_owned" or "too_many" && t != null)
                    RunOnMain(() => { Untrack(fc); Tell(PartnerId(room, t), TradeError(code, error, 0), TradeNoteFailed, null, null); if (local) TradeUi.OnTrade(null); });
                reply(TradeError(code, error, left));
                if (local && error == "no_trade") RunOnMain(() => TradeUi.OnTrade(null));
                return;
            }
            var partnerId = PartnerId(room, t);
            var partnerName = PartnerName(room, t);
            RunOnMain(() =>
            {
                var selfName = NameOf(selfId);
                switch (stage)
                {
                    case "both":
                        Track(fc, hostFc, key, partnerId, reply);
                        reply(string.Format(GetString("Title.TradeBoth"), TradeConfirmSeconds, WithCount(t.Give), WithCount(t.Get)));
                        if (!Tell(partnerId, string.Format(GetString("Title.TradeBoth"), TradeConfirmSeconds, WithCount(t.Get), WithCount(t.Give)), TradeNoteBoth, t.Get, t.Give))
                            reply(string.Format(GetString("Title.TradeTellPartner"), partnerName));
                        if (local) TradeUi.OnTrade(t);
                        break;
                    case "confirmed":
                        Track(fc, hostFc, key, partnerId, reply);
                        reply(GetString("Title.TradeConfirmedWait"));
                        Tell(partnerId, string.Format(GetString("Title.TradePartnerConfirmed"), selfName), TradeNotePartnerConfirmed, null, null);
                        if (local) TradeUi.OnTrade(t);
                        break;
                    case "done":
                        Untrack(fc);
                        RefreshSoon();
                        reply(string.Format(GetString("Title.TradeDone"), WithCount(t.Give), WithCount(t.Get)));
                        Tell(partnerId, string.Format(GetString("Title.TradeDone"), WithCount(t.Get), WithCount(t.Give)), TradeNoteDone, t.Get, t.Give);
                        if (local) { TradeUi.OnTrade(null); Fx.PlayTrade(t.Give, t.Get, partnerName); }
                        break;
                    default:
                        // まだ相手の承諾を待っている
                        reply(GetString("Title.TradeWaitPartner"));
                        if (local) TradeUi.OnTrade(t);
                        break;
                }
            });
        }
        catch (Exception e) { Logger.Warn($"交換を承諾できない: {e.Message}", Tag); reply(GetString("Title.ServerError")); }
    }

    static async void TradeCancelAsync(string fc, string hostFc, string key, byte selfId, Dictionary<string, (byte id, string name)> room, bool local, Action<string> reply)
    {
        try
        {
            var (code, error, _, t, _) = await PostTrade(fc, hostFc, key, "cancel").ConfigureAwait(false);
            if (code != 200 || t == null)
            {
                reply(TradeError(code, error, 0));
                if (local && error == "no_trade") RunOnMain(() => TradeUi.OnTrade(null));
                return;
            }
            var partnerId = PartnerId(room, t);
            RunOnMain(() =>
            {
                Untrack(fc);
                reply(GetString("Title.TradeCancelled"));
                Tell(partnerId, string.Format(GetString("Title.TradeCancelledBy"), NameOf(selfId)), TradeNoteCancelled, null, null);
                if (local) TradeUi.OnTrade(null);
            });
        }
        catch (Exception e) { Logger.Warn($"交換を取り消せない: {e.Message}", Tag); reply(GetString("Title.ServerError")); }
    }

    static string TradeError(int code, string error, long leftMs) => error switch
    {
        "busy" => GetString("Title.TradeBusy"),
        "partner_busy" => GetString("Title.TradePartnerBusy"),
        "not_owned" => GetString("Title.TradeNotOwned"),
        "partner_not_owned" => GetString("Title.TradePartnerNotOwned"),
        "not_enough" or "partner_not_enough" => GetString("Title.TradeCountChanged"),
        "bad_count" => GetString("Title.TradeBadCount"),
        "same" => GetString("Title.TradeSame"),
        "too_many" => GetString("Title.TradeTooMany"),
        "no_trade" => GetString("Title.TradeNone"),
        "wait" => string.Format(GetString("Title.TradeWait"), Math.Max(1, (int)Math.Ceiling(leftMs / 1000.0))),
        "host_partner" => GetString("Title.TradeHostPartner"),
        "key_required" => GetString("Title.KeyRequired"),
        "bad_partner" => GetString("Title.TradeBadPartner"),
        _ => GetString(code == 429 ? "Title.TooFast" : "Title.ServerError"),
    };

    static string NameOf(byte id) => Utils.GetPlayerById(id) is { } pc ? ChatPushOut.Escape(pc.GetPlainName() ?? "?") : "?";

    // =====================================================================
    //  交換の画面から使う (メインスレッドで呼ぶ。自分の分だけ)
    // =====================================================================
    static string LocalFc => FriendCodeOf(PlayerControl.LocalPlayer);

    /// <summary>画面の操作の前の確かめ。だめなら言う文 (null なら通す)</summary>
    static string UiGate()
    {
        if (!IsConfigured) return GetString("Title.NoServer");
        if (!GameStates.IsLobby) return GetString("Title.LobbyOnly");
        if (LocalFc.Length == 0) return GetString("Title.NoFriendCode");
        var wait = AntiSpam.Check(LocalFc, "trade", 1.5, 12);
        return wait > 0 ? string.Format(GetString("AntiSpam.Wait"), wait) : null;
    }

    internal static void UiOffer(PlayerControl target, Title give, int giveN, Title get, int getN, Action<string> say)
    {
        var no = UiGate();
        if (no != null) { say(no); return; }
        if (target == null || target.Data == null || target.Data.Disconnected) { say(string.Format(GetString("Title.TradeNoPlayer"), "?")); return; }
        var fc = LocalFc;
        var targetFc = FriendCodeOf(target);
        if (targetFc.Length == 0) { say(GetString("Title.NoFriendCode")); return; }
        var key = RelayKey.Of(fc);
        var selfId = PlayerControl.LocalPlayer.PlayerId;
        var targetName = ChatPushOut.Escape(target.GetPlainName() ?? "?");
        var reply = ChatAndSay(say);
        _ = Run();
        async Task Run()
        {
            try { await TradeOfferCore(fc, null, key, selfId, target.PlayerId, targetFc, targetName, give, giveN, get, getN, reply).ConfigureAwait(false); }
            catch (Exception e) { Logger.Warn($"交換を申し込めない: {e.Message}", Tag); reply(GetString("Title.ServerError")); }
        }
    }

    internal static void UiAccept(Action<string> say)
    {
        var no = UiGate();
        if (no != null) { say(no); return; }
        TradeAcceptAsync(LocalFc, null, RelayKey.Of(LocalFc), PlayerControl.LocalPlayer.PlayerId, RoomByHash(), true, ChatAndSay(say));
    }

    internal static void UiCancel(Action<string> say)
    {
        var no = UiGate();
        if (no != null) { say(no); return; }
        TradeCancelAsync(LocalFc, null, RelayKey.Of(LocalFc), PlayerControl.LocalPlayer.PlayerId, RoomByHash(), true, ChatAndSay(say));
    }

    /// <summary>画面の返事: 画面の下の行に出し、チャットにも控えを残す</summary>
    static Action<string> ChatAndSay(Action<string> say) => msg => RunOnMain(() => { say?.Invoke(msg); HostNote.Post(msg); });

    /// <summary>自分と相手の持ち物を引く (画面から)。done は (自分, 相手) で、引けなければ null</summary>
    internal static void UiFetchInventories(string partnerFc, Action<List<Title>, List<Title>> done)
    {
        var fc = LocalFc;
        _ = Run();
        async Task Run()
        {
            List<Title> my = null, their = null;
            try
            {
                var a = await FetchMine(fc).ConfigureAwait(false);
                var b = await FetchMine(partnerFc).ConfigureAwait(false);
                my = a?.Titles;
                their = b?.Titles;
            }
            catch (Exception e) { Logger.Warn($"二つ名を引けない: {e.Message}", Tag); }
            RunOnMain(() => done(my, their));
        }
    }

    /// <summary>今の交換を引く (画面から・ときどき)</summary>
    internal static void UiFetchTrade(Action<TradeView, bool> done)
    {
        var fc = LocalFc;
        if (!IsConfigured || fc.Length == 0) return;
        _ = Run();
        async Task Run()
        {
            TradeView t = null;
            bool ok = true;
            try { t = await FetchTrade(fc).ConfigureAwait(false); }
            catch { ok = false; }
            RunOnMain(() => done(t, ok));
        }
    }

    // =====================================================================
    //  相手への知らせ (メインスレッド)
    // =====================================================================
    const byte TradeNoteOffer = 1, TradeNoteBoth = 2, TradeNotePartnerConfirmed = 3, TradeNoteDone = 4, TradeNoteCancelled = 5, TradeNoteFailed = 6;

    /// <summary>
    /// 相手に知らせる。text はホストとして送る時の文 (ホストの言葉)。同じ版の TOHL の相手には、その人の言葉で組み立てられるよう中身だけを送る。
    /// give・get は相手から見た物 (相手が渡す・もらう)。知らせられなかったら false
    /// </summary>
    static bool Tell(byte toId, string text, byte kind, Title give, Title get)
    {
        var to = toId == byte.MaxValue ? null : Utils.GetPlayerById(toId);
        if (to == null || to.Data == null || to.Data.Disconnected) return false;
        if (to.AmOwner) { ShowNote(null, kind, give, get, text); return true; }
        // 同じ版の TOHL の相手には電文で (相手の画面の札・演出も動く)。ホストでも、相手が TOHL ならこちら
        if (SendTradeNote(to, kind, give, get)) return true;
        if (AmongUsClient.Instance != null && AmongUsClient.Instance.AmHost)
        {
            Utils.SendMessageAutoSplit(text, true, GetString("Title.Header"), sendTo: toId);
            return true;
        }
        return false;
    }

    /// <summary>同じ版の TOHL を入れた相手にだけ、相手だけ宛ての電文を送る (本編・ほかの版は知らない番号を読めないので送らない)</summary>
    static bool SendTradeNote(PlayerControl to, byte kind, Title give, Title get)
    {
        var client = AmongUsClient.Instance;
        var local = PlayerControl.LocalPlayer;
        if (client == null || local == null) return false;
        if (!Main.playerVersion.TryGetValue(to.PlayerId, out var pv) || !Main.playerVersion.TryGetValue(local.PlayerId, out var me) || !pv.IsEqual(me)) return false;
        var clientId = to.GetClientId();
        if (clientId < 0) return false;
        var w = client.StartRpcImmediately(local.NetId, (byte)CustomRPC.TitleTradeNote, SendOption.Reliable, clientId);
        w.Write(kind);
        w.Write(give?.Name ?? "");
        w.Write(give?.Color ?? "");
        w.Write(get?.Name ?? "");
        w.Write(get?.Color ?? "");
        w.WritePacked(give?.Count ?? 1);
        w.WritePacked(get?.Count ?? 1);
        client.FinishRpcImmediately(w);
        return true;
    }

    static float lastNoteAt = -10f;
    /// <summary>TitleTradeNote を受けた時 (ClientModeVersion から)。自分の言葉で組み立てて、自分の画面にだけ出す</summary>
    internal static void ReceiveTradeNote(PlayerControl from, MessageReader reader)
    {
        try
        {
            if (from == null || from.AmOwner || !GameStates.IsLobby) return;
            // 連打された時に画面を埋めない
            if (Time.realtimeSinceStartup - lastNoteAt < 0.3f) return;
            lastNoteAt = Time.realtimeSinceStartup;
            var kind = reader.ReadByte();
            static Title Read(MessageReader r)
            {
                var name = r.ReadString();
                var color = r.ReadString();
                if (name.Length > 60) name = name[..60];
                return name.Length == 0 ? null : new Title { Name = name, Color = color };
            }
            var give = Read(reader);
            var get = Read(reader);
            if (reader.BytesRemaining > 0)
            {
                int gn = reader.ReadPackedInt32(), tn = reader.ReadPackedInt32();
                if (give != null) give.Count = Math.Clamp(gn, 1, 999_999_999);
                if (get != null) get.Count = Math.Clamp(tn, 1, 999_999_999);
            }
            ShowNote(from, kind, give, get, null);
        }
        catch (Exception e) { Logger.Warn($"交換の知らせを読めない: {e.Message}", Tag); }
    }

    /// <summary>届いた知らせを自分の画面に出す (チャット・交換の画面・演出)。from が null なら自分がホストとして受けた物 (text をそのまま)</summary>
    static void ShowNote(PlayerControl from, byte kind, Title give, Title get, string text)
    {
        var fromName = from != null ? ChatPushOut.Escape(from.GetPlainName() ?? "?") : "?";
        text ??= kind switch
        {
            TradeNoteOffer => string.Format(GetString("Title.TradeOffered"), fromName, WithCount(give), WithCount(get)),
            TradeNoteBoth => string.Format(GetString("Title.TradeBoth"), TradeConfirmSeconds, WithCount(give), WithCount(get)),
            TradeNotePartnerConfirmed => string.Format(GetString("Title.TradePartnerConfirmed"), fromName),
            TradeNoteDone => string.Format(GetString("Title.TradeDone"), WithCount(give), WithCount(get)),
            TradeNoteCancelled => string.Format(GetString("Title.TradeCancelledBy"), fromName),
            TradeNoteFailed => GetString("Title.TradeNotOwned"),
            _ => null,
        };
        if (text == null) return;
        if (kind is TradeNoteDone or TradeNoteCancelled or TradeNoteFailed)
        {
            Untrack(LocalFc);
            if (kind == TradeNoteDone) RefreshSoon();
        }
        HostNote.PostSystem(GetString("Title.Header"), text);
        if (kind == TradeNoteDone && give != null && get != null) Fx.PlayTrade(give, get, from != null ? fromName : null);
        // 画面と札は鯖から引き直して合わせる (申し込みの札もここから出る)
        TradeUi.Poke();
    }

    // =====================================================================
    //  この PC から送った交換の見張り (Tick から呼ぶ)
    // =====================================================================
    static void Track(string fc, string hostFc, string key, byte partnerId, Action<string> reply)
        => localTrades[fc] = new LocalTrade { Fc = fc, HostFc = hostFc, Key = key, PartnerId = partnerId, At = Time.realtimeSinceStartup, Reply = reply };
    static void Untrack(string fc) { if (!string.IsNullOrEmpty(fc)) localTrades.Remove(fc); }

    static void TradeTick()
    {
        if (localTrades.Count == 0) return;
        bool lobby = GameStates.IsLobby;
        foreach (var t in localTrades.Values.ToList())
        {
            // 鯖の申し込みは 2 分で消えるので、こちらも忘れる
            if (Time.realtimeSinceStartup - t.At > TradeTimeoutSeconds + 5f) { localTrades.Remove(t.Fc); continue; }
            string why = null;
            if (!lobby) why = "Title.TradeCancelledGame";
            else if (t.PartnerId != byte.MaxValue && Utils.GetPlayerById(t.PartnerId) == null) why = "Title.TradeCancelledLeft";
            if (why == null) continue;
            localTrades.Remove(t.Fc);
            CancelQuietly(t, GetString(why));
        }
    }

    static async void CancelQuietly(LocalTrade t, string message)
    {
        try
        {
            var (code, _, _, _, _) = await PostTrade(t.Fc, t.HostFc, t.Key, "cancel").ConfigureAwait(false);
            if (code == 200) t.Reply?.Invoke(message);
            if (t.HostFc == null) RunOnMain(() => TradeUi.OnTrade(null));
        }
        catch (Exception e) { Logger.Warn($"交換を取り消せない: {e.Message}", Tag); }
    }
}
