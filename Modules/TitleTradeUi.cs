using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using TMPro;
using UnityEngine;
using static TownOfHostL.Translator;
using Object = UnityEngine.Object;

namespace TownOfHostL.Modules;

/// <summary>
/// 二つ名の交換の画面 (TOHL を入れた人・ロビーだけ)。チャットの /ti t と同じ流れを押すだけで行う:
/// 相手を選ぶ → 自分の二つ名と相手の二つ名を一覧から選ぶ (数も) → 申し込む →
/// (相手の画面に申し込みの札が出て、中身を見て承諾・断る) → 両方が承諾して 3 秒後に 2 人とも確定 → 成立 (演出)。
/// 開き方: ロビーの左下の「二つ名の交換」の紙片・/ti t (コマンドだけ)・届いた申し込みの札。Esc か「閉じる」で閉じる。
/// 見た目は <see cref="TitleSystem.Print"/> (2 色刷りのポスター)。
/// </summary>
public static partial class TitleSystem
{
    internal static class TradeUi
    {
        enum Page { Partners, Compose, Trade }

        const int RowsPerPage = 6;
        const float ColW = 4.9f, RowH = 0.4f, ColX = 2.65f;

        static GameObject root;            // 画面 (開いている間だけ)
        static Transform content;
        static readonly List<int> slots = new();
        static Page page;
        static bool open;

        // 相手と持ち物
        static byte partnerId = byte.MaxValue;
        static string partnerFc = "", partnerName = "";
        static List<Title> mine, theirs;
        static bool loading;
        static int selMine = -1, selTheirs = -1, nMine = 1, nTheirs = 1, pageMine, pageTheirs;

        // 今の交換
        static TradeView trade;
        static float confirmAt, expiresAt;
        static string status = "";
        static bool busy;   // 鯖へ送っている間 (ボタンを押せない)
        static TextMeshPro countdownText, expiresText;

        // 見張り
        static float nextPoll;
        static string dismissedId = "";

        // 届いた申し込みの札 (画面を閉じている時)
        static GameObject slip;
        static string slipId = "";
        static readonly List<int> slipSlots = new();

        // ロビーの左下の紙片
        static GameObject tab;
        static readonly List<int> tabSlots = new();

        /// <summary>開いている画面 (無ければ null)。開いている間は、ほかのボタンを押させない</summary>
        internal static Transform OpenRoot => open && root ? root.transform : null;

        static string LocalFcOrEmpty => PlayerControl.LocalPlayer ? FriendCodeOf(PlayerControl.LocalPlayer) : "";
        static bool Usable => IsConfigured && GameStates.IsLobby && PlayerControl.LocalPlayer && HudManager.Instance && LocalFcOrEmpty.Length > 0;

        // =================================================================
        //  開く・閉じる
        // =================================================================
        public static bool Open()
        {
            if (!Usable) return false;
            open = true;
            page = trade != null ? Page.Trade : Page.Partners;
            status = "";
            HideSlip();
            Rebuild();
            Poke();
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

        /// <summary>鯖の申し込みをすぐに見直す (知らせが届いた時)</summary>
        public static void Poke() => nextPoll = 0f;

        /// <summary>自分の操作の結果 (null = 交換が終わった)</summary>
        public static void OnTrade(TradeView t)
        {
            busy = false;
            SetTrade(t);
            if (t == null && open && page == Page.Trade) { page = Page.Partners; mine = theirs = null; }
            if (t != null && open) page = Page.Trade;
            if (open) Rebuild();
        }

        static void SetTrade(TradeView t)
        {
            trade = t;
            if (t == null) return;
            confirmAt = Time.unscaledTime + t.WaitMs / 1000f;
            expiresAt = Time.unscaledTime + t.ExpiresMs / 1000f;
        }

        // =================================================================
        //  毎フレーム (HudManager.Update から)
        // =================================================================
        internal static void Update()
        {
            if (!Usable)
            {
                if (open) Close();
                HideSlip();
                HideTab();
                if (trade != null) trade = null;
                return;
            }
            UpdateTab();
            if (open && (Input.GetKeyDown(KeyCode.Escape) || !root)) { Close(); return; }

            // 鯖の申し込みを見に行く (画面を開いていれば 1.2 秒・閉じていれば 8 秒ごと)
            if (Time.unscaledTime >= nextPoll)
            {
                nextPoll = Time.unscaledTime + (open || trade != null ? 1.2f : 8f);
                UiFetchTrade(OnPolled);
            }
            if (open && page == Page.Trade && trade != null)
            {
                if (countdownText)
                {
                    float left = confirmAt - Time.unscaledTime;
                    countdownText.text = left > 0f ? Mathf.CeilToInt(left).ToString() : "";
                    if (left <= 0f && countdownText.gameObject.activeSelf && trade.Stage == "accepted" && !trade.Confirmed)
                    {
                        countdownText.gameObject.SetActive(false);
                        status = "";  // 「3 秒後に」の返事はもう要らない (様子の行が言う)
                        Rebuild();   // 確定のボタンを押せるように
                    }
                }
                if (expiresText)
                {
                    int s = Mathf.Max(0, Mathf.CeilToInt(expiresAt - Time.unscaledTime));
                    expiresText.text = string.Format(GetString("Title.UiExpires"), $"{s / 60}:{s % 60:00}");
                }
            }
        }

        static void OnPolled(TradeView t, bool ok)
        {
            if (!ok || !Usable) return;
            var before = trade;
            bool changed = (before == null) != (t == null) || (t != null && (before.Id != t.Id || before.Stage != t.Stage || before.Confirmed != t.Confirmed
                || before.PartnerConfirmed != t.PartnerConfirmed || before.Accepted != t.Accepted));
            SetTrade(t);
            if (t != null && t.Incoming && !open && t.Id != dismissedId) ShowSlip(t);
            if (t == null || !t.Incoming) HideSlip();
            if (!changed || !open) return;
            if (t != null) page = Page.Trade;
            else if (page == Page.Trade)
            {
                // 相手が断った・成立した (知らせはチャットにも出る)
                page = Page.Partners;
                mine = theirs = null;
                status = GetString("Title.UiEnded");
            }
            Rebuild();
        }

        // =================================================================
        //  作り直し
        // =================================================================
        static void Clear()
        {
            if (slots.Count > 0) SettingsUI.UiActions.Release(slots);
            countdownText = expiresText = null;
            if (!content) return;
            ForgetHover(content);
            for (int i = content.childCount - 1; i >= 0; i--)
            {
                var c = content.GetChild(i).gameObject;
                c.transform.SetParent(null, false);
                Object.Destroy(c);
            }
        }

        static void ForgetHover(Transform under)
        {
            if (!PassiveButtonManager.InstanceExists) return;
            var pm = PassiveButtonManager.Instance;
            if (pm.currentOver && pm.currentOver.transform.IsChildOf(under)) pm.currentOver = null;
        }

        static void Rebuild()
        {
            if (!open) return;
            if (!root)
            {
                var hud = HudManager.Instance;
                root = Print.Node("TohlTitleTradeUi", hud.transform);
                root.transform.localPosition = new Vector3(0f, 0f, -60f);
                root.AddComponent<UnityEngine.Rendering.SortingGroup>().sortingOrder = 560;
                // 黒い地 (後ろの物を押させない)
                Print.Rect(root.transform, Vector2.zero, new Vector2(30f, 20f), Print.WithA(Color.black, 0.97f), 0, 0f, "Back");
                content = Print.Node("Content", root.transform).transform;
                content.localPosition = new Vector3(0f, 0f, -1f);
            }
            Clear();
            Hit(content, Vector2.zero, new Vector2(30f, 20f), null, 0.5f);
            Header();
            switch (page)
            {
                case Page.Partners: BuildPartners(); break;
                case Page.Compose: BuildCompose(); break;
                case Page.Trade: BuildTrade(); break;
            }
            // 下の行: 返事 (交換の途中はボタンの左に BuildTrade が出す)
            if (status.Length > 0 && page != Page.Trade)
                Print.Text(content, status, new Vector2(-5.0f, -2.72f), 1.7f, Print.Paper, 30, TextAlignmentOptions.Left, 6.4f, 0.45f);
        }

        static void Header()
        {
            // 朱の版に、紙の色で題を刷る (青の 2 版目を少しずらす)
            var b = Print.Block(content, new Vector2(-2.55f, 2.42f), new Vector2(5.6f, 0.95f), Print.Shu, 2, -1.2f);
            Print.Text(b.transform, GetString("Title.UiTitle"), new Vector2(-2.5f + 0.07f, -0.06f), 5.2f, Print.Ai, 3, TextAlignmentOptions.Left, 5f, 0.9f, true);
            Print.Text(b.transform, GetString("Title.UiTitle"), new Vector2(-2.5f, 0f), 5.2f, Print.Paper, 4, TextAlignmentOptions.Left, 5f, 0.9f, true);
            Print.Mark(content, new Vector2(0.32f, 2.84f), Print.WithA(Print.Paper, 0.7f), 5);
            Print.Text(content, GetString("Title.UiSub"), new Vector2(0.62f, 2.42f), 1.6f, Print.Dim, 5, TextAlignmentOptions.Left, 3.6f, 0.4f);
            Button(new Vector2(4.55f, 2.45f), new Vector2(1.3f, 0.5f), GetString("Title.UiClose"), false, Close);
        }

        // ---- 相手を選ぶ ----
        static void BuildPartners()
        {
            Print.Text(content, GetString("Title.UiPickPartner"), new Vector2(-5.0f, 1.55f), 2.4f, Print.Paper, 10, TextAlignmentOptions.Left, 9f, 0.5f, true);
            var people = Main.AllPlayerControls
                .Where(pc => pc && !pc.AmOwner && pc.Data != null && !pc.Data.Disconnected && FriendCodeOf(pc).Length > 0)
                .OrderBy(pc => pc.PlayerId).Take(15).ToList();
            if (people.Count == 0)
            {
                Print.Text(content, GetString("Title.UiNoPartner"), new Vector2(-5.0f, 0.9f), 2f, Print.Dim, 10, TextAlignmentOptions.Left, 9f, 0.5f);
                return;
            }
            for (int i = 0; i < people.Count; i++)
            {
                var pc = people[i];
                int col = i % 3, row = i / 3;
                var center = new Vector2(-3.35f + col * 3.35f, 0.9f - row * 0.72f);
                var color = Palette.PlayerColors.Length > pc.Data.DefaultOutfit.ColorId && pc.Data.DefaultOutfit.ColorId >= 0
                    ? (Color)Palette.PlayerColors[pc.Data.DefaultOutfit.ColorId] : Print.Paper;
                var name = ChatPushOut.Escape(pc.GetPlainName() ?? "?");
                var id = pc.PlayerId;
                var hex = TownOfHostL.Platform.HtmlColor.ToRgb(color);
                Button(center, new Vector2(3.15f, 0.58f), $"<color=#{hex}>■</color> {name}", false, () => PickPartner(id), TextAlignmentOptions.Left);
            }
        }

        static void PickPartner(byte id)
        {
            var pc = Utils.GetPlayerById(id);
            if (!pc || pc.Data == null || pc.Data.Disconnected) { status = string.Format(GetString("Title.TradeNoPlayer"), "?"); Rebuild(); return; }
            partnerId = id;
            partnerFc = FriendCodeOf(pc);
            partnerName = ChatPushOut.Escape(pc.GetPlainName() ?? "?");
            mine = theirs = null;
            selMine = selTheirs = -1;
            nMine = nTheirs = 1;
            pageMine = pageTheirs = 0;
            loading = true;
            status = "";
            page = Page.Compose;
            Rebuild();
            var fcAt = partnerFc;
            UiFetchInventories(partnerFc, (a, b) =>
            {
                if (fcAt != partnerFc) return;
                loading = false;
                mine = a;
                theirs = b;
                if (a == null || b == null) status = GetString("Title.ServerError");
                if (open && page == Page.Compose) Rebuild();
            });
        }

        // ---- 選ぶ ----
        static void BuildCompose()
        {
            Print.Text(content, string.Format(GetString("Title.UiWith"), partnerName), new Vector2(-5.0f, 1.72f), 2.2f, Print.Paper, 10, TextAlignmentOptions.Left, 9f, 0.5f, true);
            Button(new Vector2(4.55f, 1.75f), new Vector2(1.3f, 0.46f), GetString("Title.UiBack"), false, () => { page = Page.Partners; status = ""; Rebuild(); });
            if (loading)
            {
                Print.Text(content, GetString("Title.UiLoading"), new Vector2(0f, 0.3f), 2.2f, Print.Dim, 10, TextAlignmentOptions.Center, 8f, 0.5f);
                return;
            }
            Column(-ColX, Print.Ai, GetString("Title.UiYouGive"), mine, selMine, nMine, pageMine,
                i => { selMine = i; nMine = 1; Rebuild(); }, n => { nMine = n; Rebuild(); }, p => { pageMine = p; Rebuild(); });
            Column(ColX, Print.Shu, string.Format(GetString("Title.UiTheyGive"), partnerName), theirs, selTheirs, nTheirs, pageTheirs,
                i => { selTheirs = i; nTheirs = 1; Rebuild(); }, n => { nTheirs = n; Rebuild(); }, p => { pageTheirs = p; Rebuild(); });

            bool ready = mine != null && theirs != null && selMine >= 0 && selTheirs >= 0 && selMine < mine.Count && selTheirs < theirs.Count && !busy;
            Button(new Vector2(4.05f, -2.72f), new Vector2(2.3f, 0.5f), GetString("Title.UiOffer"), true, ready ? Offer : null);
        }

        static void Column(float x, Color ink, string head, List<Title> list, int sel, int count, int pageNo,
            Action<int> pick, Action<int> setCount, Action<int> setPage)
        {
            // 見出しの版
            var hb = Print.Block(content, new Vector2(x, 1.12f), new Vector2(ColW, 0.55f), ink, 6, x < 0 ? -0.8f : 0.8f);
            int pages = list == null || list.Count == 0 ? 1 : (list.Count + RowsPerPage - 1) / RowsPerPage;
            var ht = Print.Text(hb.transform, head, new Vector2(-ColW / 2f + 0.2f, 0f), 2.3f, Print.TextOn(ink), 7, TextAlignmentOptions.Left, ColW - (pages > 1 ? 2.1f : 0.4f), 0.5f, true);
            Print.Fit(ht, 1.4f, 2.3f);
            if (list == null) return;
            if (list.Count == 0)
            {
                Print.Text(content, GetString("Title.UiNone"), new Vector2(x - ColW / 2f + 0.15f, 0.55f), 1.9f, Print.Dim, 10, TextAlignmentOptions.Left, ColW, 0.45f);
                return;
            }
            pageNo = Mathf.Clamp(pageNo, 0, pages - 1);
            // 頁 (見出しの版の右に)
            if (pages > 1)
            {
                float px = x + ColW / 2f - 0.95f;
                Button(new Vector2(px - 0.62f, 1.12f), new Vector2(0.42f, 0.4f), "◀", false, pageNo > 0 ? () => setPage(pageNo - 1) : null);
                Print.Text(content, $"{pageNo + 1}/{pages}", new Vector2(px, 1.12f), 1.6f, Print.TextOn(ink), 10, TextAlignmentOptions.Center, 0.8f, 0.4f, true);
                Button(new Vector2(px + 0.62f, 1.12f), new Vector2(0.42f, 0.4f), "▶", false, pageNo < pages - 1 ? () => setPage(pageNo + 1) : null);
            }
            for (int r = 0; r < RowsPerPage; r++)
            {
                int i = pageNo * RowsPerPage + r;
                if (i >= list.Count) break;
                var t = list[i];
                float y = 0.62f - r * RowH;
                bool on = i == sel;
                if (on) Print.Block(content, new Vector2(x, y), new Vector2(ColW, RowH - 0.02f), ink, 8, x < 0 ? 0.5f : -0.5f);
                else Print.Rect(content, new Vector2(x, y - RowH / 2f + 0.01f), new Vector2(ColW - 0.1f, 0.012f), Print.WithA(Print.Paper, 0.18f), 8);
                // 選んだ行は版の上に紙の色で (二つ名の色は頭の四角に)・ほかは二つ名の色のまま
                var label = on ? $"{Print.Swatch(t)} {Print.Plain(t)}" : Colored(t);
                var tx = Print.Text(content, label, new Vector2(x - ColW / 2f + 0.15f, y), 1.9f, on ? Print.TextOn(ink) : Color.white, 9, TextAlignmentOptions.Left, ColW - 1.2f, RowH);
                Print.Fit(tx, 1.2f, 1.9f);
                if (t.Count > 1)
                    Print.Text(content, "×" + ShortCount(t.Count), new Vector2(x + ColW / 2f - 0.12f, y), 1.8f, on ? Print.TextOn(ink) : Print.Ki, 9, TextAlignmentOptions.Right, 1.1f, RowH, true);
                int k = i;
                Hit(content, new Vector2(x, y), new Vector2(ColW, RowH), () => pick(k), -0.3f);
            }
            float by = 0.62f - RowsPerPage * RowH + 0.05f;
            // 数 (選んだ物を 2 個以上持っている時だけ)
            if (sel >= 0 && sel < list.Count)
            {
                int max = list[sel].Count;
                float cy = by - 0.3f;
                Print.Text(content, GetString("Title.UiCount"), new Vector2(x - ColW / 2f + 0.1f, cy), 1.8f, Print.Paper, 10, TextAlignmentOptions.Left, 1.4f, 0.45f, true);
                if (max > 1)
                {
                    Button(new Vector2(x - 0.95f, cy), new Vector2(0.5f, 0.44f), "−", false, count > 1 ? () => setCount(count - 1) : null);
                    Print.Text(content, ShortCount(count), new Vector2(x - 0.2f, cy), 2.2f, Print.Paper, 10, TextAlignmentOptions.Center, 0.9f, 0.45f, true);
                    Button(new Vector2(x + 0.55f, cy), new Vector2(0.5f, 0.44f), "+", false, count < max ? () => setCount(count + 1) : null);
                    Button(new Vector2(x + 1.65f, cy), new Vector2(1.2f, 0.44f), string.Format(GetString("Title.UiAll"), ShortCount(max)), false, count < max ? () => setCount(max) : null);
                }
                else Print.Text(content, "1", new Vector2(x - 0.2f, cy), 2.2f, Print.Paper, 10, TextAlignmentOptions.Center, 0.9f, 0.45f, true);
            }
        }

        static void Offer()
        {
            if (busy || mine == null || theirs == null || selMine < 0 || selTheirs < 0) return;
            var pc = Utils.GetPlayerById(partnerId);
            busy = true;
            status = GetString("Title.UiSending");
            Rebuild();
            UiOffer(pc, mine[selMine], nMine, theirs[selTheirs], nTheirs, Say);
        }

        static void Say(string msg)
        {
            busy = false;
            // 返事の最初の行だけを下の行に (全部はチャットに出る)
            status = (msg ?? "").Split('\n')[0];
            if (open) Rebuild();
        }

        // ---- 交換の途中 ----
        static void BuildTrade()
        {
            var t = trade;
            if (t == null) { page = Page.Partners; BuildPartners(); return; }
            var room = RoomByHash();
            var pname = PartnerName(room, t);
            string head = t.Incoming ? string.Format(GetString("Title.UiIncoming"), pname) : string.Format(GetString("Title.UiWith"), pname);
            Print.Text(content, head, new Vector2(-5.0f, 1.72f), 2.4f, Print.Paper, 10, TextAlignmentOptions.Left, 9.5f, 0.5f, true);

            // 自分が渡す (青) ⇄ もらう (朱)
            BigSlip(new Vector2(-2.75f, 0.55f), Print.Ai, GetString("Title.UiGive"), t.Give, -1.6f);
            BigSlip(new Vector2(2.75f, 0.55f), Print.Shu, GetString("Title.UiGet"), t.Get, 1.4f);
            Print.Text(content, "⇄", new Vector2(0f, 0.55f), 5f, Print.Paper, 12, TextAlignmentOptions.Center, 1f, 1f, true);

            // 進み具合: 承諾 (2 人) → 確定 (2 人)
            float sy = -0.85f;
            Step(new Vector2(-3.6f, sy), GetString("Title.UiStepYouAccept"), t.Accepted);
            Step(new Vector2(-1.2f, sy), GetString("Title.UiStepTheyAccept"), t.PartnerAccepted);
            Step(new Vector2(1.2f, sy), GetString("Title.UiStepYouConfirm"), t.Confirmed);
            Step(new Vector2(3.6f, sy), GetString("Title.UiStepTheyConfirm"), t.PartnerConfirmed);

            string state = GetString(TradeStateKey(t).Replace("Title.TradeState", "Title.UiState"));
            Print.Text(content, state, new Vector2(-5.0f, -1.55f), 2.0f, Print.Paper, 10, TextAlignmentOptions.Left, 7.5f, 0.5f);
            expiresText = Print.Text(content, "", new Vector2(5.0f, -1.55f), 1.6f, Print.Dim, 10, TextAlignmentOptions.Right, 3f, 0.45f);

            // 3 秒待ちの数 (大きく刷る)
            bool waiting = t.Stage == "accepted" && !t.Confirmed && confirmAt > Time.unscaledTime;
            countdownText = Print.Text(content, "", new Vector2(0f, -2.15f), 7f, Print.Ki, 20, TextAlignmentOptions.Center, 1.5f, 1.2f, true);
            countdownText.gameObject.SetActive(waiting);

            // 返事はボタンの左に 2 行まで (待ちの数を刷っている間は出さない)
            if (status.Length > 0 && !waiting)
            {
                var st = Print.Text(content, status, new Vector2(-5.0f, -2.62f), 1.6f, Print.Paper, 30, TextAlignmentOptions.Left, 5.2f, 0.62f);
                st.enableWordWrapping = true;
                Print.Fit(st, 1.1f, 1.6f);
            }

            // ボタン
            string yes = null;
            if (t.Incoming) yes = GetString("Title.UiAccept");
            else if (t.Stage == "accepted" && !t.Confirmed) yes = GetString("Title.UiConfirm");
            if (yes != null)
                Button(new Vector2(4.05f, -2.62f), new Vector2(2.3f, 0.62f), yes, true, !busy && !waiting ? Accept : null);
            Button(new Vector2(1.55f, -2.62f), new Vector2(2.1f, 0.62f), GetString(t.Incoming ? "Title.UiDecline" : "Title.UiCancel"), false, !busy ? Cancel : null);
        }

        static void BigSlip(Vector2 c, Color ink, string label, Title t, float tilt)
        {
            const float W = 4.6f, H = 1.7f;
            var b = Print.Block(content, c, new Vector2(W, H), ink, 8, tilt);
            var on = Print.TextOn(ink);
            Print.Text(b.transform, label, new Vector2(-W / 2f + 0.25f, 0.55f), 1.7f, on, 9, TextAlignmentOptions.Left, W - 0.5f, 0.4f, true);
            var n = Print.Text(b.transform, $"{Print.Swatch(t)} {Print.Plain(t)}", new Vector2(-W / 2f + 0.25f, -0.05f), 3.6f, on, 9, TextAlignmentOptions.Left, W - 0.5f, 0.8f, true);
            Print.Fit(n, 1.6f, 3.6f);
            Print.Text(b.transform, "×" + ShortCount(t?.Count ?? 1), new Vector2(W / 2f - 0.25f, -0.6f), 2.2f, on, 9, TextAlignmentOptions.Right, 2f, 0.45f, true);
        }

        static void Step(Vector2 c, string label, bool done)
        {
            // 済んだ所は紙の版に墨で・まだの所は罫だけ
            if (done) Print.Block(content, c, new Vector2(2.2f, 0.46f), Print.Paper, 8, 0.6f);
            else Print.Rect(content, new Vector2(c.x, c.y - 0.22f), new Vector2(2.1f, 0.02f), Print.WithA(Print.Paper, 0.35f), 8);
            Print.Text(content, label, c, 1.6f, done ? Print.Sumi : Print.Dim, 9, TextAlignmentOptions.Center, 2.1f, 0.42f, done);
        }

        static void Accept()
        {
            if (busy) return;
            busy = true;
            status = GetString("Title.UiSending");
            Rebuild();
            UiAccept(Say);
        }

        static void Cancel()
        {
            if (busy) return;
            busy = true;
            status = GetString("Title.UiSending");
            Rebuild();
            UiCancel(Say);
        }

        // =================================================================
        //  部品 (押せる所・刷ったボタン)
        // =================================================================
        static void Hit(Transform parent, Vector2 c, Vector2 size, Action click, float z, Action<bool> hover = null, List<int> owner = null)
        {
            var ctx = new SettingsUI.BuildCtx(owner ?? slots, parent.gameObject.layer);
            var h = new SettingsUI.HitArea(size, click)
            {
                OnHover = hover != null ? () => hover(true) : null,
                OnUnhover = hover != null ? () => hover(false) : null,
            };
            h.Build(parent, ctx, size.x, out _).transform.localPosition = new Vector3(c.x, c.y, z);
        }

        /// <summary>
        /// 刷ったボタン。主のボタンは朱の版に紙の字・ほかは紙の版に墨の字。押せない時は薄い罫だけ。
        /// 当てると版がずれて、下から 2 版目 (青) がのぞく
        /// </summary>
        static void Button(Vector2 c, Vector2 size, string label, bool primary, Action click, TextAlignmentOptions align = TextAlignmentOptions.Center, Transform parent = null, List<int> owner = null)
        {
            parent ??= content;
            var go = Print.Node("Button", parent).transform;
            go.localPosition = new Vector3(c.x, c.y, -0.1f);
            bool enabled = click != null;
            var ink = primary ? Print.Shu : Print.Paper;
            var under = Print.Block(go, new Vector2(0.06f, -0.05f), size, Print.Ai, 14);
            under.gameObject.SetActive(false);
            var plate = Print.Block(go, Vector2.zero, size, enabled ? ink : Print.WithA(Print.Paper, 0.12f), 15);
            var textColor = enabled ? Print.TextOn(ink) : Print.Dim;
            float tx = align == TextAlignmentOptions.Left ? -size.x / 2f + 0.18f : 0f;
            var tmp = Print.Text(go, label, new Vector2(tx, 0f), Mathf.Min(2.3f, size.y * 3.6f), textColor, 16, align, size.x - 0.3f, size.y, primary);
            Print.Fit(tmp, 1.1f, Mathf.Min(2.3f, size.y * 3.6f));
            if (!enabled) return;
            Hit(go, Vector2.zero, size, click, -0.2f, on =>
            {
                if (!plate) return;
                under.gameObject.SetActive(on);
                plate.transform.localPosition = on ? new Vector3(-0.04f, 0.04f, 0f) : Vector3.zero;
                tmp.transform.localPosition = new Vector3(tx + (on ? -0.04f : 0f), on ? 0.04f : 0f, -0.01f);
            }, owner);
        }

        // =================================================================
        //  届いた申し込みの札 (画面を閉じている時・上の真ん中)
        // =================================================================
        static void ShowSlip(TradeView t)
        {
            if (slip && slipId == t.Id) return;
            HideSlip();
            var hud = HudManager.Instance;
            if (!hud) return;
            slipId = t.Id;
            slip = Print.Node("TohlTitleTradeSlip", hud.transform);
            var s = slip.transform;
            s.localPosition = new Vector3(0f, 2.2f, -55f);
            slip.AddComponent<UnityEngine.Rendering.SortingGroup>().sortingOrder = 540;
            var pname = PartnerName(RoomByHash(), t);
            var b = Print.Block(s, Vector2.zero, new Vector2(5.4f, 0.95f), Print.Shu, 1, -1.5f);
            var head = Print.Text(b.transform, string.Format(GetString("Title.UiSlip"), pname), new Vector2(-2.5f, 0.17f), 2.2f, Print.Paper, 3, TextAlignmentOptions.Left, 4.2f, 0.45f, true);
            Print.Fit(head, 1.2f, 2.2f);
            var what = Print.Text(b.transform, $"{WithCountPlain(t.Get)}  ⇄  {WithCountPlain(t.Give)}", new Vector2(-2.5f, -0.2f), 1.7f, Print.Paper, 3, TextAlignmentOptions.Left, 4.2f, 0.4f);
            Print.Fit(what, 1f, 1.7f);
            Print.Mark(s, new Vector2(2.7f, 0.48f), Print.WithA(Print.Paper, 0.7f), 4);
            Hit(s, new Vector2(-0.35f, 0f), new Vector2(4.7f, 0.95f), () => { HideSlip(); Open(); }, -0.3f, null, slipSlots);
            Button(new Vector2(2.3f, -0.05f), new Vector2(0.55f, 0.42f), "×", false, () => { dismissedId = slipId; HideSlip(); }, TextAlignmentOptions.Center, s, slipSlots);
        }

        static string WithCountPlain(Title t) => t == null ? "?" : $"{Print.Swatch(t)}{Print.Plain(t)}{(t.Count > 1 ? " ×" + ShortCount(t.Count) : "")}";

        static void HideSlip()
        {
            if (!slip) { slip = null; return; }
            ForgetHover(slip.transform);
            if (slipSlots.Count > 0) SettingsUI.UiActions.Release(slipSlots);
            Object.Destroy(slip);
            slip = null;
            slipId = "";
        }

        // =================================================================
        //  ロビーの左下の紙片 (押すと開く)
        // =================================================================
        static float placedAspect;
        static void UpdateTab()
        {
            var hud = HudManager.Instance;
            var cam = Camera.main;
            if (!hud || !cam) { HideTab(); return; }
            bool want = !open && !Fx.Playing && !(hud.Chat && hud.Chat.IsOpenOrOpening);
            if (!want) { if (tab && tab.activeSelf) tab.SetActive(false); return; }
            float aspect = (float)Screen.width / Mathf.Max(1, Screen.height);
            if (!tab)
            {
                tab = Print.Node("TohlTitleTradeTab", hud.transform);
                tab.AddComponent<UnityEngine.Rendering.SortingGroup>().sortingOrder = 300;
                Button(Vector2.zero, new Vector2(2.0f, 0.42f), GetString("Title.UiTab"), false, () => Open(), TextAlignmentOptions.Center, tab.transform, tabSlots);
                placedAspect = 0f;
            }
            if (!tab.activeSelf) tab.SetActive(true);
            float lift = TimerBarLift(hud);
            if (!Mathf.Approximately(placedAspect, aspect) || !Mathf.Approximately(placedLift, lift))
            {
                placedAspect = aspect;
                placedLift = lift;
                float half = cam.orthographicSize;
                // 左下のホストの操作盤のボタン (≡) の右。部屋が消えるまでの帯が出ている間は、帯に重ならない高さへ上げる
                tab.transform.localPosition = new Vector3(-half * aspect + 1.55f, -half + 0.32f + lift, -20f);
            }
        }

        static float placedLift, liftCheckAt, liftNow;
        /// <summary>
        /// 本編の「あと〇秒で部屋が消えます」の帯 (HudManager.LobbyTimerExtensionUI の下の物) が出ていれば、札を上げる量。
        /// 帯の上の端より少し上に札が来るようにする。0.5 秒ごとに見る
        /// </summary>
        static float TimerBarLift(HudManager hud)
        {
            if (Time.realtimeSinceStartup < liftCheckAt) return liftNow;
            liftCheckAt = Time.realtimeSinceStartup + 0.5f;
            liftNow = 0f;
            var ui = hud.LobbyTimerExtensionUI;
            if (!ui || !ui.gameObject.activeInHierarchy) return liftNow;
            float top = float.MinValue;
            foreach (var r in ui.GetComponentsInChildren<Renderer>(false))
            {
                if (!r || !r.enabled || !r.gameObject.activeInHierarchy) continue;
                top = Mathf.Max(top, hud.transform.InverseTransformPoint(r.bounds.max).y);
            }
            if (top == float.MinValue) return liftNow;
            var cam = Camera.main;
            float bottom = cam ? -cam.orthographicSize + 0.32f : 0f;
            // 札の下の端 (高さ 0.42 の半分) が帯の上の端より 0.12 上
            liftNow = Mathf.Max(0f, top + 0.12f + 0.21f - bottom);
            return liftNow;
        }

        static void HideTab()
        {
            if (!tab) { tab = null; return; }
            ForgetHover(tab.transform);
            if (tabSlots.Count > 0) SettingsUI.UiActions.Release(tabSlots);
            Object.Destroy(tab);
            tab = null;
        }
    }

    /// <summary>
    /// 交換の画面を開いている間は、画面の外のボタン (ロビーの設定・チャット・地図など) に当たらないようにする。
    /// ボタンの一覧から画面の外の物をその間だけ抜いて、判定の後に戻す
    /// </summary>
    [HarmonyPatch(typeof(PassiveButtonManager), nameof(PassiveButtonManager.Update))]
    [TownOfHostL.Core.Modes.PatchBundle(TownOfHostL.Core.Modes.PatchBundles.Core)]
    static class TradeUiBlockPatch
    {
        static readonly List<PassiveUiElement> taken = new();
        static readonly List<int> takenAt = new();

        public static void Prefix(PassiveButtonManager __instance)
        {
            taken.Clear();
            takenAt.Clear();
            var ui = TradeUi.OpenRoot;
            if (!ui) return;
            var list = __instance.Buttons;
            for (int i = list.Count - 1; i >= 0; i--)
            {
                var b = list[i];
                if (b && b.transform.IsChildOf(ui)) continue;
                taken.Add(b);
                takenAt.Add(i);
                list.RemoveAt(i);
            }
            if (__instance.currentOver && !__instance.currentOver.transform.IsChildOf(ui)) __instance.HandleMouseOut();
        }

        // 例外の時も必ず戻す (元の並びのまま)
        public static void Finalizer(PassiveButtonManager __instance)
        {
            if (taken.Count == 0) return;
            var list = __instance.Buttons;
            for (int k = taken.Count - 1; k >= 0; k--)
                list.Insert(Math.Min(takenAt[k], list.Count), taken[k]);
            taken.Clear();
            takenAt.Clear();
        }
    }

    [HarmonyPatch(typeof(KeyboardJoystick), nameof(KeyboardJoystick.Update))]
    [TownOfHostL.Core.Modes.PatchBundle(TownOfHostL.Core.Modes.PatchBundles.Core)]
    static class TradeUiMovePatch
    {
        // 交換の画面を開いている間は、キーで自分のキャラを動かさない
        public static bool Prefix() => !TradeUi.OpenRoot;
    }

    [HarmonyPatch(typeof(HudManager), nameof(HudManager.Update))]
    [TownOfHostL.Core.Modes.PatchBundle(TownOfHostL.Core.Modes.PatchBundles.Core)]
    static class TitleUiUpdatePatch
    {
        public static void Postfix()
        {
            try { TradeUi.Update(); }
            catch (Exception e) { Logger.Exception(e, Tag); TradeUi.Close(); }
            try { Fx.Update(); }
            catch (Exception e) { Logger.Exception(e, Tag); Fx.Stop(); }
        }
    }
}
