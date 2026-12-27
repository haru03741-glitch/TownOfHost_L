// The blank push-out is based on ChatManager.ClearChat / SendPreviousMessagesToAll of https://github.com/waffle-ful/Aeterna-End-K-not
// and https://github.com/Gurge44/EndlessHostRoles Patches/ChatControlPatch.cs (base from https://github.com/Rabek009/MoreGamemodes Modules/Utils.cs) (GPL-3.0).
// The push-out after the ejection screen is based on HasMessageDuringEjectionScreen of https://github.com/Gurge44/EndlessHostRoles Patches/ExilePatch.cs (GPL-3.0)
using System.Collections.Generic;
using System.Text;
using TownOfHostL.Attributes;

using static TownOfHostL.Translator;

namespace TownOfHostL.Modules;

public static class ChatPushOut
{
    private const string Blank = "<size=32767>.";
    private const int MaxHistory = 20;
    private const int MaxLength = 300;
    private static readonly List<(byte id, string text)> history = new();

    private static bool chattedDuringExile;
    private const float ExilePushOutDelay = 3f;

    private static bool pushOutAtMeeting;

    [GameModuleInitializer]
    public static void Reset()
    {
        history.Clear();
        chattedDuringExile = false;
        pushOutAtMeeting = false;
    }

    public static void NoteChat(PlayerControl player)
    {
        if (player == null || player.AmOwner || !AmongUsClient.Instance.AmHost) return;
        if (ExileController.Instance != null && player.Data != null && !player.Data.IsDead && player.IsAlive()) chattedDuringExile = true;
        if (GameStates.IsInTask && !pushOutAtMeeting && (TempGhost.IsGhost(player) || Net.VitalsMask.ShowsChatOf(player.PlayerId)))
        {
            Logger.Info($"{player.GetNameWithRole()} の試合中の書き込みを、次の会議の始まりに押し出す", "ChatPushOut");
            pushOutAtMeeting = true;
        }
    }

    public static void OnMeetingStart()
    {
        if (!pushOutAtMeeting || !AmongUsClient.Instance.AmHost) return;
        pushOutAtMeeting = false;
        PushOut(resend: false);
    }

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

    private static bool InMatch => GameStates.IsInGame
        || (AmongUsClient.Instance && AmongUsClient.Instance.IsGameStarted && ShipStatus.Instance);

    private const float HiddenCommandInterval = 3f;
    private static float hiddenPushedAt = float.NegativeInfinity;
    public static void PushOutForHiddenCommand(PlayerControl sender, IReadOnlyList<byte> only = null)
    {
        if (!HamoExperimental.CommandPushOut) return;
        bool visibleToAll = !InMatch || ((GameStates.IsMeeting || (TaskTurnChat.IsOn && GameStates.IsInTask)) && sender != null && sender.IsAlive());
        if (!visibleToAll) return;
        if (only != null && only.Count == 0) return;
        float now = UnityEngine.Time.realtimeSinceStartup;
        if (now - hiddenPushedAt < HiddenCommandInterval) return;
        hiddenPushedAt = now;
        if (only == null) PushOut();
        else foreach (var id in only) PushOut(sendTo: id);
    }

    public static void PushOutBlocked(PlayerControl sender)
    {
        if (!(GameStates.IsMeeting && sender != null && sender.IsAlive())) return;
        float now = UnityEngine.Time.realtimeSinceStartup;
        if (now - hiddenPushedAt < HiddenCommandInterval) return;
        hiddenPushedAt = now;
        PushOut(resend: false);
    }

    public static void PushOut(bool resend = true, byte sendTo = byte.MaxValue)
    {
        if (!AmongUsClient.Instance.AmHost) return;
        if (!HamoExperimental.CommandPushOut)
        {
            Logger.Info($"押し出しの設定が OFF なので、チャットを押し出しません (宛先 {sendTo})", "ChatPushOut");
            return;
        }
        Logger.Info($"チャットを空白で押し出します (宛先 {sendTo})", "ChatPushOut");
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
        Utils.SendMessageAutoSplit(sb.ToString().TrimEnd('\n'), true, $"<color=#aaaaff><link=\"{Marker}\">{GetString("ChatPushOut.Title")}</link></color>", sendTo, formatTag: "");
    }

    private const string Marker = "tohl-po";

    public static bool IsPushOutText(string s)
        => s != null && (s.Contains("<size=32767>", System.StringComparison.Ordinal) || s.Contains(Marker, System.StringComparison.Ordinal));

    public static string Escape(string s) => s.Replace('<', '＜').Replace('>', '＞');
}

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
