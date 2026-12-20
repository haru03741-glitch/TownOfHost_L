using System;
using System.Collections.Generic;
using HarmonyLib;
using Hazel;
using InnerNet;
using TownOfHostL.Core.Modes;
using UnityEngine;

namespace TownOfHostL.Modules.Net;

/// <summary>
/// /cmd を付けずに打ったコマンドを他の人に見せない (ホストのみ・Mod の無い人にも効く)。
/// 本編のチャット欄は「送り主の Data が無い」か「送り主が死亡で、自分が生存」の時だけ書き込みを出さない (ChatController.AddChat)。
/// 客同士の書き込みはホストを通らずに届くので、前もって本編の客ごとに「本人とホスト以外は書き込みが出ない」状態にしておき、
/// ホストはコマンドでない書き込みと定型文だけを宛先ごとに送り直す (送り主の名前と見た目のまま出る)。
///
/// ロビー: 本編の客ごとに、本人とホスト以外の PlayerInfo をその客の手元からだけ消す (<see cref="InfoAlias"/>)。体は生きた見た目のまま歩く。
/// 送り直しは 1 パケットで「その場限りの netId でその人の PlayerInfo を生成・SceneChange・書き込み・Despawn」。
/// 試合の前 (開始のカウントダウン) に、客ごとに新しい netId で戻す。カウントダウンを通らずに始める時は、始める直前に残りを全部送る。
/// 戻すまでの間、客の手元ではその人の着せ替えの変更が付かないので、変えた人は戻す時に描き直す。
/// (死亡扱いで隠すと、本編の PlayerPhysics.HandleAnimation が毎フレーム幽霊の見た目にする 2026-12-18)
///
/// 会議: 本編の客ごとに「本人 (とホスト) 以外は死亡」の PlayerInfo をその客にだけ送り、送り直す間だけ送り主を生存にする。
/// 本編の機械語で確かめたこと (2026-12-05):
/// ・会議の投票欄の死亡 (AmDead) は MeetingHud の生成 (PopulateButtons) の時にしか決まらない。投票を押す時は欄の印と自分の生死しか見ないので、
///   欄ができた後に死亡扱いを送れば投票は壊れない。会議では体は見えないので役職はそのまま。PlayerInfo を送ると名前が本名に戻るので、見えていた名前を送り直す
/// ・客は MeetingHud の生成 (InnerNetClient.CoHandleSpawn) で部品の非同期の読み込みを待ち、その間に届いた PlayerInfo は先に当たる
///   (届いたデータは 1 件ずつ別のコルーチンで処理される)。読み込みの遅い端末 (試合の最初の会議など) では、欄ができる前に死亡扱いが届くと
///   欄が死亡のまま作られ、会議の終わりまで直らない。なので会議の始まりから十分に待ってから送る。待つ間に打たれたコマンドは押し出しで隠す
/// ・吹き出しは表示のたびに (ChatBubble.OnEnable) その時の生死で描き直すので、隠しの間にチャットを開き直すと、他の人の吹き出しは幽霊の見た目 (帽子が透ける) になる
/// 投票の結果の前に本物へ戻す。TOHL 入りの客には隠しを送らない (手元で他の人のコマンドを隠す: ChatCommands.AddChatPatch)
/// </summary>
public static class ChatShield
{
    const string Tag = "ChatShield";
    enum Phase { None, Lobby, Meeting }
    // 嘘を送ってある場面
    static Phase phase;
    // 開始のカウントダウン中 (本物へ戻して、嘘を送らない)
    static bool starting;
    // 自分で書き出している間 (全員への配りの送り分けに入らない)
    static bool writing;
    static readonly List<float> reapplyAt = new();
    // 本物を送ってある TOHL 入りの客 (ClientId)。入ってすぐは本編の客か分からず嘘を送るので、TOHL と分かったら本物を送り直す
    static readonly HashSet<int> realSent = new();
    static float nextKeep;
    // かけ直しの残り (ClientId)。全員へ一度に送ると 15 人で 1 秒に 20〜30KB になるので、少しずつ送る
    static readonly List<int> keepQueue = new();
    static float nextKeepStep;
    const int KeepPerStep = 2;
    const float KeepStepGap = 0.4f;
    // 他の仕組みの直の送信で本物 (生きている状態) が届いた人と、その分をかけ直す時刻 (無い時は -1)
    static readonly HashSet<byte> leaked = new();
    static float leakAt = -1f;
    static void ClearLeaked() { leaked.Clear(); leakAt = -1f; }
    // この秒数より前の 1 秒に多く送っていたら、送り直しを後へずらす
    const int BusyBytes = 12 * 1024;
    // 会議: 始まった時刻 (投票欄ができるのを待つ)・投票が終わったか
    static float meetingStartedAt = -1f;
    static bool votingDone;
    /// <summary>会議の始まり (ホストの MeetingHud.Start) から、本編の客へ生死の嘘を送ってよくなるまでの秒数 (投票欄ができるのを待つ)</summary>
    public const float MeetingDelay = 5f;
    // 本編に無い役職の番号 (試験で客の画面の役職の物を消す)
    const ushort NoRole = 200;
    // ロビー: 戻しの残り (ClientId)。カウントダウンの間に少しずつ戻し、試合を始める直前に残りをまとめて送る
    static readonly List<int> showQueue = new();
    static float nextShowStep;
    const float ShowStepGap = 0.15f;
    // 戻しの 1 パケットの長さの目安。関所は 1000 バイトを超えると中身を別のパケットに分け、生成・SceneChange・SetRole の順が崩れうる
    const int ShowPacketBytes = 600;
    // 1 人ぶんの後ろの書き込み (SetRole と描き直し) の見込み
    const int ShowTailBytes = 80;
    // ロビー: 隠している間に着せ替えを変えた人 (見る人の ClientId, 変えた人)。戻す時にその見る人の画面で描き直す
    static readonly HashSet<(int seer, byte target)> cosmeticDirty = new();
    // ロビー: 体 (PlayerControl の netId) ごとの、隠しに加えてよくなる時刻。本編の客は、体が生成されると Start で
    // その体の PlayerInfo (Data) を拾うまで待ち、30 秒拾えないと自分から切れる (Timeout while waiting for player data containers)。
    // 拾う前に Despawn が届くと待ちが終わらないので、入ってきた人は見る人としても隠される人としても、落ち着くまで隠さない。
    // 落ち着いた印は本編の CheckName (入ってきた人の手元で自分の体の Start が済み、先に届いた他の人の体も拾い終わっている)。
    // 前からいる人の手元で入ってきた人の体が Data を拾うのも、ほぼ同じ頃に届いた生成なので、同じ印から間をあけて待つ
    static readonly Dictionary<uint, float> settleAt = new();
    // CheckName が来なかった時の逃げ道 (体を初めて見た時刻から)
    static readonly Dictionary<uint, float> firstSeen = new();
    const float SettleDelay = 2f;
    // ロビー: 客ごとの最後の送り直し (その場限りの生成と Despawn) の時刻。直後に戻しを送ると、別のパケットなので届く順が入れ替わり、
    // 戻した後に送り直しの Despawn が効いてその人の PlayerInfo ごと消えた (変身の送り直しの直後に始めた試合・2026-12-18 手元の鯖で 2/2)。
    // 戻しは送り直しから InfoAlias.Gap あけて送る
    static readonly Dictionary<int, float> relayAt = new();
    const float SettleFallback = 15f;

    public static bool Active => phase != Phase.None;
    /// <summary>会議で本編の客の画面の他の人を死亡扱いにしている (借りた人の名前の知らせは宛先の本人の名前で送る)</summary>
    public static bool HidingInMeeting => phase == Phase.Meeting;

    /// <summary>
    /// 今の場面 (会議・ロビー) でコマンド隠しが設定で ON になっている。隠しが効いていない瞬間 (会議の始まりの待ち・投票の結果の間・
    /// 会議で死んでいる本編の客など) は、押し出しの設定が ON なら押し出して埋める (ChatPushOut.PushOutForHiddenCommand)
    /// </summary>
    public static bool Configured
    {
        get
        {
            if (GameStates.IsMeeting) return Options.HideMeetingCommands?.GetBool() == true;
            // ロビー側は試験的設定の中の項目なので、試験的設定が OFF なら効かない
            return GameStates.IsLobby && Options.ExperimentalMode?.GetBool() == true && Options.HideLobbyCommands?.GetBool() == true;
        }
    }

    static Phase Wanted()
    {
        if (!AmongUsClient.Instance || !AmongUsClient.Instance.AmHost || !PlayerControl.LocalPlayer || !GameData.Instance) return Phase.None;
        // ロビー側は試験的設定の中の項目なので、試験的設定が OFF なら隠さない
        if (Options.ExperimentalMode?.GetBool() == true && Options.HideLobbyCommands?.GetBool() == true
            && AmongUsClient.Instance.GameState == InnerNetClient.GameStates.Joined
            && GameStates.IsLobby && !starting && !HostLobbyExit.Pending && !GameStates.IsFreePlay) return Phase.Lobby;
        if (Options.HideMeetingCommands?.GetBool() == true
            && GameStates.IsMeeting && MeetingHud.Instance && !ExileController.Instance && !votingDone
            // 試合の最初の会議 (初手会議など) は客の読み込みが遅く、5 秒待っても投票欄ができる前に死亡扱いが届くことがある
            // (欄が死亡のまま作られ、投票できず「チャットしかできない」になる 2026-12-06 のログ)。最初の会議は隠さず、押し出しだけにする
            && !MeetingStates.FirstMeeting
            // BetterCrewLink は会議中「生きている人には死んだ人の声を出さない」ので、客の画面で他の人を死亡扱いにすると、その客には会議の声が全部聞こえなくなる。
            // ボイスチャットのツールと一緒に使う時は会議で死亡扱いを送らず、押し出しだけで隠す (Configured のまま)
            && !VoiceChatTools.Enabled
            && meetingStartedAt >= 0f && Time.realtimeSinceStartup - meetingStartedAt >= MeetingDelay
            && !AntiBlackout.IsCached && !AntiBlackout.IsRevertPending && !FirstMeetingChatBlock.HidingForVanilla) return Phase.Meeting;
        return Phase.None;
    }

    static void Tick()
    {
        if (showQueue.Count > 0) ShowStep(Time.realtimeSinceStartup);
        var want = Wanted();
        if (phase != Phase.None && want != phase) Restore("off");
        if (want == Phase.None) { reapplyAt.Clear(); keepQueue.Clear(); ClearLeaked(); return; }
        var now = Time.realtimeSinceStartup;
        if (want == Phase.Lobby) TrackSettle(now);
        if (phase == want && keepQueue.Count > 0) KeepStep(want, now);
        // 本物が漏れた人の分は、その人だけを全員へすぐ送り直す (1 人分なので 15 人でも 2〜3KB で済み、少しずつに回さない)
        if (phase == want && leakAt >= 0f && now >= leakAt)
        {
            if (TownOfHostL.Modules.Net.NetTraffic.RecentSecondBytes > BusyBytes) leakAt = now + 0.5f;
            else
            {
                var resent = 0;
                foreach (var target in Main.AllPlayerControls)
                    if (IsClient(target) && ApplyTo(target, want, leaked)) resent++;
#if DEBUG
                Logger.Info($"コマンド隠し ({want}): 本物が届いた {string.Join(",", leaked)} の分を {resent} 人へ送り直した", Tag);
#endif
                leaked.Clear();
                leakAt = -1f;
            }
        }
        var due = phase == Phase.None || now >= nextKeep;
        for (var i = reapplyAt.Count - 1; i >= 0; i--)
            if (now >= reapplyAt[i]) { due = true; reapplyAt.RemoveAt(i); }
        if (!due) return;
        // 客 1 人ごとに他の全員の情報を送るので、15 人で 1 回 20KB ほどになる。会議の始まりや画面の戻しで他の送信が多い秒に重ねると、
        // 公式サーバーに送りすぎ (Hacking) でホストが切られる (2026-12-06 のログ)。多い秒は 1 秒ずつ後へずらす。
        // 会議で初めて嘘を送る時はずらさない (遅れると、その間の書き込みが本編の客に見える)
        if (phase == want && TownOfHostL.Modules.Net.NetTraffic.RecentSecondBytes > BusyBytes)
        {
            nextKeep = now + 1f;
            return;
        }
        // かけ直しは保険。本物が客へ届きうる時 (人が入った・他の仕組みが PlayerInfo を直に送った) は別にすぐかけ直すので、
        // 決まった間隔の分は長めにする (13 人の会議で 8 秒ごとだと、1 回 25〜30KB の送信が会議の間ずっと続いていた 2026-12-06 のログ)
        nextKeep = now + (want == Phase.Lobby ? 20f : 30f);
        // 初めて嘘を送る時は全員へすぐ送る。かけ直しは少しずつ送る (山を作らない)
        if (phase != want) { keepQueue.Clear(); ClearLeaked(); Apply(want); return; }
        foreach (var target in Main.AllPlayerControls)
        {
            if (!IsClient(target)) continue;
            var cid = target.GetClientId();
            if (!keepQueue.Contains(cid)) keepQueue.Add(cid);
        }
        KeepStep(want, now);
    }

    static void KeepStep(Phase p, float now)
    {
        if (now < nextKeepStep) return;
        if (TownOfHostL.Modules.Net.NetTraffic.RecentSecondBytes > BusyBytes) { nextKeepStep = now + KeepStepGap; return; }
        nextKeepStep = now + KeepStepGap;
        var done = 0;
        while (keepQueue.Count > 0 && done < KeepPerStep)
        {
            var cid = keepQueue[0];
            keepQueue.RemoveAt(0);
            PlayerControl target = null;
            foreach (var pc in Main.AllPlayerControls)
                if (pc != null && pc.GetClientId() == cid) { target = pc; break; }
            if (target == null || !IsClient(target)) continue;
            if (ApplyTo(target, p)) done++;
        }
    }

    /// <summary>
    /// 他の仕組みが PlayerInfo を客へ直に送る時に呼ぶ。隠す人が生きた状態で書かれる (本物の生死が届く) なら、
    /// 1 秒後 (続けて送られた分をまとめる) にその人の分だけかけ直す。ホストの分と、死亡の状態で書かれる分は隠しを崩さないので数えない
    /// </summary>
    public static void NoteRealDataSent(NetworkedPlayerInfo data)
    {
        if (writing || phase != Phase.Meeting || data == null || data.IsDead) return;
        if (PlayerControl.LocalPlayer && data.PlayerId == PlayerControl.LocalPlayer.PlayerId) return;
        leaked.Add(data.PlayerId);
        if (leakAt < 0f) leakAt = Time.realtimeSinceStartup + 1f;
    }

    /// <summary>
    /// 嘘を送る相手 (本編の客。会議では生きている人だけ。死んだ人の画面には元から全部出る)。
    /// 会議を抜けた人 (MeetingEscape) も外す (<see cref="ReleaseForEscape"/>)
    /// </summary>
    static bool IsTarget(PlayerControl pc, Phase p)
        => IsClient(pc) && !realSent.Contains(pc.GetClientId())
            && (p == Phase.Lobby || pc.Data != null && !pc.Data.IsDead && !MeetingEscape.HasEscaped(pc.PlayerId));

    /// <summary>
    /// 会議を抜ける本編の客へ、他の人の本物の生死を送る (この会議の残りは、隠しの相手から外す: <see cref="IsTarget"/>)。
    /// 抜けた客は本人だけ先に追放の演出を終え、その締め (ExileController.WrapUp) で手元の頭数を見る。
    /// 他の人が死亡扱いのままだと生きたキル役が 0 人で試合が終わったとみなし、操作と HUD を戻さずに画面が黒いまま残る。
    /// 抜けた人はチャット欄を開けないので、この会議で打たれたコマンドは押し出しで流す (<see cref="UnshieldedViewers"/>)
    /// </summary>
    public static void ReleaseForEscape(PlayerControl pc)
    {
        if (phase != Phase.Meeting || !IsClient(pc) || pc.IsModClient() || realSent.Contains(pc.GetClientId())) return;
        SendReal(pc, Phase.Meeting);
        Logger.Info($"コマンド隠し (Meeting): 会議を抜ける {pc.GetRealName()} の画面へ本物を送った", Tag);
    }

    /// <summary>target の画面で死亡扱いにする人</summary>
    static bool Hides(NetworkedPlayerInfo data, PlayerControl target, Phase p)
        => data != null && !data.Disconnected && data.PlayerId != target.PlayerId && data.PlayerId != PlayerControl.LocalPlayer.PlayerId
            && data.Object && (p == Phase.Lobby ? Settled(data.Object) && Settled(target) : !data.IsDead);

    /// <summary>ロビー: この体は、持ち主の手元でも他の客の手元でも Data を拾い終わっている見込み (<see cref="settleAt"/>)</summary>
    static bool Settled(PlayerControl pc)
    {
        if (pc == null) return false;
        var now = Time.realtimeSinceStartup;
        if (settleAt.TryGetValue(pc.NetId, out var t)) return now >= t;
        return firstSeen.TryGetValue(pc.NetId, out var f) && now >= f + SettleFallback;
    }

    /// <summary>まだ落ち着いていない体を覚え、落ち着く頃にかけ直す</summary>
    static float nextTrack;
    static void TrackSettle(float now)
    {
        // 入ってきた体を見つけるだけなので、毎回は見ない
        if (now < nextTrack) return;
        nextTrack = now + 0.5f;
        foreach (var pc in Main.AllPlayerControls)
        {
            if (pc == null || pc.AmOwner || firstSeen.ContainsKey(pc.NetId)) continue;
            firstSeen[pc.NetId] = now;
            if (!settleAt.ContainsKey(pc.NetId)) reapplyAt.Add(now + SettleFallback + 0.1f);
        }
    }

    static void Apply(Phase p)
    {
        var sent = 0;
        foreach (var target in Main.AllPlayerControls)
            if (IsClient(target) && ApplyTo(target, p)) sent++;
        if (phase != p) Logger.Info(p == Phase.Lobby ? $"コマンド隠し ({p}): {sent} 人の画面から他の人の PlayerInfo を消した" : $"コマンド隠し ({p}): {sent} 人の画面で他の人を死亡扱いにした", Tag);
        phase = p;
    }

    /// <summary>1 人の客へ死亡扱いを送る。only があればその人たちの分だけ。送ったら true</summary>
    static bool ApplyTo(PlayerControl target, Phase p, HashSet<byte> only = null)
    {
        if (target.IsModClient())
        {
            // 入ってすぐは本編の客か分からず隠すので、TOHL と分かったら戻す
            if (realSent.Add(target.GetClientId()) && p == Phase.Lobby && InfoAlias.HasHidden(target.GetClientId())) QueueShow(target.GetClientId());
            return false;
        }
        if (!IsTarget(target, p)) return false;
        if (p == Phase.Lobby) return HideLobby(target);
        var writer = Begin(target);
        if (writer == null) return false;
        var written = 0;
        foreach (var data in GameData.Instance.AllPlayers)
        {
            if (!Hides(data, target, p)) continue;
            if (only != null && !only.Contains(data.PlayerId)) continue;
            if (writer.Length > 500)
            {
                Finish(writer);
                writer = Begin(target);
            }
            WriteData(writer, data, dead: true);
            WriteShownName(writer, data.Object, target);
            written++;
        }
        // 隠す相手がいない (ホストと本人だけ) 時は空の電文を送らない
        if (written == 0) { writer.Recycle(); return false; }
        Finish(writer);
        return true;
    }

    /// <summary>
    /// ロビー: 1 人の本編の客の手元から、ホストと本人以外の PlayerInfo を消す (InfoAlias)。送ったら true。
    /// 前の戻しから間が空いていない人は、間を待ってからかけ直す
    /// </summary>
    static bool HideLobby(PlayerControl target)
    {
        var cid = target.GetClientId();
        showQueue.Remove(cid);
        var writer = InfoAlias.Begin(cid);
        var written = 0;
        var waiting = false;
        foreach (var data in GameData.Instance.AllPlayers)
        {
            if (!Hides(data, target, Phase.Lobby) || InfoAlias.IsHidden(cid, data)) continue;
            if (!InfoAlias.CanChange(cid, data)) { waiting = true; continue; }
            if (InfoAlias.WriteHide(writer, cid, data)) written++;
        }
        if (waiting) reapplyAt.Add(Time.realtimeSinceStartup + InfoAlias.Gap + 0.3f);
        if (written == 0) { writer.Recycle(); return false; }
        InfoAlias.Finish(writer);
        return true;
    }

    static void QueueShow(int cid)
    {
        if (!showQueue.Contains(cid)) showQueue.Add(cid);
    }

    /// <summary>戻しの残りを少しずつ送る (15 人で 1 人あたり約 1.5KB・全員で約 20KB になるので、山を作らない)</summary>
    static void ShowStep(float now)
    {
        if (now < nextShowStep) return;
        if (TownOfHostL.Modules.Net.NetTraffic.RecentSecondBytes > BusyBytes) { nextShowStep = now + 0.2f; return; }
        nextShowStep = now + ShowStepGap;
        var cid = showQueue[0];
        showQueue.RemoveAt(0);
        if (relayAt.TryGetValue(cid, out var r) && now - r < InfoAlias.Gap) { showQueue.Add(cid); return; }
        if (!ShowAllFor(cid)) showQueue.Add(cid);
    }

    /// <summary>
    /// 戻しの残りを全部すぐ送る (試合を始める直前)。前の隠しからの間を待たない
    /// (隠したまま試合に入ると、その客の手元に相手の PlayerInfo が無く、役職の部品も付かずに暗転する)
    /// </summary>
    static void FlushShows()
    {
        foreach (var cid in showQueue.ToArray()) ShowAllFor(cid, force: true);
        showQueue.Clear();
    }

    /// <summary>
    /// cid の客の手元へ、隠している人を全員戻す (新しい netId で生成・SceneChange・役職の部品・着せ替えを変えた人の描き直し)。
    /// 全員を戻せたら true (前の隠しから間が空いていない人が残れば false)
    /// </summary>
    static bool ShowAllFor(int cid, bool force = false)
    {
        if (!AmongUsClient.Instance || !AmongUsClient.Instance.AmHost || !GameData.Instance) return true;
        PlayerControl seer = null;
        foreach (var pc in Main.AllPlayerControls)
            if (pc != null && pc.GetClientId() == cid) { seer = pc; break; }
        if (seer == null) return true;
        var all = true;
        MessageWriter writer = null;
        var shown = new List<NetworkedPlayerInfo>();
        void Send()
        {
            if (writer == null) return;
            if (shown.Count == 0) { writer.Recycle(); writer = null; return; }
            InfoAlias.WriteScene(writer);
            foreach (var d in shown)
            {
                InfoAlias.WriteRole(writer, d, seer);
                if (cosmeticDirty.Remove((cid, d.PlayerId))) WriteRedraw(writer, d.Object, seer);
            }
            InfoAlias.Finish(writer);
            writer = null;
            shown.Clear();
        }
        foreach (var data in GameData.Instance.AllPlayers)
        {
            if (data == null || !InfoAlias.IsHidden(cid, data)) continue;
            if (data.Disconnected || !data.Object) continue;
            if (!force && !InfoAlias.CanChange(cid, data)) { all = false; continue; }
            writer ??= InfoAlias.Begin(cid);
            if (InfoAlias.WriteShow(writer, cid, data, force)) shown.Add(data);
            if (writer.Length + shown.Count * ShowTailBytes > ShowPacketBytes) Send();
        }
        Send();
        return all;
    }

    /// <summary>pc が着せ替えを変えた。pc を隠している客ごとに、戻す時の描き直しを覚える</summary>
    static void NoteCosmetic(PlayerControl pc)
    {
        if (phase != Phase.Lobby || pc == null || pc.Data == null) return;
        foreach (var seer in Main.AllPlayerControls)
        {
            if (seer == null) continue;
            var cid = seer.GetClientId();
            if (cid >= 0 && InfoAlias.IsHidden(cid, pc.Data)) cosmeticDirty.Add((cid, pc.PlayerId));
        }
    }

    /// <summary>
    /// 隠している間に着せ替えを変えた人を描き直す (本編の客は PlayerInfo の Data だけでは描き直さず、その人を対象にした
    /// 演出なしの Shapeshift で描き直す)。描き直すと名前が本名に戻るので、見えていた名前を送り直す。変身中の人は描き直さない
    /// </summary>
    static void WriteRedraw(MessageWriter writer, PlayerControl pc, PlayerControl seer)
    {
        if (pc == null || pc.CurrentOutfitType != PlayerOutfitType.Default) return;
        writer.StartMessage(2);
        writer.WritePacked(pc.NetId);
        writer.Write((byte)RpcCalls.Shapeshift);
        writer.WriteNetObject(pc);
        writer.Write(false);
        writer.EndMessage();
        WriteShownName(writer, pc, seer);
    }

    /// <summary>
    /// ロビー: 隠している人の普通の書き込みを、本編の客ごとに 1 パケットで送り直す
    /// (その場限りの netId でその人の PlayerInfo を生成・SceneChange・書き込み・Despawn。生成している間だけ書き込みが出る)
    /// </summary>
    static void RelayLobby(PlayerControl sender, byte callId, Action<MessageWriter> payload)
    {
        foreach (var target in Main.AllPlayerControls)
        {
            if (!IsTarget(target, Phase.Lobby) || target.PlayerId == sender.PlayerId) continue;
            var cid = target.GetClientId();
            // 隠せていない客 (間を待っている人など) には元の書き込みがもう出ている
            if (!InfoAlias.IsHidden(cid, sender.Data)) continue;
            var writer = InfoAlias.Begin(cid);
            try
            {
                var id = InfoAlias.WriteTempSpawn(writer, sender.Data);
                InfoAlias.WriteScene(writer);
                writer.StartMessage(2);
                writer.WritePacked(sender.NetId);
                writer.Write(callId);
                payload(writer);
                writer.EndMessage();
                InfoAlias.WriteDespawn(writer, id);
            }
            catch (Exception ex) { Logger.Exception(ex, Tag); }
            InfoAlias.Finish(writer);
            relayAt[cid] = Time.realtimeSinceStartup;
        }
    }

    /// <summary>
    /// ロビー: pc の変身 (target の姿・戻す時は target = pc) を、隠している客ごとに送り直す。全員へ送る本物の変身は、
    /// 客の手元に pc と target の PlayerInfo が無いと描けない (2026-12-18 手元の鯖)。客ごとに、隠している方の PlayerInfo を
    /// その場限りの netId で生成し、SceneChange・変身 (演出なし。演出は終わりに Data を読み直す)・Despawn を 1 パケットで送る
    /// </summary>
    public static void RelayLobbyShapeshift(PlayerControl pc, PlayerControl target)
    {
        // カウントダウンで戻し始めた後 (phase は None) も、まだ戻していない客の手元には描けないので、隠しているかで見る
        if (!InfoAlias.Any || !GameStates.IsLobby || pc == null || target == null || pc.Data == null || target.Data == null) return;
        foreach (var seer in Main.AllPlayerControls)
        {
            if (!IsClient(seer) || seer.IsModClient()) continue;
            var cid = seer.GetClientId();
            var hidePc = InfoAlias.IsHidden(cid, pc.Data);
            var hideTarget = target.PlayerId != pc.PlayerId && InfoAlias.IsHidden(cid, target.Data);
            if (!hidePc && !hideTarget) continue;
            var writer = InfoAlias.Begin(cid);
            try
            {
                var a = hidePc ? InfoAlias.WriteTempSpawn(writer, pc.Data) : 0;
                var b = hideTarget ? InfoAlias.WriteTempSpawn(writer, target.Data) : 0;
                InfoAlias.WriteScene(writer);
                writer.StartMessage(2);
                writer.WritePacked(pc.NetId);
                writer.Write((byte)RpcCalls.Shapeshift);
                writer.WriteNetObject(target);
                writer.Write(false);
                writer.EndMessage();
                if (b != 0) InfoAlias.WriteDespawn(writer, b);
                if (a != 0) InfoAlias.WriteDespawn(writer, a);
            }
            catch (Exception ex) { Logger.Exception(ex, Tag); }
            InfoAlias.Finish(writer);
            relayAt[cid] = Time.realtimeSinceStartup;
        }
    }

    /// <summary>嘘を送った客全員へ本物を送り直す</summary>
    static void Restore(string why)
    {
        var p = phase;
        phase = Phase.None;
        reapplyAt.Clear();
        keepQueue.Clear();
        ClearLeaked();
        if (AmongUsClient.Instance && AmongUsClient.Instance.AmHost && GameData.Instance)
            foreach (var target in Main.AllPlayerControls)
            {
                if (!IsClient(target)) continue;
                if (p == Phase.Lobby)
                {
                    if (InfoAlias.HasHidden(target.GetClientId())) QueueShow(target.GetClientId());
                }
                else if (!realSent.Contains(target.GetClientId())) SendReal(target, p);
            }
        realSent.Clear();
        Logger.Info($"コマンド隠し ({p}): 本物へ戻した ({why})", Tag);
    }

    /// <summary>1 人の客へ、他の全員の本物の PlayerInfo (会議では見えていた名前も) を送る</summary>
    static void SendReal(PlayerControl target, Phase p)
    {
        var writer = Begin(target);
        if (writer == null) return;
        foreach (var data in GameData.Instance.AllPlayers)
        {
            if (data == null || data.Disconnected || data.PlayerId == target.PlayerId) continue;
            if (writer.Length > 500)
            {
                Finish(writer);
                writer = Begin(target);
            }
            WriteData(writer, data, dead: data.IsDead);
            if (data.Object && data.PlayerId != PlayerControl.LocalPlayer.PlayerId && p == Phase.Meeting)
                WriteShownName(writer, data.Object, target);
        }
        Finish(writer);
    }

    /// <summary>
    /// 客の書き込み (や定型文) を、送り主以外の本編の客へ送り直す (TOHL の客には元の書き込みが見えている)。
    /// 宛先ごとに、送る間だけ送り主を生存にする。会議では死んだ人の書き込みは送り直さない (本編でも生きている人には出ない)
    /// </summary>
    public static void Relay(PlayerControl sender, byte callId, Action<MessageWriter> payload)
    {
        var p = phase;
        if (p == Phase.None || sender == null || sender.Data == null || sender.AmOwner) return;
        if (p == Phase.Meeting && sender.Data.IsDead) return;
        if (p == Phase.Lobby)
        {
            RelayLobby(sender, callId, payload);
            return;
        }
        foreach (var target in Main.AllPlayerControls)
        {
            if (!IsTarget(target, p) || target.PlayerId == sender.PlayerId) continue;
            var writer = Begin(target);
            if (writer == null) continue;
            try
            {
                WriteData(writer, sender.Data, dead: false);
                if (p == Phase.Meeting) WriteShownName(writer, sender, target);
                writer.StartMessage(2);
                writer.WritePacked(sender.NetId);
                writer.Write(callId);
                payload(writer);
                writer.EndMessage();
                WriteData(writer, sender.Data, dead: true);
                if (p == Phase.Meeting) WriteShownName(writer, sender, target);
            }
            catch (Exception ex) { Logger.Exception(ex, Tag); }
            Finish(writer);
        }
    }

    /// <summary>
    /// 隠しが効かずに sender の書き込みがそのまま見える本編の客 (会議で死んでいる人。死んだ人の画面には生きている人の書き込みが全部出る。
    /// 会議を抜けた人も、本物を送ってあるので全部届く)。見せたくないコマンドは、この人たちのチャット欄だけを押し出す
    /// </summary>
    public static List<byte> UnshieldedViewers(PlayerControl sender)
    {
        var list = new List<byte>();
        if (phase != Phase.Meeting) return list;
        foreach (var pc in Main.AllPlayerControls)
            if (IsClient(pc) && pc != sender && !pc.IsModClient() && pc.Data != null
                && (pc.Data.IsDead || MeetingEscape.HasEscaped(pc.PlayerId))) list.Add(pc.PlayerId);
        return list;
    }

    /// <summary>この書き込みを送り直すか (コマンドは送り直さない)</summary>
    public static bool ShouldRelay(string text)
        => phase != Phase.None && !string.IsNullOrWhiteSpace(text) && !text.TrimStart().StartsWith('/');

    static bool IsClient(PlayerControl pc)
        => pc != null && !pc.AmOwner && pc.Data != null && !pc.Data.Disconnected && pc.GetClientId() >= 0;

    static MessageWriter Begin(PlayerControl target)
    {
        var cid = target.GetClientId();
        if (cid < 0) return null;
        var writer = MessageWriter.Get(SendOption.Reliable);
        writer.StartMessage(6);
        writer.Write(AmongUsClient.Instance.GameId);
        writer.WritePacked(cid);
        return writer;
    }

    /// <summary>閉じて送り、返す</summary>
    static void Finish(MessageWriter writer)
    {
        try
        {
            writer.EndMessage();
            AmongUsClient.Instance.SendOrDisconnect(writer);
        }
        finally { writer.Recycle(); }
    }

    static void WriteData(MessageWriter writer, NetworkedPlayerInfo data, bool dead)
    {
        var isDead = data.IsDead;
        // 宛先 1 人への書き出しで dirty を消すと、同じ時に他の客へ配るはずの更新が届かなくなる
        var dirty = data.DirtyBits;
        writing = true;
        GameDataSerializePatch.SerializeMessageCount++;
        try
        {
            data.IsDead = dead;
            writer.StartMessage(1);
            writer.WritePacked(data.NetId);
            data.Serialize(writer, false);
            writer.EndMessage();
        }
        finally
        {
            data.IsDead = isDead;
            data.DirtyBits = dirty;
            GameDataSerializePatch.SerializeMessageCount--;
            writing = false;
        }
    }

    static void WriteRole(MessageWriter writer, PlayerControl pc, ushort role)
    {
        writer.StartMessage(2);
        writer.WritePacked(pc.NetId);
        writer.Write((byte)RpcCalls.SetRole); // 画面の表は使わない: ロビーの間だけ役職を空にして見せ、試合の始めに本物の役職を送り直すので、表に残す役職が無い
        writer.Write(role);
        writer.Write(true);
        writer.EndMessage();
    }

    /// <summary>PlayerInfo を送ると客の画面の名前が本名に戻るので、その客に見えていた名前を送り直す</summary>
    static void WriteShownName(MessageWriter writer, PlayerControl pc, PlayerControl seer)
    {
        string name = null;
        if (Main.LastNotifyNames != null) Main.LastNotifyNames.TryGetValue((pc.PlayerId, seer.PlayerId), out name);
        name ??= TownOfHostL.Core.ChatSenderName.RestoreFor(pc, seer);
        writer.StartMessage(2);
        writer.WritePacked(pc.NetId);
        writer.Write((byte)RpcCalls.SetName);
        writer.Write(pc.Data.NetId);
        writer.Write(name ?? "");
        writer.EndMessage();
    }

#if DEBUG
    /// <summary>
    /// 試験 (客 1 人でも確かめられるよう、ホストを「他の人」に見立てる): 客の画面でホストを死亡扱いにして話す (見えないはず)・
    /// 送り直しと同じ形で話す (見えるはず)。hold なら死亡扱いのまま返す (見た目を確かめる)。norole なら役職の物も消す
    /// </summary>
    public static string DebugSelfTest(bool hold, bool noRole = false)
    {
        var host = PlayerControl.LocalPlayer;
        var n = 0;
        foreach (var target in Main.AllPlayerControls)
        {
            if (!IsClient(target)) continue;
            var w = Begin(target);
            if (noRole) WriteRole(w, host, NoRole);
            WriteData(w, host.Data, dead: true);
            if (GameStates.IsMeeting) WriteShownName(w, host, target);
            w.StartMessage(2); w.WritePacked(host.NetId); w.Write((byte)RpcCalls.SendChat); w.Write("SHIELD-HIDDEN"); w.EndMessage();
            WriteData(w, host.Data, dead: false);
            if (GameStates.IsMeeting) WriteShownName(w, host, target);
            w.StartMessage(2); w.WritePacked(host.NetId); w.Write((byte)RpcCalls.SendChat); w.Write("SHIELD-RELAY"); w.EndMessage();
            WriteData(w, host.Data, dead: hold);
            if (GameStates.IsMeeting) WriteShownName(w, host, target);
            Finish(w);
            n++;
        }
        return $"SHIELDTEST sent to {n} phase={phase} hold={hold} norole={noRole}";
    }

    /// <summary>試験: 客の画面のホストの役職を付け替える</summary>
    public static string DebugRoleTo(ushort role)
    {
        var host = PlayerControl.LocalPlayer;
        var n = 0;
        foreach (var target in Main.AllPlayerControls)
        {
            if (!IsClient(target)) continue;
            var w = Begin(target);
            WriteRole(w, host, role);
            Finish(w);
            n++;
        }
        return $"ROLETO {role} sent to {n}";
    }
#endif

    [PatchBundle(PatchBundles.Core)]
    [HarmonyPatch(typeof(InnerNetClient), nameof(InnerNetClient.FixedUpdate))]
    static class TickPatch
    {
        public static void Postfix()
        {
            try { Tick(); }
            catch (Exception ex) { Logger.Exception(ex, Tag); }
        }
    }

    // ロビーで隠している間に着せ替えを変えた人を覚える (客の手元に Data が無いので、その客には変えた着せ替えが付かない)
    [PatchBundle(PatchBundles.Core)]
    [HarmonyPatch(typeof(PlayerControl), nameof(PlayerControl.HandleRpc))]
    static class CosmeticPatch
    {
        public static void Postfix(PlayerControl __instance, [HarmonyArgument(0)] byte callId)
        {
            if (__instance == null) return;
            // 落ち着いた印は隠していない時も覚える (後から ON にした時に、前からいる人を待たせない)
            if ((RpcCalls)callId == RpcCalls.CheckName && AmongUsClient.Instance && AmongUsClient.Instance.AmHost && !settleAt.ContainsKey(__instance.NetId))
            {
                var at = Time.realtimeSinceStartup + SettleDelay;
                settleAt[__instance.NetId] = at;
                if (phase == Phase.Lobby) reapplyAt.Add(at + 0.1f);
            }
            if (phase != Phase.Lobby) return;
            switch ((RpcCalls)callId)
            {
                case RpcCalls.SetHatStr:
                case RpcCalls.SetSkinStr:
                case RpcCalls.SetPetStr:
                case RpcCalls.SetVisorStr:
                case RpcCalls.SetNamePlateStr:
                case RpcCalls.CheckColor:
                    NoteCosmetic(__instance);
                    break;
            }
        }
    }

    // 色はホストが決めて全員へ送る (客の頼み CheckColor は上で拾う。ホストが自分で変える分はここで拾う)
    [PatchBundle(PatchBundles.Core)]
    [HarmonyPatch(typeof(PlayerControl), nameof(PlayerControl.RpcSetColor))]
    static class ColorPatch
    {
        public static void Postfix(PlayerControl __instance)
        {
            NoteCosmetic(__instance);
        }
    }

    // 入ってきた人には本物が届き、その人の PlayerInfo も全員へ本物で届くので、少し後にかけ直す
    [PatchBundle(PatchBundles.Core)]
    [HarmonyPatch(typeof(AmongUsClient), nameof(AmongUsClient.OnPlayerJoined))]
    static class JoinPatch
    {
        public static void Postfix()
        {
            if (phase == Phase.None) return;
            var now = Time.realtimeSinceStartup;
            reapplyAt.Add(now + 2f);
            reapplyAt.Add(now + 5f);
        }
    }

    // 開始のカウントダウンが始まったら本物へ戻す (試合の始まりの画面・役職の配りが本物の生死で動くように)
    // (開始ボタンの処理は、色やキルクールの検査で開始を断った時にも後置が呼ばれるので、秒読みに入る処理の方で受ける)
    [PatchBundle(PatchBundles.Core)]
    [HarmonyPatch(typeof(GameStartManager), nameof(GameStartManager.ReallyBegin))]
    static class BeginPatch
    {
        public static void Postfix()
        {
            if (!AmongUsClient.Instance || !AmongUsClient.Instance.AmHost) return;
            starting = true;
            if (phase == Phase.Lobby) Restore("countdown");
        }
    }

    [PatchBundle(PatchBundles.Core)]
    [HarmonyPatch(typeof(GameStartManager), nameof(GameStartManager.ResetStartState))]
    static class ResetPatch
    {
        // 自動スタートの秒読みを続ける時 (AutoProgress が取り消しを止めた時) は、開始の途中のまま
        public static void Postfix(bool __runOriginal) { if (__runOriginal) starting = false; }
    }

    // カウントダウンを通らずに始める時 (コマンド・自動開始など) も、始める前に戻す
    [PatchBundle(PatchBundles.Core)]
    [HarmonyPatch(typeof(AmongUsClient), nameof(AmongUsClient.StartGame))]
    static class StartGamePatch
    {
        public static void Prefix()
        {
            starting = true;
            if (phase == Phase.Lobby) Restore("start");
            // 隠したまま試合に入ると、その客の手元に相手の PlayerInfo が無いまま始まる。残りの戻しを始める前に全部送る
            FlushShows();
        }
    }

    /// <summary>
    /// ホストが自分で抜ける時に、ロビーの隠しを全員へ戻す (<see cref="HostLobbyExit"/> から)。送ったら true。
    /// 部屋は本編の客の誰かが引き継ぐが、その人は付け替えを知らないので、隠したままだと全員の手元に他の人の PlayerInfo が無いまま残り、
    /// 引き継いだ後のロビーで誰の発言も見えなくなる (2026-12-18 手元の鯖で 10 台)
    /// </summary>
    internal static bool SendRestoreForExit(bool wait)
    {
        if (!AmongUsClient.Instance || !AmongUsClient.Instance.AmHost || phase != Phase.Lobby) return false;
        // 待てる時は、戻しの残りに積んで普段と同じ間引き (ShowStep: 0.15 秒刻み・送りすぎの秒は後ろへ・送り直しから 2 秒) で出す。
        // 全員分を同じフレームに出すと、15 人で 20KB ほどの山になる
        Restore("exit");
        if (wait) return true;
        // AU を閉じる時は待てないので、今すぐ全部送る
        FlushShows();
        return true;
    }

    /// <summary>戻しの残りがある (ホストが抜けるのを待たせる)</summary>
    internal static bool HasPendingShows => showQueue.Count > 0;

    /// <summary>戻しの残りが出るまでの秒数の見込み</summary>
    internal static float PendingShowSeconds()
    {
        if (showQueue.Count == 0) return 0f;
        var now = Time.realtimeSinceStartup;
        var wait = 0f;
        foreach (var cid in showQueue)
            if (relayAt.TryGetValue(cid, out var r)) wait = Math.Max(wait, InfoAlias.Gap - (now - r));
        return wait + ShowStepGap * showQueue.Count + 0.3f;
    }

    // ロビーへ戻った・部屋を作った時
    [PatchBundle(PatchBundles.Core)]
    [HarmonyPatch(typeof(LobbyBehaviour), nameof(LobbyBehaviour.Start))]
    static class LobbyPatch
    {
        public static void Postfix()
        {
            starting = false;
            phase = Phase.None;
            reapplyAt.Clear();
            keepQueue.Clear();
            ClearLeaked();
            realSent.Clear();
            meetingStartedAt = -1f;
            showQueue.Clear();
            cosmeticDirty.Clear();
            // 試合の後のロビー戻りでは体が作り直され、本編の客は CheckName を送り直す。古い体の分は要らない
            settleAt.Clear();
            firstSeen.Clear();
            relayAt.Clear();
        }
    }

    // 会議: 投票欄ができるのを待ってから死亡扱いを送る
    [PatchBundle(PatchBundles.Core)]
    [HarmonyPatch(typeof(MeetingHud), nameof(MeetingHud.Start))]
    static class MeetingStartPatch
    {
        public static void Postfix()
        {
            meetingStartedAt = Time.realtimeSinceStartup;
            votingDone = false;
            realSent.Clear();
        }
    }

    // 投票の結果を送る前に本物へ戻す (結果・追放の画面と、その後の試合が本物の生死で動くように)
    [PatchBundle(PatchBundles.Core)]
    [HarmonyPatch(typeof(MeetingHud), nameof(MeetingHud.RpcVotingComplete))]
    static class VotingCompletePatch
    {
        public static void Prefix()
        {
            votingDone = true;
            if (phase == Phase.Meeting) Restore("voted");
        }
    }

    [PatchBundle(PatchBundles.Core)]
    [HarmonyPatch(typeof(MeetingHud), nameof(MeetingHud.OnDestroy))]
    static class MeetingEndPatch
    {
        public static void Postfix()
        {
            meetingStartedAt = -1f;
            if (phase == Phase.Meeting) Restore("meeting end");
        }
    }
}
