using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using UnityEngine;
using TownOfHostL.Attributes;
using TownOfHostL.Modules;
using TownOfHostL.Roles.Core;

namespace TownOfHostL;

/// <remarks>初回の会議は TownOfHost-K が元で、初回の会議のチャットの制限は TownOfHost-hamo が足した物 (どちらも TownOfHost-hamo 経由)。</remarks>
public static partial class Options
{
    public static OptionItem FirstTurnMeeting;
    public static OptionItem FirstTurnMeetingCantability;
    public static OptionItem FirstTurnMeetingChatBlock;
    public static bool firstturnmeeting;

    static void SetupFirstTurnMeetingOptions()
    {
        FirstTurnMeeting = BooleanOptionItem.Create("FirstTurnMeeting", false, TabGroup.ModMainSettings, false)
            .SetColorcode("#4fd6a7").SetTopic(OptionTopic.Meeting);
        FirstTurnMeetingCantability = BooleanOptionItem.Create("FirstTurnMeetingCantability", false, TabGroup.ModMainSettings, false)
            .SetParent(FirstTurnMeeting);
        FirstTurnMeetingChatBlock = new ChatBlockSecondsOptionItem("FirstTurnMeetingChatBlock", 0, TabGroup.ModMainSettings)
            .SetValueFormat(OptionFormat.Seconds)
            .SetParent(FirstTurnMeeting);
    }
}

public sealed class ChatBlockSecondsOptionItem : IntegerOptionItem
{
    public ChatBlockSecondsOptionItem(string name, int defaultValue, TabGroup tab)
        : base(name, defaultValue, tab, false, new(0, FirstMeetingChatBlock.UntilEnd, 1)) { }

    string Label(string normal)
    {
        var v = GetInt();
        if (v >= FirstMeetingChatBlock.UntilEnd) return Translator.GetString("FirstMeetingChatBlockUntilEndValue");
        if (v <= 0) return Translator.GetString("ColoredOff");
        return normal;
    }
    public override string GetString() => Label(base.GetString());
}

public static class FirstTurnMeeting
{
    const float Step = 0.25f;
    const float MaxWait = 15f;
    // 湧けない人を自動で戻している時に、待つのを延ばす上限 (戻しは約 10 秒かかる)
    const float MaxWaitRescue = 40f;
    public const float IntroGrace = 1.5f;

    public static bool InFirst => Options.firstturnmeeting && MeetingStates.First;
    public static bool BeforeFirstMeeting => Options.firstturnmeeting && MeetingStates.FirstMeeting && !GameStates.IsMeeting;
    public static bool CantAbilityNow => Options.firstturnmeeting && Options.FirstTurnMeetingCantability.GetBool() && MeetingStates.FirstMeeting;

    [GameModuleInitializer]
    public static void Init()
    {
        Options.firstturnmeeting = Options.FirstTurnMeeting.GetBool() && Options.CurrentGameMode == CustomGameMode.Standard;
        MeetingStates.First = true;
        FirstMeetingChatBlock.Reset();
    }

    public static bool AllowKill(MurderInfo info, CustomDeathReason reason)
    {
        if (!Options.firstturnmeeting || !MeetingStates.FirstMeeting) return true;
        Logger.Info($"{info.AppearanceKiller?.GetNameWithRole().RemoveHtmlTags()} が強制会議の前にキルしようとしたので止めた", "FirstTurnMeeting");
        return false;
    }

    public static void OnExileFinished()
    {
        MeetingStates.First = false;
    }

    public static void StartWhenSpawned(float waited)
    {
        if (!AmongUsClient.Instance.AmHost || GameStates.IsLobby || GameStates.IsMeeting || MeetingStates.MeetingCalled) return;
        if (!GameStates.IsInGame) return;
        // イントロの後に役職を出している人の終わりは 1 人ずつ送るので、全員分が済むまで待つ (今まとめて送ると 1 フレームに集中する)
        if (IntroRolePage.AnyPlanned && waited < MaxWait)
        {
            _ = new LateTask(() => StartWhenSpawned(waited + Step), Step, "");
            return;
        }
        // 会議の間は、役職を送っても暗転対策の見え方とぶつかる
        IntroSelfRole.ReleaseAll(false, withPages: true);
        // HasSpawned はホストのイントロの終わりに全員分立つので、エアシップでは湧き位置を選び終えたかも見る
        var waiting = Main.AllAlivePlayerControls.Where(pc => pc != null
            && (!(PlayerState.GetByPlayerId(pc.PlayerId)?.HasSpawned ?? true) || Revive.IsChoosingSpawn(pc))).ToList();
        var notSpawned = waiting.Count;
        // 湧けない人を戻している間は、会議を開かない (戻している途中や直後に会議が来ると、会議の間も画面が暗いまま残る)
        bool rescuing = Modules.Net.SpawnStuckWatch.Rescuing;
        if ((notSpawned > 0 || rescuing) && (waited < MaxWait || (rescuing && waited < MaxWaitRescue)))
        {
            // 誰を待っているかを 2 秒ごとに残す (画面が暗いままの人と、選ぶのが遅い人を後から見分ける)
            if (waited % 2f < Step)
                Logger.Info($"湧くのを待っている ({waited:0.0} 秒): {string.Join(", ", waiting.Select(pc => pc.GetRealName()))}", "FirstTurnMeeting");
            _ = new LateTask(() => StartWhenSpawned(waited + Step), Step, "");
            return;
        }
        if (notSpawned > 0) Logger.Warn($"湧いていない人が {notSpawned} 人いますが、{MaxWait} 秒待ったので 1 ターン目の会議を始めます", "FirstTurnMeeting");
        _ = new LateTask(() =>
        {
            // 待ちきれずに開く時は、湧き位置の選択を理由にさらに預けない (預けると、暗いままの人をもっと待たせる)
            if (notSpawned > 0) Modules.Revive.IgnoreSpawnSelectOnce = true;
            try { ReportDeadBodyPatch.ExReportDeadBody(PlayerControl.LocalPlayer, PlayerControl.LocalPlayer.Data, false, "Firstmeetinginfo", "#23dbc0"); }
            finally { Modules.Revive.IgnoreSpawnSelectOnce = false; }
        }, waited > 0f ? 0.5f : 0f, "FirstTurnMeeting");
    }

    [HarmonyPatch]
    [TownOfHostL.Core.Modes.PatchBundle(TownOfHostL.Core.Modes.PatchBundles.Standard)]
    static class IntroPatch
    {
        static System.Reflection.MethodBase TargetMethod() => TownOfHostL.Platform.IntroEndTarget.Method;
        public static void Postfix()
        {
            if (!GameStates.IsInGame || !AmongUsClient.Instance.AmHost || !Options.firstturnmeeting) return;
            _ = new LateTask(() => StartWhenSpawned(0f), IntroGrace + Main.LagTime, "FirstTurnMeeting.Start");
        }
    }
}

public static class FirstMeetingChatBlock
{
    public const int UntilEnd = 1000;
    static bool active;
    static float startedAt;
    static bool hiding;
    static int Seconds => Options.FirstTurnMeetingChatBlock?.GetInt() ?? 0;

    /// <summary>会議の途中で試合が終わった時に、止めている印を次の試合へ持ち越さない</summary>
    public static void Reset() { active = false; hiding = false; }

    /// <summary>
    /// ホストが本編の客の画面で他の全員を死亡扱いにしている間。この間に借りた人の名前で送る知らせは、
    /// 客の画面では死者の発言になって見えないので、宛先の本人の名前で送る (ChatCommandPatch.Send)
    /// </summary>
    public static bool HidingForVanilla => hiding;

    public static bool IsBlocking
        => active && GameStates.IsMeeting && (Seconds >= UntilEnd || Time.time - startedAt < Seconds);

    public static bool ShouldBlock(string text)
        => IsBlocking && !string.IsNullOrWhiteSpace(text) && !text.TrimStart().StartsWith("/");

    /// <summary>
    /// 本編の客の画面で他の全員を死亡扱いにする前 (投票欄ができるのを待つ間) に、止めたい書き込みを受けたら押し出す。
    /// 押し出したら true (送り直しの控えに入れない)
    /// </summary>
    public static bool PushOutBeforeHiding(PlayerControl sender, string text)
    {
        if (hiding || sender == null || sender.AmOwner || !ShouldBlock(text)) return false;
        ChatPushOut.PushOutBlocked(sender);
        return true;
    }

    static string Notice => Seconds >= UntilEnd
        ? Translator.GetString("FirstMeetingChatBlockedUntilEnd")
        : string.Format(Translator.GetString("FirstMeetingChatBlockedSeconds"), Seconds);

    public static void ShowLocalNotice()
    {
        try { HudManager.Instance?.Chat?.AddChat(PlayerControl.LocalPlayer, Notice); } catch { }
    }

    // ボイスチャットのツール (BetterCrewLink) と一緒に使う時は、客の画面で他の全員を死亡扱いにしない。
    // BetterCrewLink は会議中、生きている人に死んだ人の声を出さないので、最初の会議の声が全員聞こえなくなる。止めたい書き込みは押し出しで隠す
    static bool CanUseDeadTrick =>AmongUsClient.Instance != null && AmongUsClient.Instance.AmHost
        && !AntiBlackout.IsCached && !AntiBlackout.IsRevertPending && !Modules.Net.VoiceChatTools.Enabled;

    public static void HideOthersForVanilla()
    {
        if (!CanUseDeadTrick) return;
        var state = new Dictionary<byte, bool>();
        foreach (var p in Main.AllPlayerControls) if (p?.Data != null) state[p.PlayerId] = p.Data.IsDead;
        GameDataSerializePatch.SerializeMessageCount++;
        try
        {
            foreach (var pc in Main.AllAlivePlayerControls)
            {
                if (pc.PlayerId == PlayerControl.LocalPlayer.PlayerId || pc.IsModClient()) continue;
                // 会議を抜けた人は、追放の演出の締めで手元の頭数を見るので死亡扱いにしない (ReleaseForEscape)
                if (Modules.Net.MeetingEscape.HasEscaped(pc.PlayerId)) continue;
                foreach (var tg in Main.AllAlivePlayerControls)
                {
                    if (tg.PlayerId == PlayerControl.LocalPlayer.PlayerId) continue;
                    tg.Data.IsDead = true;
                }
                pc.Data.IsDead = false;
                ExtendedPlayerControl.RpcSyncAllNetworkedPlayer(pc.GetClientId());
            }
        }
        finally
        {
            GameDataSerializePatch.SerializeMessageCount--;
            foreach (var p in Main.AllPlayerControls)
                if (p?.Data != null && state.TryGetValue(p.PlayerId, out var dead)) p.Data.IsDead = dead;
        }
        hiding = true;
        ResendMeetingNames(0.3f);
        Logger.Info("初手会議のチャット無効化: 本編のプレイヤーの画面で他の全員を死亡扱いにした", "FirstMeetingChatBlock");
    }

    /// <summary>
    /// 会議を抜ける本編の客へ、他の人の本物の生死を送る。抜けた客は本人だけ先に追放の演出を終え、その締め (ExileController.WrapUp) で
    /// 手元の頭数を見る。他の全員が死亡扱いのままだと生きたキル役が 0 人で試合が終わったとみなし、操作と HUD を戻さずに画面が黒いまま残る
    /// </summary>
    public static void ReleaseForEscape(PlayerControl pc)
    {
        if (!hiding || pc == null || pc.IsModClient() || pc.GetClientId() < 0) return;
        if (!AmongUsClient.Instance.AmHost || AntiBlackout.IsCached || AntiBlackout.IsRevertPending) return;
        GameDataSerializePatch.SerializeMessageCount++;
        try { ExtendedPlayerControl.RpcSyncAllNetworkedPlayer(pc.GetClientId()); }
        finally { GameDataSerializePatch.SerializeMessageCount--; }
        Logger.Info($"初手会議のチャット無効化: 会議を抜ける {pc.GetRealName()} の画面を元に戻した", "FirstMeetingChatBlock");
    }

    static void RestoreForVanilla()
    {
        if (!hiding) return;
        hiding = false;
        if (!AmongUsClient.Instance.AmHost || !GameStates.IsMeeting) return;
        if (AntiBlackout.IsCached || AntiBlackout.IsRevertPending) return;
        // 会議中の PlayerInfo は GameDataSerializePatch が中身を書かずに捨てるので、送る間だけ数を立てる。
        // 立てないと空の情報が届き、客の画面で他の全員が死亡扱いのまま会議が終わるまで残っていた
        // (お互いの発言が見えず、投票もスキップしかできない。2026-12-05 の報告)
        GameDataSerializePatch.SerializeMessageCount++;
        try
        {
            foreach (var pc in Main.AllAlivePlayerControls)
            {
                if (pc.PlayerId == PlayerControl.LocalPlayer.PlayerId || pc.IsModClient()) continue;
                ExtendedPlayerControl.RpcSyncAllNetworkedPlayer(pc.GetClientId());
            }
        }
        finally { GameDataSerializePatch.SerializeMessageCount--; }
        ResendMeetingNames(0.3f);
        Utils.SendMessage(Translator.GetString("FirstMeetingChatUnblocked"));
        Logger.Info("初手会議のチャット無効化: 時間が来たので元に戻した", "FirstMeetingChatBlock");
    }

    public static void ResendMeetingNames(float delay)
        => _ = new LateTask(() =>
        {
            if (GameStates.IsMeeting && AmongUsClient.Instance != null && AmongUsClient.Instance.AmHost)
                Utils.NotifyRoles(isForMeeting: true, NoCache: true);
        }, delay, "FirstMeetingChatBlock.ResendNames");

    [HarmonyPatch(typeof(MeetingHud), nameof(MeetingHud.Start))]
    [TownOfHostL.Core.Modes.PatchBundle(TownOfHostL.Core.Modes.PatchBundles.Standard)]
    static class StartPatch
    {
        public static void Postfix()
        {
            active = FirstTurnMeeting.InFirst && MeetingStates.FirstMeeting && Seconds > 0;
            startedAt = Time.time;
            hiding = false;
            if (!active || AmongUsClient.Instance == null || !AmongUsClient.Instance.AmHost) return;
            // 本編の客の投票欄は、欄ができる前に死亡扱いが届くと死亡のまま作られ、投票がスキップしかできなくなる。欄ができるのを待ってから送る
            // (それまでに打たれた止めたい書き込みは、ホストが受けた時に空白で押し出す: PushOutBeforeHiding)
            _ = new LateTask(() => { if (IsBlocking) HideOthersForVanilla(); }, Modules.Net.ChatShield.MeetingDelay, "FirstMeetingChatBlock.Hide");
            _ = new LateTask(() => { if (GameStates.IsMeeting) Utils.SendMessage(Notice); }, 1.5f, "FirstMeetingChatBlock.Notice");
            if (Seconds < UntilEnd)
                _ = new LateTask(RestoreForVanilla, Seconds, "FirstMeetingChatBlock.Restore");
        }
    }

    [HarmonyPatch(typeof(MeetingHud), nameof(MeetingHud.OnDestroy))]
    [TownOfHostL.Core.Modes.PatchBundle(TownOfHostL.Core.Modes.PatchBundles.Standard)]
    static class EndPatch
    {
        public static void Postfix() { active = false; hiding = false; }
    }

    [HarmonyPatch(typeof(PlayerControl), nameof(PlayerControl.RpcSendChatNote))]
    [TownOfHostL.Core.Modes.PatchBundle(TownOfHostL.Core.Modes.PatchBundles.Standard)]
    static class RpcSendChatNotePatch
    {
        public static bool Prefix([HarmonyArgument(1)] ChatNoteTypes noteType)
            => !(noteType == ChatNoteTypes.DidVote && IsBlocking);
    }

    [HarmonyPatch(typeof(ChatController), nameof(ChatController.AddChatNote))]
    [TownOfHostL.Core.Modes.PatchBundle(TownOfHostL.Core.Modes.PatchBundles.Standard)]
    static class AddChatNotePatch
    {
        public static bool Prefix([HarmonyArgument(1)] ChatNoteTypes noteType)
            => !(noteType == ChatNoteTypes.DidVote && IsBlocking);
    }

    [HarmonyPatch(typeof(ChatController), nameof(ChatController.AddChat))]
    [TownOfHostL.Core.Modes.PatchBundle(TownOfHostL.Core.Modes.PatchBundles.Standard)]
    static class AddChatPatch
    {
        public static bool Prefix([HarmonyArgument(0)] PlayerControl sourcePlayer, [HarmonyArgument(1)] string chatText)
        {
            if (!IsBlocking || sourcePlayer == null) return true;
            if (sourcePlayer.PlayerId == PlayerControl.LocalPlayer.PlayerId) return true;
            // TOHL 入りの客の画面では、ホストの知らせ (止めている間の案内など) を隠さない
            if (sourcePlayer.OwnerId == AmongUsClient.Instance.HostId) return true;
            return !ShouldBlock(chatText);
        }
    }
}

public static partial class MeetingStates
{
    public static bool First = true;
}
