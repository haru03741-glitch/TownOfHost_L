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
/// 本編のチャット欄は「送り主が死亡で、自分が生存」の時だけ書き込みを出さない (ChatController.AddChat)。
/// そこで本編の客ごとに「本人 (とホスト) 以外は死亡」の PlayerInfo をその客にだけ送り、客同士の書き込みをホストにだけ届ける。
/// ホストはコマンドでない書き込みと定型文を、宛先ごとに「その間だけ送り主を生存」にして送り直す (送り主の見た目のまま出る)。
///
/// 本編の機械語で確かめたこと (2026-12-05):
/// ・死んだ人の体は PlayerControl.FixedUpdate が毎フレーム隠すが、その人の役職 (Data.Role) が無い時はこの処理を飛ばす。
///   ロビーでは、ない役職の番号の SetRole を送って客の画面の役職の物を消し、体を見えるままにする (幽霊の見た目にはなる。PlayerPhysics.HandleAnimation は役職を見ない)
/// ・会議の投票欄の死亡 (AmDead) は MeetingHud の生成 (PopulateButtons) の時にしか決まらない。投票を押す時は欄の印と自分の生死しか見ないので、
///   欄ができた後に死亡扱いを送れば投票は壊れない。会議では体は見えないので役職はそのまま。PlayerInfo を送ると名前が本名に戻るので、見えていた名前を送り直す
/// ・客は MeetingHud の生成 (InnerNetClient.CoHandleSpawn) で部品の非同期の読み込みを待ち、その間に届いた PlayerInfo は先に当たる
///   (届いたデータは 1 件ずつ別のコルーチンで処理される)。読み込みの遅い端末 (試合の最初の会議など) では、欄ができる前に死亡扱いが届くと
///   欄が死亡のまま作られ、会議の終わりまで直らない。なので会議の始まりから十分に待ってから送る。待つ間に打たれたコマンドは押し出しで隠す
/// ・吹き出しは表示のたびに (ChatBubble.OnEnable) その時の生死で描き直すので、隠しの間にチャットを開き直すと、他の人の吹き出しは幽霊の見た目 (帽子が透ける) になる
/// 試合が始まる前 (開始のカウントダウン)・投票の結果の前に、本物へ戻す。TOHL 入りの客には死亡扱いを送らない (手元で他の人のコマンドを隠す: ChatCommands.AddChatPatch)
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
    // SendAllStreamedObjects の中 (全員への配りの最中)
    static bool inStream;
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
    // 本編に無い役職の番号 (客の画面の役職の物を消す)
    const ushort NoRole = 200;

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
            if (Options.ExperimentalMode?.GetBool() != true) return false;
            if (GameStates.IsMeeting) return Options.HideMeetingCommands?.GetBool() == true;
            return GameStates.IsLobby && Options.HideLobbyCommands?.GetBool() == true;
        }
    }

    static Phase Wanted()
    {
        if (!AmongUsClient.Instance || !AmongUsClient.Instance.AmHost || !PlayerControl.LocalPlayer || !GameData.Instance) return Phase.None;
        // 試験的設定の中の項目なので、試験的設定が OFF なら何もしない
        if (Options.ExperimentalMode?.GetBool() != true) return Phase.None;
        if (Options.HideLobbyCommands?.GetBool() == true
            && AmongUsClient.Instance.GameState == InnerNetClient.GameStates.Joined
            && GameStates.IsLobby && !starting && !GameStates.IsFreePlay) return Phase.Lobby;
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
        var want = Wanted();
        if (phase != Phase.None && want != phase) Restore("off");
        if (want == Phase.None) { reapplyAt.Clear(); keepQueue.Clear(); ClearLeaked(); return; }
        var now = Time.realtimeSinceStartup;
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
        if (writing || phase == Phase.None || data == null || data.IsDead) return;
        if (PlayerControl.LocalPlayer && data.PlayerId == PlayerControl.LocalPlayer.PlayerId) return;
        leaked.Add(data.PlayerId);
        if (leakAt < 0f) leakAt = Time.realtimeSinceStartup + 1f;
    }

    /// <summary>嘘を送る相手 (本編の客。会議では生きている人だけ。死んだ人の画面には元から全部出る)</summary>
    static bool IsTarget(PlayerControl pc, Phase p)
        => IsClient(pc) && !realSent.Contains(pc.GetClientId()) && (p == Phase.Lobby || pc.Data != null && !pc.Data.IsDead);

    /// <summary>target の画面で死亡扱いにする人</summary>
    static bool Hides(NetworkedPlayerInfo data, PlayerControl target, Phase p)
        => data != null && !data.Disconnected && data.PlayerId != target.PlayerId && data.PlayerId != PlayerControl.LocalPlayer.PlayerId
            && data.Object && (p == Phase.Lobby || !data.IsDead);

    static void Apply(Phase p)
    {
        var sent = 0;
        foreach (var target in Main.AllPlayerControls)
            if (IsClient(target) && ApplyTo(target, p)) sent++;
        if (phase != p) Logger.Info($"コマンド隠し ({p}): {sent} 人の画面で他の人を死亡扱いにした", Tag);
        phase = p;
    }

    /// <summary>1 人の客へ死亡扱いを送る。only があればその人たちの分だけ。送ったら true</summary>
    static bool ApplyTo(PlayerControl target, Phase p, HashSet<byte> only = null)
    {
        if (target.IsModClient())
        {
            if (realSent.Add(target.GetClientId()) && p == Phase.Lobby && phase == Phase.Lobby) SendReal(target, p);
            return false;
        }
        if (!IsTarget(target, p)) return false;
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
            if (p == Phase.Lobby) WriteRole(writer, data.Object, NoRole);
            else WriteShownName(writer, data.Object, target);
            written++;
        }
        // 隠す相手がいない (ホストと本人だけ) 時は空の電文を送らない
        if (written == 0) { writer.Recycle(); return false; }
        Finish(writer);
        return true;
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
                if (IsClient(target) && !realSent.Contains(target.GetClientId())) SendReal(target, p);
        realSent.Clear();
        Logger.Info($"コマンド隠し ({p}): 本物へ戻した ({why})", Tag);
    }

    /// <summary>1 人の客へ、他の全員の本物の PlayerInfo (ロビーでは役職の物も・会議では見えていた名前も) を送る</summary>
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
            if (data.Object && data.PlayerId != PlayerControl.LocalPlayer.PlayerId)
            {
                if (p == Phase.Lobby) WriteRole(writer, data.Object, (ushort)data.RoleType);
                else if (p == Phase.Meeting) WriteShownName(writer, data.Object, target);
            }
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
    /// 隠しが効かずに sender の書き込みがそのまま見える本編の客 (会議で死んでいる人。死んだ人の画面には生きている人の書き込みが全部出る)。
    /// 見せたくないコマンドは、この人たちのチャット欄だけを押し出す
    /// </summary>
    public static List<byte> UnshieldedViewers(PlayerControl sender)
    {
        var list = new List<byte>();
        if (phase != Phase.Meeting) return list;
        foreach (var pc in Main.AllPlayerControls)
            if (IsClient(pc) && pc != sender && !pc.IsModClient() && pc.Data != null && pc.Data.IsDead) list.Add(pc.PlayerId);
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

    /// <summary>
    /// ロビーで全員への PlayerInfo の配り (名前・色などが変わった時) を、本人には本物・他の本編の客には死亡扱いで送り分ける。
    /// そのまま配ると、受けた客の画面でその人が生き返り、書き込みが見えてしまう。送り分けたら true
    /// (会議中は TOHL が全員への配りを止めているので要らない)
    /// </summary>
    public static bool TrySplitBroadcast(NetworkedPlayerInfo data)
    {
        if (phase != Phase.Lobby || writing || !inStream || data == null || data.DirtyBits == 0) return false;
        if (!AmongUsClient.Instance.AmHost || data.PlayerId == PlayerControl.LocalPlayer.PlayerId) return false;
        var sent = 0;
        foreach (var target in Main.AllPlayerControls)
        {
            if (!IsClient(target)) continue;
            var writer = Begin(target);
            if (writer == null) continue;
            var hide = target.PlayerId != data.PlayerId && !realSent.Contains(target.GetClientId());
            WriteData(writer, data, dead: hide || data.IsDead);
            Finish(writer);
            sent++;
        }
        return sent > 0;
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

    [PatchBundle(PatchBundles.Core)]
    [HarmonyPatch(typeof(InnerNetClient), nameof(InnerNetClient.SendAllStreamedObjects))]
    static class StreamPatch
    {
        public static void Prefix() => inStream = true;
        public static void Postfix() => inStream = false;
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
    [PatchBundle(PatchBundles.Core)]
    [HarmonyPatch(typeof(GameStartManager), nameof(GameStartManager.BeginGame))]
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
        public static void Postfix() => starting = false;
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
        }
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
