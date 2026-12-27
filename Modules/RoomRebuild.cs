using UnityEngine;
using static TownOfHostL.Translator;

namespace TownOfHostL.Modules;

/// <summary>
/// /rehost (/立て直し): ホストかモデレーターが、今の部屋を閉じて同じ設定で立て直す。
/// 全員に知らせてから数え始め、その間は /rehost c でやめられる。作り直しそのものは <see cref="AutoRehost.RehostNow"/> に任せる。
/// 前の部屋の人は自動では移れないので、新しい部屋のコードを Discord (/webhook の送り先) へ送る設定も持つ
/// </summary>
public static class RoomRebuild
{
    const int DefaultWait = 10, MinWait = 3, MaxWait = 60;

    /// <summary>作り直した部屋のコードを Discord へ送る (自動の作り直しの時も)</summary>
    public static OptionItem SendCode;

    public static void SetupCustomOption()
    {
        SendCode = StringOptionItem.Create("RehostSendCode", new string[] { "ColoredOff", "ColoredOn" }, 0, TabGroup.ModMainSettings, false)
            .SetColor(Color.cyan)
            .SetGameMode(CustomGameMode.All)
            .SetAnyMode();
    }

    static int seq;
    static bool counting;
    static int gameId;
    static bool fromLobby;

    public static void Command(ChatCommandContext c)
    {
        var by = c.Player;
        bool host = by == null || by.AmOwner;
        void Reply(string text)
        {
            HostNote.Post(text);
            if (!host) Utils.SendMessageAutoSplit(text, true, sendTo: by.PlayerId);
        }
        var arg = c.Arg(1).ToLowerInvariant();
        var running = counting && SameRoom();
        if (arg is "c" or "cancel" or "中止")
        {
            if (!running) { Reply(GetString("RoomRebuild.NotCounting")); return; }
            Stop();
            Logger.Info($"立て直しをやめた (打った人: {by?.GetRealName()})", "RoomRebuild");
            Utils.SendMessage(GetString("RoomRebuild.Cancelled"));
            return;
        }
        if (running) { Reply(GetString("RoomRebuild.Already")); return; }
        if (!GameStates.IsOnlineGame) { Reply(GetString("RoomRebuild.OnlineOnly")); return; }
        if (AutoRehost.Pending) { Reply(GetString("RoomRebuild.Already")); return; }

        int wait = int.TryParse(arg, out var sec) ? Mathf.Clamp(sec, MinWait, MaxWait) : DefaultWait;
        counting = true;
        gameId = AmongUsClient.Instance.GameId;
        fromLobby = GameStates.IsLobby;
        // 開始のカウントダウンの途中なら止める (数えている間に試合が始まると、作り直しが試合の頭に重なる)
        if (fromLobby && GameStates.IsCountDown && GameStartManager.InstanceExists) GameStartManager.Instance.ResetStartState();
        Logger.Info($"{wait} 秒後に部屋を立て直す (打った人: {by?.GetRealName()})", "RoomRebuild");
        Utils.SendMessage(string.Format(GetString(AmongUsClient.Instance.IsGamePublic ? "RoomRebuild.NoticePublic" : "RoomRebuild.NoticePrivate"), wait));
        int mine = ++seq;
        _ = new LateTask(() => Go(mine, by), wait, "RoomRebuild", true);
    }

    static bool SameRoom() => AmongUsClient.Instance && AmongUsClient.Instance.AmHost && AmongUsClient.Instance.GameId == gameId;

    static void Stop()
    {
        counting = false;
        seq++;
    }

    static void Go(int mine, PlayerControl by)
    {
        if (mine != seq || !counting) return;
        counting = false;
        // 数えている間に部屋が変わった・試合が始まった時はやめる
        if (!SameRoom() || (fromLobby && !GameStates.IsLobby)) return;
        if (!AutoRehost.RehostNow("コマンドから")) HostNote.Post(GetString("RoomRebuild.Failed"));
    }

    /// <summary>新しい部屋に落ち着いた時に <see cref="AutoRehost"/> から呼ぶ</summary>
    public static void OnRebuilt()
    {
        if (SendCode?.GetBool() != true || !DiscordWebhook.HasUrl) return;
        DiscordWebhook.PostText(string.Format(GetString("RoomRebuild.CodeMessage"), InnerNet.GameCode.IntToGameName(AmongUsClient.Instance.GameId)));
    }
}
