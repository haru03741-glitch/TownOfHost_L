// The blank push-out is based on ChatManager.ClearChat / SendPreviousMessagesToAll of https://github.com/waffle-ful/Aeterna-End-K-not
// and https://github.com/Gurge44/EndlessHostRoles Patches/ChatControlPatch.cs (base from https://github.com/Rabek009/MoreGamemodes Modules/Utils.cs) (GPL-3.0).
// The push-out after the ejection screen is based on HasMessageDuringEjectionScreen of https://github.com/Gurge44/EndlessHostRoles Patches/ExilePatch.cs (GPL-3.0)
using System.Collections.Generic;
using System.Text;
using TownOfHostL.Attributes;

using static TownOfHostL.Translator;

namespace TownOfHostL.Modules;

/// <summary>
/// 見せたくない書き込みを、大きな空白の 1 通でチャット欄から押し出す (ホストだけ)。押し出した後に、それまでの普通の会話を
/// 1 通にまとめて送り直す (押し出すと前の会話も画面の上へ消えるので)。
/// 書き込みそのものを消す手段は無い (頭の上の吹き出しも残る)。本当に隠せるのは /cmd を付けて送った時だけ。
/// 送るのは本編のチャットの送信 1 回ずつを送信待ちの列に積む形で、1 フレームに何通も送らない
/// (公式サーバーは同じフレームのチャットの送信が多いと Hacking として切断する)
/// </summary>
public static class ChatPushOut
{
    private const string Blank = "<size=32767>.";
    // 送り直すのは新しい方から 20 件・1 件 300 文字 (TOHL 入りの客の入力の上限) まで。
    // まとめはバイト数で何通かに割れても、送信待ちの列を 1 通ずつ通る
    private const int MaxHistory = 20;
    private const int MaxLength = 300;
    private static readonly List<(byte id, string text)> history = new();

    // 追放の画面の間に、生きている扱いの人の書き込みが届いたか。追放される人は画面が終わるまで生きている扱いなので、
    // 投票が終わった後の書き込みが生きている人のチャット欄に残る。試合に戻ってから押し出して見えなくする。
    // 死んだ人の書き込みは本編が死んだ人にしか見せないので数えない
    private static bool chattedDuringExile;
    private const float ExilePushOutDelay = 3f;

    // 一時的に幽霊になっている人 (TempGhost) は、本編では生きている扱いのまま幽霊のチャット欄を持つので、
    // 試合中の書き込みが生きている人のチャット欄に残り、次の会議で見える。試合中に押し出しても客のチャット欄に残らないので
    // (2026-11-26 実機)、次の会議の始まりに押し出す
    private static bool pushOutAtMeeting;

    [GameModuleInitializer]
    public static void Reset()
    {
        history.Clear();
        chattedDuringExile = false;
        pushOutAtMeeting = false;
    }

    /// <summary>客の書き込みが届いた時に呼ぶ (ホストだけ)。追放の画面の間なら覚えておく</summary>
    public static void NoteChat(PlayerControl player)
    {
        if (player == null || player.AmOwner || !AmongUsClient.Instance.AmHost) return;
        if (ExileController.Instance != null && player.Data != null && !player.Data.IsDead && player.IsAlive()) chattedDuringExile = true;
        // バイタルで生きているように見せている死者も、嘘を受けた人の画面では生きている扱いなので書き込みが残る
        if (GameStates.IsInTask && !pushOutAtMeeting && (TempGhost.IsGhost(player) || Net.VitalsMask.ShowsChatOf(player.PlayerId)))
        {
            Logger.Info($"{player.GetNameWithRole()} の試合中の書き込みを、次の会議の始まりに押し出す", "ChatPushOut");
            pushOutAtMeeting = true;
        }
    }

    /// <summary>会議の始まりに呼ぶ (ホストだけ)。試合中に残った書き込みがあれば、会議の知らせより前に押し出す</summary>
    public static void OnMeetingStart()
    {
        if (!pushOutAtMeeting || !AmongUsClient.Instance.AmHost) return;
        pushOutAtMeeting = false;
        PushOut(resend: false);
    }

    /// <summary>追放の画面が終わって試合に戻った時に呼ぶ (ホストだけ)</summary>
    public static void AfterExile()
    {
        if (!chattedDuringExile || !AmongUsClient.Instance.AmHost) return;
        chattedDuringExile = false;
        _ = new LateTask(() =>
        {
            if (!GameStates.IsInGame || GameStates.IsMeeting) return;
            Logger.Info("追放の画面の間の書き込みを押し出します", "ChatPushOut");
            PushOut(resend: false);
        }, ExilePushOutDelay, "ChatPushOutAfterExile");
    }

    /// <summary>
    /// チャットを送り直しの控えに入れる (ホストだけ)。コマンドは入れない。
    /// 試合中は会議の間の、生きている人の書き込みだけ (死んだ人の会話を生きている人へ送り直さない)
    /// </summary>
    public static void Record(PlayerControl player, string text)
    {
        if (player == null || string.IsNullOrWhiteSpace(text) || !AmongUsClient.Instance.AmHost) return;
        text = text.Trim();
        if (text.StartsWith('/')) return;
        if (InMatch && (!GameStates.IsMeeting || !player.IsAlive() || ExileController.Instance != null)) return;
        if (text.Length > MaxLength) text = text[..MaxLength] + "…";
        history.Add((player.PlayerId, text));
        if (history.Count > MaxHistory) history.RemoveAt(0);
    }

    /// <summary>
    /// 試合中か。本編のかくれんぼの試合では IsInGame が立たないので、本編の状態でも見る
    /// (見ないと、かくれんぼの試合中の死んだ人の発言をロビーと同じに扱って控え、全員へ送り直してしまう)
    /// </summary>
    private static bool InMatch => GameStates.IsInGame
        || (AmongUsClient.Instance && AmongUsClient.Instance.IsGameStarted && ShipStatus.Instance);

    private const float HiddenCommandInterval = 3f;
    private static float hiddenPushedAt = float.NegativeInfinity;
    /// <summary>
    /// 見せたくないコマンドを /cmd 無しで送られた時の押し出し。全員に見える発言 (ロビー・会議中の生きた人) の時だけ、
    /// 3 秒に 1 回まで押し出す (連打で全員のチャット欄を消し続け、送信の列を埋めないように)。
    /// only を渡したら、その人たちのチャット欄だけを押し出す (他の人の画面には元から出ていない時)
    /// </summary>
    public static void PushOutForHiddenCommand(PlayerControl sender, IReadOnlyList<byte> only = null)
    {
        // 設定「コマンドを打った時にチャットを押し出す」が切ってあれば、コマンド隠しが ON の場面でも押し出さない
        // (押し出しは Mod の無い人のチャット欄を流してしまうので、ホストが止められるように)
        if (!HamoExperimental.CommandPushOut) return;
        // タスクターンのチャットが ON なら、タスク中の生きた人の発言も全員に見える
        bool visibleToAll = !InMatch || ((GameStates.IsMeeting || (TaskTurnChat.IsOn && GameStates.IsInTask)) && sender != null && sender.IsAlive());
        if (!visibleToAll) return;
        if (only != null && only.Count == 0) return;
        float now = UnityEngine.Time.realtimeSinceStartup;
        if (now - hiddenPushedAt < HiddenCommandInterval) return;
        hiddenPushedAt = now;
        if (only == null) PushOut();
        else foreach (var id in only) PushOut(sendTo: id);
    }

    /// <summary>止めている書き込み (初手会議のチャット無効化) を押し出す。控えの会話は送り直さない (送り直すと止めた書き込みが見える)。間隔は見せたくないコマンドと同じ</summary>
    public static void PushOutBlocked(PlayerControl sender)
    {
        if (!(GameStates.IsMeeting && sender != null && sender.IsAlive())) return;
        float now = UnityEngine.Time.realtimeSinceStartup;
        if (now - hiddenPushedAt < HiddenCommandInterval) return;
        hiddenPushedAt = now;
        PushOut(resend: false);
    }

    /// <summary>チャット欄を大きな空白で押し出し、resend なら控えの会話を送り直す (sendTo を省くと全員)</summary>
    public static void PushOut(bool resend = true, byte sendTo = byte.MaxValue)
    {
        if (!AmongUsClient.Instance.AmHost) return;
        // 設定「チャットを白紙で押し出す」が切ってあれば、どの場面 (コマンド・ミュート・追放の画面の間・初手会議・会議の始まりなど) でも押し出さない。
        // 前はコマンドの時だけ設定を見ていたので、OFF でも他の場面で客のチャット欄が白紙で流れた
        if (!HamoExperimental.CommandPushOut)
        {
            Logger.Info($"押し出しの設定が OFF なので、チャットを押し出しません (宛先 {sendTo})", "ChatPushOut");
            return;
        }
        Logger.Info($"チャットを空白で押し出します (宛先 {sendTo})", "ChatPushOut");
        // 続けて押し出させても、送信待ちに同じ空白・同じまとめがあれば重ねて積まない (Utils.EnqueueMessage)
        Utils.SendRawChat(Blank, sendTo);
        if (!resend || history.Count == 0) return;
        var sb = new StringBuilder();
        foreach (var (id, text) in history)
        {
            var pc = Utils.GetPlayerById(id);
            if (pc == null || pc.Data == null) continue;
            var name = pc.GetPlainName() ?? pc.Data.PlayerName;
            sb.Append(Utils.ColorString(Palette.PlayerColors[pc.Data.DefaultOutfit.ColorId], Escape(name)))
                .Append(": ").Append(Escape(text)).Append('\n');
        }
        if (sb.Length == 0) return;
        // 何通かに割れても、続きの字の大きさを 1 通目とそろえる
        // 見出しに目印 (見えない link) を付け、Mod を入れた人の画面では出さない (押し出されていないので、同じ会話が 2 回出る)
        Utils.SendMessageAutoSplit(sb.ToString().TrimEnd('\n'), true, $"<color=#aaaaff><link=\"{Marker}\">{GetString("ChatPushOut.Title")}</link></color>", sendTo, formatTag: "");
    }

    // 押し出しの送り直しの見出しの目印
    private const string Marker = "tohl-po";

    /// <summary>押し出しの空白か、送り直しのまとめか (名前の欄か本文のどちらかに入っている)</summary>
    public static bool IsPushOutText(string s)
        => s != null && (s.Contains("<size=32767>", System.StringComparison.Ordinal) || s.Contains(Marker, System.StringComparison.Ordinal));

    /// <summary>人が打った文や名前の &lt; &gt; を全角にする (装飾を混ぜて、ホストのお知らせに見える偽の表示を作れないように)</summary>
    public static string Escape(string s) => s.Replace('<', '＜').Replace('>', '＞');
}

/// <summary>
/// 押し出しの空白と送り直しのまとめは、Mod を入れた人 (ホストも) の画面には出さない。
/// Mod を入れた人は他の人のコマンドを手元で隠すので押し出す必要が無く、出すと空白の大きな字が描けずに
/// 名前も本文も無い白い吹き出しが並ぶ (2026-12-13 の画面)
/// </summary>
[HarmonyLib.HarmonyPatch(typeof(ChatController), nameof(ChatController.AddChat))]
[TownOfHostL.Core.Modes.PatchBundle(TownOfHostL.Core.Modes.PatchBundles.Core)]
static class ChatPushOutHidePatch
{
    [HarmonyLib.HarmonyPriority(HarmonyLib.Priority.First)]
    public static bool Prefix([HarmonyLib.HarmonyArgument(0)] PlayerControl sourcePlayer, [HarmonyLib.HarmonyArgument(1)] string chatText)
    {
        try { return !(ChatPushOut.IsPushOutText(chatText) || ChatPushOut.IsPushOutText(sourcePlayer?.Data?.PlayerName)); }
        catch { return true; }
    }
}
