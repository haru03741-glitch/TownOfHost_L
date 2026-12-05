using System;
using System.Linq;
using System.Text;
using HarmonyLib;
using TownOfHostL.Core;
using UnityEngine;

namespace TownOfHostL.Modules;

/// <summary>
/// ロビーの準備OK の場所を、Mod の無い人の画面にも出す。名前の字で絵を描く偽のプレイヤー (CNO) を場所の真ん中に置き、
/// 場所の大きさに合わせた薄い緑の四角を描く。Mod の人とホストの画面は ReadyCheck が自分で描くので、そちらからは消す。
///
/// ロビーで CNO を使う時の決まり (どれも、守らないと客の手元でプレイヤーの情報の待ちが終わらず、30 秒で切れる):
/// ・部屋の全員の手元にプレイヤーができてから出す (CustomNetObject.CanStartSpawn)
/// ・人が入ったらすぐ消し、落ち着いてから出し直す (入った人へ最初に送る物に CNO を入れない)
/// ・開始の秒読みが始まったら消し、試合の開始の電文より前にも必ず消す
/// 絵は変身でなく名前を変える電文で書く (ロビーの変身は公式鯖に不正と見られる。CustomNetObject.SendLobbySprite)
/// </summary>
public static class ReadyAreaSprite
{
    const string Tag = "ReadyAreaSprite";
    // 人が入ってから出し直すまで (版の知らせが届いて、Mod の人かが分かるまで)
    const float JoinSettle = 4f;
    const float CheckInterval = 0.25f;

    // 字の大きさ 70% (line-height 97%・cspace 0.16em) の W 1 字の幅と高さ (死体の覆いの絵の実績: 6×6 字で 0.85×0.75)
    const float CellWidth70 = 0.85f / 6f;
    const float CellHeight70 = 0.75f / 6f;
    // 絵の字数の目安 (CNO の絵は 600 バイトまで。voffset などの分を残す)
    const int MaxCells = 460;

    const string FillColor = "#58e07a38";
    const string EdgeColor = "#58e07aa0";

    static CustomNetObject cno;
    static Rect? shownRect;
    static float lastJoinAt = float.NegativeInfinity;
    static float nextCheck;
    // 出した後に位置を送り直す時刻 (出してからの秒)。本編の客はロビーで新しく出たプレイヤーを入口へ置き直すので、
    // 最初の位置が上書きされて絵が入口の辺りに出る (2026-12-05 実測)。置き直しが済んだ後にもう一度送る
    static readonly float[] ResnapAfter = { 1f, 2.5f, 5f };
    static float shownAt;
    static int resnapped;

#if DEBUG
    /// <summary>DevBridge の cnoview: Mod の人とホストの画面からも消さない (Mod の無い客の見え方を Mod の客で試す)</summary>
    public static bool DebugShowOnClient;
#else
    const bool DebugShowOnClient = false;
#endif

    static bool Counting()
        => GameStartManager.InstanceExists && GameStartManager.Instance.startState != GameStartManager.StartingStates.NotStarting;

    static bool AnyVanillaGuest()
    {
        foreach (var pc in Main.AllPlayerControls)
        {
            if (pc == null || pc.AmOwner || pc.Data == null || pc.Data.Disconnected) continue;
            if (DebugShowOnClient || !pc.IsModClient()) return true;
        }
        return false;
    }

    static void Remove(string why)
    {
        if (cno == null) return;
        Logger.Info($"準備OK の場所の絵を消す ({why})", Tag);
        cno.Despawn();
        cno = null;
        shownRect = null;
    }

    static void Tick()
    {
        if (!AmongUsClient.Instance || !AmongUsClient.Instance.AmHost) return;
        if (cno is { IsGone: true }) { cno = null; shownRect = null; }

        bool want = CustomNetObject.InLobby && ReadyCheck.AreaActive
            && Options.ReadyAreaForVanilla != null && Options.ReadyAreaForVanilla.GetBool()
            && !Counting() && AnyVanillaGuest();
        var area = want ? ReadyCheck.AreaRect() : null;
        if (area == null)
        {
            Remove(Counting() ? "開始の秒読み" : "要らない");
            return;
        }
        if (cno != null && shownRect == area)
        {
            if (resnapped < ResnapAfter.Length && Time.realtimeSinceStartup - shownAt >= ResnapAfter[resnapped])
            {
                resnapped++;
                cno.MoveTo(area.Value.center);
            }
            return;
        }
        Remove("場所が変わった");
        if (Time.realtimeSinceStartup - lastJoinAt < JoinSettle) return;

        var rect = area.Value;
        var side = Options.ReadyAreaSide.GetValue();
        cno = CustomNetObject.Create(Build(rect, side), rect.center);
        if (cno == null) return;
        shownRect = area;
        shownAt = Time.realtimeSinceStartup;
        resnapped = 0;
        if (!DebugShowOnClient) cno.HideFrom(p => p.AmOwner || p.IsModClient());
        // ロビーの間ずっと残る物なので、相手の画面が止まった時に借りた人の姿のまま残らないよう送り直す
        cno.ResendSprite();
        Logger.Info($"準備OK の場所の絵を出す: {rect}", Tag);
    }

    /// <summary>四角 (幅 w・高さ h) を薄い緑で塗る絵。部屋の内側の境目の行は濃くする (上下の側だけ。左右は字数が足りない)</summary>
    public static string Build(Rect rect, int side)
    {
        float w = Mathf.Max(rect.width, 0.2f), h = Mathf.Max(rect.height, 0.2f);
        float target = 0.3f;
        int rows, cols;
        float size;
        while (true)
        {
            rows = Mathf.Max(1, Mathf.RoundToInt(h / target));
            size = 70f * (h / rows) / CellHeight70;
            cols = Mathf.Max(1, Mathf.RoundToInt(w / (CellWidth70 * size / 70f)));
            if (rows * cols <= MaxCells) break;
            target *= 1.2f;
        }
        var row = new string('W', cols);
        var sb = new StringBuilder();
        sb.Append(FormattableString.Invariant($"<size={size:0.#}%><line-height=97%><cspace=0.16em>"));
        bool edgeTop = side == ReadyCheck.SideBottom && rows > 1;
        bool edgeBottom = side == ReadyCheck.SideTop && rows > 1;
        for (int r = 0; r < rows; r++)
        {
            bool edge = (edgeTop && r == 0) || (edgeBottom && r == rows - 1);
            bool open = r == 0 || edge || (edgeTop && r == 1);
            if (open) sb.Append("<alpha=#FF><mark=").Append(edge ? EdgeColor : FillColor).Append("><alpha=#00>");
            sb.Append(row);
            bool close = r == rows - 1 || edge || (edgeBottom && r == rows - 2);
            if (close) sb.Append("</mark>");
            if (r < rows - 1) sb.Append('\n');
        }
        return sb.ToString();
    }

    [TownOfHostL.Core.Modes.PatchBundle(TownOfHostL.Core.Modes.PatchBundles.Core)]
    [HarmonyPatch(typeof(LobbyBehaviour), nameof(LobbyBehaviour.Update))]
    static class LobbyUpdatePatch
    {
        public static void Postfix()
        {
            if (Time.time < nextCheck) return;
            nextCheck = Time.time + CheckInterval;
            try { Tick(); }
            catch (Exception e) { Logger.Exception(e, Tag); }
        }
    }

    // 人が入ったらすぐ消す。入った人へ最初に送る物 (SendInitialData) に CNO を入れない (一覧から外してあるが、念のため)。
    // 落ち着いてから (JoinSettle) 全員の手元へ出し直す
    [TownOfHostL.Core.Modes.PatchBundle(TownOfHostL.Core.Modes.PatchBundles.Core)]
    [HarmonyPatch(typeof(AmongUsClient), nameof(AmongUsClient.OnPlayerJoined))]
    static class PlayerJoinedPatch
    {
        public static void Prefix()
        {
            lastJoinAt = Time.realtimeSinceStartup;
            try
            {
                if (AmongUsClient.Instance && AmongUsClient.Instance.AmHost) { Remove("人が入った"); CustomNetObject.DespawnLobby(); }
            }
            catch (Exception e) { Logger.Exception(e, Tag); }
        }
    }

    // 開始の秒読みが始まったら消す (始める前に、客の手元から CNO を確かに無くす)
    [TownOfHostL.Core.Modes.PatchBundle(TownOfHostL.Core.Modes.PatchBundles.Core)]
    [HarmonyPatch(typeof(GameStartManager), nameof(GameStartManager.BeginGame))]
    static class BeginGamePatch
    {
        [HarmonyPriority(Priority.First)]
        public static void Prefix() => ClearForStart("開始の秒読み");
    }

    // 最後の守り: 試合の開始の電文より前に、ロビーの CNO を消す
    [TownOfHostL.Core.Modes.PatchBundle(TownOfHostL.Core.Modes.PatchBundles.Core)]
    [HarmonyPatch(typeof(AmongUsClient), nameof(AmongUsClient.CoStartGame))]
    static class StartGamePatch
    {
        [HarmonyPriority(Priority.First)]
        public static void Prefix() => ClearForStart("試合の開始");
    }

    static void ClearForStart(string why)
    {
        try
        {
            if (!AmongUsClient.Instance || !AmongUsClient.Instance.AmHost) return;
            Remove(why);
            CustomNetObject.DespawnLobby();
        }
        catch (Exception e) { Logger.Exception(e, Tag); }
    }

    // 部屋に入り直した時は、前の部屋の CNO の覚えを捨てる (物は場面と一緒に消えている)
    [TownOfHostL.Core.Modes.PatchBundle(TownOfHostL.Core.Modes.PatchBundles.Core)]
    [HarmonyPatch(typeof(AmongUsClient), nameof(AmongUsClient.OnGameJoined))]
    static class GameJoinedPatch
    {
        public static void Postfix()
        {
            cno = null;
            shownRect = null;
            lastJoinAt = Time.realtimeSinceStartup;
            try { CustomNetObject.ForgetAll(); }
            catch (Exception e) { Logger.Exception(e, Tag); }
        }
    }
}
