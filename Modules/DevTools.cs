using TownOfHostL.Roles.Core;
using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using TownOfHostL.Core;
using TownOfHostL.Core.Modes;

namespace TownOfHostL.Modules;

public static class LogFile
{
    private static string fallbackPath => $"{Environment.CurrentDirectory}/BepInEx/LogOutput.log";

    private static BepInEx.Logging.DiskLogListener FindListener()
        => BepInEx.Logging.Logger.Listeners.OfType<BepInEx.Logging.DiskLogListener>().FirstOrDefault();

    public static string BepInExPath
    {
        get
        {
            try
            {
                var writer = FindListener()?.LogWriter;
                if (writer != null && writer is not StreamWriter)
                    writer = writer.GetType().GetField("_out", BindingFlags.NonPublic | BindingFlags.Instance)?.GetValue(writer) as TextWriter ?? writer;
                if (writer is StreamWriter { BaseStream: FileStream fs }) return fs.Name;
            }
            catch { }
            return fallbackPath;
        }
    }

    public static string CurrentPath => LogStore.CurrentPath ?? BepInExPath;

    public static void Flush()
    {
        Logger.FlushSuppressedExceptions();
        try { FindListener()?.LogWriter?.Flush(); }
        catch (Exception ex) { Logger.Warn($"ログの Flush に失敗: {ex.Message}", "LogFile"); }
        LogStore.Flush(wait: true);
    }

    public static long Position
    {
        get
        {
            if (LogStore.CurrentPath != null) return LogStore.Position;
            try { return new FileInfo(BepInExPath).Length; }
            catch { return 0; }
        }
    }

    public static void CopyTail(long offset, string destPath, string header)
    {
        Flush();
        using var src = new FileStream(CurrentPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        if (offset < 0 || offset > src.Length) offset = 0;
        src.Seek(offset, SeekOrigin.Begin);
        using var dst = new FileStream(destPath, FileMode.CreateNew, FileAccess.Write);
        if (!string.IsNullOrEmpty(header))
        {
            var headerBytes = new UTF8Encoding(false).GetBytes(header);
            dst.Write(headerBytes, 0, headerBytes.Length);
        }
        src.CopyTo(dst);
    }
}

public static class GameLogMark
{
    public static int SessionId { get; private set; }
    public static long Offset { get; private set; } = -1;
    public static DateTime StartedAt { get; private set; }

    internal static void Mark(int sessionId)
    {
        SessionId = sessionId;
        Offset = LogFile.Position;
        StartedAt = DateTime.Now;
    }

    public static bool Dump()
    {
        if (Offset < 0) return false;
        var folder = Utils.GetLogFolder();
        string t = DateTime.Now.ToString("yyyy-MM-dd_HH.mm.ss");
        string stem = $"{folder.FullName}/TownOfHost-v{Main.PluginVersion}-{t}-game{SessionId}";
        string path = $"{stem}.log";
        for (int n = 2; File.Exists(path); n++) path = $"{stem}-{n}.log";
        string header =
            $"# TownOfHost_L v{Main.PluginVersion} ({ThisAssembly.Git.Branch}@{ThisAssembly.Git.Commit})\n" +
            $"# 試合 #{SessionId} の開始 ({StartedAt:yyyy-MM-dd HH:mm:ss}) から {DateTime.Now:HH:mm:ss} まで\n";
        LogFile.CopyTail(Offset, path, header);
        Utils.OpenDirectory(path);
        return true;
    }
}

public static class DevCommands
{
    private static void Reply(ChatCommandContext c, string text)
    {
        if (c.Chat != null) HostNote.Post(text);
    }

    private static bool RequireDeveloper(ChatCommandContext c)
    {
        if (DebugModeManager.AmDebugger) return true;
        Reply(c, "開発者向けのコマンドです (デバッグビルドかデバッグキーの認証が要ります)");
        return false;
    }

    public static void Dump(ChatCommandContext c)
    {
        if (c.Arg(1) is "game" or "g")
        {
            try
            {
                if (!GameLogMark.Dump()) Reply(c, "まだ試合をしていないので、切り出せるログがありません");
                else Reply(c, $"試合 #{GameLogMark.SessionId} のログを保存しました");
            }
            catch (Exception ex)
            {
                Logger.Exception(ex, "DevCommands");
                Reply(c, $"ログの保存に失敗しました: {ex.Message}");
            }
            return;
        }
        Utils.DumpLog();
    }

    public static void LogCommand(ChatCommandContext c)
    {
        if (!RequireDeveloper(c)) return;
        string sub = c.Arg(1);
        switch (sub.ToLowerInvariant())
        {
            case "":
            case "list":
                Reply(c,
                    $"止めているタグ: {(Logger.disableList.Count == 0 ? "なし" : string.Join(", ", Logger.disableList.OrderBy(t => t, StringComparer.Ordinal)))}\n" +
                    $"画面にも出すタグ: {(Logger.sendToGameList.Count == 0 ? "なし" : string.Join(", ", Logger.sendToGameList))}\n" +
                    $"呼び出し元の表示 (detail): {(Logger.isDetail ? "ON" : "OFF")} / 全ログを画面にも (ingame): {(Logger.isAlsoInGame ? "ON" : "OFF")}\n" +
                    "使い方: /log <タグ> on|off|game ・ /log detail ・ /log ingame");
                return;
            case "detail":
                Logger.isDetail = !Logger.isDetail;
                Reply(c, $"呼び出し元の表示: {(Logger.isDetail ? "ON" : "OFF")}");
                return;
            case "ingame":
                Logger.isAlsoInGame = !Logger.isAlsoInGame;
                Reply(c, $"全ログを画面にも出す: {(Logger.isAlsoInGame ? "ON" : "OFF")}");
                return;
        }
        string tag = Logger.disableList.FirstOrDefault(t => string.Equals(t, sub, StringComparison.OrdinalIgnoreCase)) ?? sub;
        switch (c.Arg(2).ToLowerInvariant())
        {
            case "on":
                Logger.SetTagEnabled(tag, true);
                Reply(c, $"{tag}: 出す");
                break;
            case "off":
                Logger.SetTagEnabled(tag, false);
                Reply(c, $"{tag}: 止める (次の起動にも残ります)");
                break;
            case "game":
                Logger.SetTagEnabled(tag, true, toGame: true);
                Reply(c, $"{tag}: 出して、画面にも表示する");
                break;
            default:
                Reply(c, $"{tag}: {(Logger.IsTagEnabled(tag) ? "出している" : "止めている")}\n使い方: /log {tag} on|off|game");
                break;
        }
    }

    public static void DevCommand(ChatCommandContext c)
    {
        if (!RequireDeveloper(c)) return;
        switch (c.Arg(1).ToLowerInvariant())
        {
            case "state":
            case "s":
                Logger.Info(BuildStateDump(), "DevState", escapeCRLF: false);
                Reply(c, "今の状態をログ (タグ DevState) に書きました");
                break;
            case "compat":
                Logger.Info(Platform.CompatSelfTest.Run(), "DevCompat", escapeCRLF: false);
                Reply(c, "機種ごとの代わりの部品の確かめをログ (タグ DevCompat) に書きました");
                break;
            case "revive":
                {
                    if (!byte.TryParse(c.Arg(2), out var reviveId) || Utils.GetPlayerById(reviveId) == null)
                    {
                        Reply(c, "/dev revive <PlayerId> : 死んだ人を生き返らせる (ID は /dev state で見る)");
                        break;
                    }
                    Revive.Request(reviveId);
                    Reply(c, $"{reviveId} の復活を予約しました (安全な時に行います)");
                    break;
                }
            default:
                Reply(c, "/dev state : 全員の役職・生死・タスク・位置などをログへ書く\n/dev revive <PlayerId> : 死んだ人を生き返らせる\n/dev compat : 機種ごとの代わりの部品を確かめてログへ書く");
                break;
        }
    }

    public static string BuildStateDump()
    {
        var sb = new StringBuilder(1024);
        var client = AmongUsClient.Instance;
        string phase = !GameStates.IsInGame ? (GameStates.IsLobby ? "ロビー" : "試合外") : GameStates.IsMeeting ? "会議" : "タスク中";
        sb.Append("---- 状態 ----\n");
        sb.Append($"フェーズ: {phase} / 試合: {(GameSession.Current != null ? $"#{GameSession.Current.Id}" : "なし")} / モード: {ModeCatalog.Current.GetType().Name}");
        if (Main.NormalOptions != null) sb.Append($" / マップ: {GameMap.Current}");
        sb.Append($" / ホスト: {client?.AmHost} / 通信: {client?.NetworkMode}\n");
        if (GameStates.IsInGame && Main.IntroEndTime != DateTime.MinValue)
            sb.Append($"イントロ後の経過: {(DateTime.Now - Main.IntroEndTime).TotalSeconds:F0} 秒\n");

        foreach (var pc in Main.AllPlayerControls)
        {
            if (pc == null) continue;
            var data = pc.Data;
            var cd = pc.GetClient();
            var state = PlayerState.GetByPlayerId(pc.PlayerId);
            sb.Append($"{pc.PlayerId,2} {Net.NetTrace.Plain(data?.PlayerName)} cid:{cd?.Id.ToString() ?? "-"} {cd?.PlatformData?.Platform.ToString() ?? "-"} 色:{data?.DefaultOutfit?.ColorId}");
            if (state != null)
            {
                sb.Append($" 役職:{state.GetNowMainRole().Key()}");
                if (state.SubRoles.Count > 0) sb.Append($"+{string.Join("+", state.SubRoles)}");
                if (state.IsDead)
                {
                    sb.Append($" 死亡:{state.DeathReason.Key()}");
                    byte killer = state.GetRealKiller();
                    if (killer != byte.MaxValue) sb.Append($"(by {killer})");
                }
                var task = state.taskState;
                if (task != null && task.hasTasks) sb.Append($" タスク:{task.CompletedTasksCount}/{task.AllTasksCount}");
            }
            if (data != null)
            {
                if (data.IsDead) sb.Append(" [Data.IsDead]");
                if (data.Disconnected) sb.Append(" [切断]");
                sb.Append($" 本編役職:{data.RoleType}");
            }
            if (GameStates.IsInGame)
            {
                var pos = pc.GetTruePosition();
                var room = pc.GetPlainShipRoom();
                sb.Append($" 位置:({pos.x:F2},{pos.y:F2}){(room != null ? $"@{room.RoomId}" : "")}");
            }
            sb.Append('\n');
        }
        sb.Append("--------------");
        return sb.ToString();
    }
}
