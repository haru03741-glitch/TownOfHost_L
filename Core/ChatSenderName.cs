using System;

using TownOfHostL;

namespace TownOfHostL.Core;

public static class ChatSenderName
{
    private static int resendToken;

    public const int PacketLimit = 990;
    private const int Overhead = 110;
    private const int DeadHostInfo = 300;
    private const int MinBody = 300;

    public static PlayerControl Sender()
    {
        var host = PlayerControl.LocalPlayer;
        if (host == null || host.Data == null || !host.Data.IsDead || !GameStates.IsInGame) return host;
        PlayerControl best = null;
        foreach (var pc in Main.AllPlayerControls)
        {
            if (pc == null || pc.AmOwner || pc.Data == null || pc.Data.IsDead || pc.Data.Disconnected) continue;
            if (best == null || pc.PlayerId < best.PlayerId) best = pc;
        }
        return best ?? host;
    }

    public static int BodyBudget(PlayerControl sender)
    {
        if (sender == null || sender.Data == null) return MinBody;
        int budget = PacketLimit - Overhead - System.Text.Encoding.UTF8.GetByteCount(RestoreFor(sender) ?? "");
        var host = PlayerControl.LocalPlayer;
        if (GameStates.IsInGame && (sender.Data.IsDead || (host != null && host.Data != null && host.Data.IsDead))) budget -= DeadHostInfo;
        return Math.Max(budget, MinBody);
    }

    public static void CheckPacket(Hazel.MessageWriter stream, string tag)
    {
        if (stream != null && stream.Length > PacketLimit)
            Logger.Warn($"チャットのパケットが {stream.Length} バイトで上限 {PacketLimit} を超えています", tag);
    }

    public static string RestoreFor(PlayerControl sender, PlayerControl seer = null)
    {
        if (!GameStates.IsInGame) return sender.Data.PlayerName;
        if (!sender.Data.IsDead && GameDataSerializePatch.SharedNameOverride.TryGetValue(sender.PlayerId, out var shared)) return shared;
        if (GameStates.IsMeeting) return sender.GetRealName(isMeeting: true) + CoLog.SentTag(sender.PlayerId);
        var name = Main.AllPlayerNames.TryGetValue(sender.PlayerId, out var realName) ? realName : sender.Data.PlayerName;
        if (Main.CheckShapeshift.TryGetValue(sender.PlayerId, out var shifted) && shifted
            && Main.ShapeshiftTarget.TryGetValue(sender.PlayerId, out var shiftTo) && shiftTo != sender.PlayerId
            && Main.AllPlayerNames.TryGetValue(shiftTo, out var shiftName))
            name = shiftName;
        if (NameParts.HideSeenName(false)) name = $"<size=0%>{name}</size>";
        if (seer != null && !seer.AmOwner && Main.LastNotifyNames != null
            && Main.LastNotifyNames.TryGetValue((sender.PlayerId, seer.PlayerId), out var shown) && shown != null
            && System.Text.Encoding.UTF8.GetByteCount(shown) <= Math.Max(System.Text.Encoding.UTF8.GetByteCount(name ?? ""), ShownNameSlack))
            return shown;
        return name;
    }
    private const int ShownNameSlack = 32;

    public static bool SplitsBroadcast()
        => GameStates.IsInGame && !GameStates.IsMeeting && MushroomMixupUpdateSystemPatch.HidesNamesForAnyone;

    public static void Restored(PlayerControl sender, string name, int clientId)
    {
        if (!GameStates.IsInGame || Main.LastNotifyNames == null) return;
        foreach (var seer in Main.AllPlayerControls)
        {
            if (seer.AmOwner) continue;
            if (clientId != -1 && seer.GetClientId() != clientId) continue;
            Main.LastNotifyNames[(sender.PlayerId, seer.PlayerId)] = name;
        }
        int token = ++resendToken;
        float wait = Math.Max(Main.MessageWait.Value, 0.1f) + 0.3f;
        _ = new LateTask(() =>
        {
            if (token != resendToken || !GameStates.IsInGame) return;
            Utils.NotifyRoles();
        }, wait, "ChatSenderNameResend");
    }
}
