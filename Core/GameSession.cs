using System;
using HarmonyLib;
using InnerNet;

using TownOfHostL;

namespace TownOfHostL.Core;

[Modes.PatchBundle(Modes.PatchBundles.Core)]
public sealed class GameSession
{
    private static int nextId = 1;
    private static GameSession latest;

    public static GameSession Current { get; private set; }

    public int Id { get; }
    public DateTime StartedAt { get; }
    public bool IsFinished { get; private set; }
    public bool IsClosed { get; private set; }

    /// <summary>試合が閉じた時に呼ばれる。試合をまたいで残してはいけない状態を捨てる所。</summary>
    public static event Action<GameSession> Closed;

    private GameSession(int id)
    {
        Id = id;
        StartedAt = DateTime.Now;
    }

    internal static void Begin()
    {
        TownOfHostL.Modules.OptionSaver.Flush();
        CloseLatest("次の試合の開始");
        latest = Current = new GameSession(nextId++);
        TownOfHostL.Modules.GameLogMark.Mark(Current.Id);
        Log.Info("GameSession", $"#{Current.Id} 開始");
        TownOfHostL.Modules.Net.NetTrace.OnGameStart(Current.Id);
    }

    internal static void Finish()
    {
        if (Current == null) return;
        Current.IsFinished = true;
        Log.Info("GameSession", $"#{Current.Id} 終了");
        Current = null;
    }

    internal static void CloseLatest(string reason)
    {
        var session = latest;
        if (session == null || session.IsClosed) return;
        session.IsFinished = true;
        session.IsClosed = true;
        if (Current == session) Current = null;
        Log.Info("GameSession", $"#{session.Id} を閉じる ({reason})");
        TownOfHostL.Logger.FlushSuppressedExceptions();
        NotifyRolesQueue.Clear();
        NameRpcBatcher.Discard();
        try
        {
            Closed?.Invoke(session);
        }
        catch (Exception ex)
        {
            TownOfHostL.Logger.Exception(ex, "GameSession");
        }
    }

    [HarmonyPatch(typeof(AmongUsClient), nameof(AmongUsClient.CoStartGame))]
    private static class StartPatch
    {
        [HarmonyPriority(Priority.First)]
        public static void Postfix() => Begin();
    }

    [HarmonyPatch(typeof(AmongUsClient), nameof(AmongUsClient.OnGameEnd))]
    private static class EndPatch
    {
        [HarmonyPriority(Priority.Last)]
        public static void Postfix() => Finish();
    }

    [HarmonyPatch(typeof(LobbyBehaviour), nameof(LobbyBehaviour.Start))]
    private static class LobbyPatch
    {
        public static void Postfix() => CloseLatest("ロビーに戻った");
    }

    [HarmonyPatch(typeof(InnerNetClient), nameof(InnerNetClient.DisconnectInternal))]
    private static class DisconnectPatch
    {
        public static void Postfix()
        {
            CloseLatest("切断");
            NotifyRolesQueue.Clear();
            NameRpcBatcher.Discard();
        }
    }
}
