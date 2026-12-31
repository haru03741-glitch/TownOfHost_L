using HarmonyLib;
using TMPro;
using UnityEngine;
using static TownOfHostL.Translator;

namespace TownOfHostL.Modules;

/// <remarks>
/// 結果画面の秒読みは EndlessHostRoles (Gurge44/EndlessHostRoles Patches/EndGameManagerPatch.cs AutoPlayAgain) を、
/// NextGame の再試行と、開始前に人数と外見が落ち着くのを待つ条件は TownOfHost-hamo
/// (rar006/TownOfHost-hamo@f7b00a9e Patches/AutoReturnToRoomPatch.cs・AutoStartWhenTimerLowPatch.cs) を元にした。
/// </remarks>
// 本編のかくれんぼで TOHL が休んでいる間も動かす (通常モードの束に置くと、かくれんぼの部屋では戻らず始まらない)
[TownOfHostL.Core.Modes.PatchBundle(TownOfHostL.Core.Modes.PatchBundles.Core)]
public static class AutoProgress
{
    public static OptionItem ReturnToLobby;
    public static OptionItem ReturnToLobbyDelay;
    public static OptionItem AutoStart;
    public static OptionItem AutoStartWait;
    public static OptionItem AutoStartMinPlayers;
    public static OptionItem AutoStartFullWait;

    public static void SetupCustomOption()
    {
        ReturnToLobby = StringOptionItem.Create("AutoReturnToLobby", new string[] { "ColoredOff", "ColoredOn" }, 0, TabGroup.ModMainSettings, false)
            .SetColor(Color.cyan)
            .SetGameMode(CustomGameMode.All)
            .SetAnyMode();
        ReturnToLobbyDelay = IntegerOptionItem.Create("AutoReturnToLobbyDelay", new(3, 30, 1), 5, TabGroup.ModMainSettings, false).SetParent(ReturnToLobby)
            .SetValueFormat(OptionFormat.Seconds)
            .SetGameMode(CustomGameMode.All);
        AutoRehost.SetupEveryGamesOption(ReturnToLobby);
        PresetAutoVote.SetupCustomOption();
        AutoStart = StringOptionItem.Create("AutoStartGame", new string[] { "ColoredOff", "ColoredOn" }, 0, TabGroup.ModMainSettings, false)
            .SetColor(Color.cyan)
            .SetGameMode(CustomGameMode.All)
            .SetAnyMode();
        AutoStartWait = IntegerOptionItem.Create("AutoStartWait", new(30, 600, 10), 180, TabGroup.ModMainSettings, false).SetParent(AutoStart)
            .SetValueFormat(OptionFormat.Seconds)
            .SetGameMode(CustomGameMode.All);
        AutoStartMinPlayers = IntegerOptionItem.Create("AutoStartMinPlayers", new(4, 15, 1), 4, TabGroup.ModMainSettings, false).SetParent(AutoStart)
            .SetValueFormat(OptionFormat.Players)
            .SetGameMode(CustomGameMode.All);
        AutoStartFullWait = IntegerOptionItem.Create("AutoStartFullWait", new(10, 600, 10), 30, TabGroup.ModMainSettings, false).SetParent(AutoStart)
            .SetValueFormat(OptionFormat.Seconds)
            .SetGameMode(CustomGameMode.All);
    }


    const int MaxNextGameAttempts = 3;
    static int returnGeneration;
    static TextMeshPro countdownText;

    [HarmonyPatch(typeof(EndGameManager), nameof(EndGameManager.ShowButtons))]
    static class EndGameShowButtonsPatch
    {
        public static void Postfix(EndGameManager __instance)
        {
            if (AmongUsClient.Instance.AmHost ? !ReturnToLobby.GetBool() : !Main.GuestAutoReturn.Value) return;
            var generation = ++returnGeneration;
            Countdown(__instance, generation, ReturnToLobbyDelay.GetInt());
        }
    }

    static bool AlreadyLeaving => !AmongUsClient.Instance.AmHost && AmongUsClient.Instance.GameState != InnerNet.InnerNetClient.GameStates.Ended;

    static void Countdown(EndGameManager manager, int generation, int seconds)
    {
        if (generation != returnGeneration || manager == null || GameStates.IsLobby || AlreadyLeaving) { ClearText(); return; }
        if (countdownText == null)
        {
            var go = new GameObject("AutoReturnCountdown");
            go.transform.SetParent(manager.transform, false);
            go.transform.localPosition = new(0f, -0.9f, -10f);
            countdownText = go.AddComponent<TextMeshPro>();
            countdownText.alignment = TextAlignmentOptions.Center;
            countdownText.fontSize = 3f;
            countdownText.color = Color.white;
        }
        if (countdownText != null) countdownText.text = string.Format(GetString("AutoReturnCountdown"), seconds);
        if (seconds > 0)
        {
            _ = new LateTask(() => Countdown(manager, generation, seconds - 1), 1f, "AutoReturnToLobby", true);
            return;
        }
        ClearText();
        if (AmongUsClient.Instance.AmHost && AutoRehost.DueAfterGame() && AutoRehost.RehostNow($"{AutoRehost.EveryGames.GetInt()} 試合ごとの作り直し")) return;
        TryNextGame(manager, generation, 1);
    }

    static void TryNextGame(EndGameManager manager, int generation, int attempt)
    {
        if (generation != returnGeneration || AlreadyLeaving || GameStates.IsLobby || manager == null) return;
        var nav = manager.Navigation;
        if (nav == null) return;
        try
        {
            nav.NextGame();
        }
        catch (System.Exception ex)
        {
            if (attempt >= MaxNextGameAttempts)
            {
                Logger.Error($"NextGame が {MaxNextGameAttempts} 回とも失敗した: {ex}", "AutoReturnToLobby");
                return;
            }
            Logger.Warn($"NextGame が失敗した ({attempt}/{MaxNextGameAttempts})。3 秒後にやり直す: {ex.Message}", "AutoReturnToLobby");
            _ = new LateTask(() => TryNextGame(manager, generation, attempt + 1), 3f, "AutoReturnToLobby.Retry", true);
        }
    }

    static void ClearText()
    {
        if (countdownText != null) Object.Destroy(countdownText.gameObject);
        countdownText = null;
    }

    const float JoinSettleSeconds = 5f;
    static float enteredAt;
    static int lastPlayerCount;
    static int lastGameId;
    static float countChangedAt;
    const float JoinWaitSeconds = 20f;
    static float joiningSince = -1f;
    static bool toldTeam;
    static float lastLimit = -1f;

    static float Now => Time.realtimeSinceStartup;
    static float StartLeft => Mathf.Max(0f, Mathf.Max(PresetAutoVote.HoldLeft, Mathf.Max(lastLimit - (Now - enteredAt), JoinSettleSeconds - (Now - countChangedAt))));
    static int NeedPlayers => AutoStartMinPlayers.GetInt() - PlayerControl.AllPlayerControls.Count;

    public static float? AutoStartRemaining
    {
        get
        {
            if (GameStartManager.InstanceExists && GameStartManager.Instance.startState == GameStartManager.StartingStates.Countdown)
                return GameStartManager.Instance.countDownTimer;
            if (AutoStart == null || !AutoStart.GetBool() || lastLimit < 0f) return null;
            return NeedPlayers > 0 ? null : StartLeft;
        }
    }

    public static string AutoStartLine()
    {
        if (AutoStart == null || !AutoStart.GetBool() || lastLimit < 0f) return null;
        if (GameStartManager.InstanceExists && GameStartManager.Instance.startState != GameStartManager.StartingStates.NotStarting) return null;
        int need = NeedPlayers;
        if (need > 0) return string.Format(GetString("AutoStart.NeedPlayers"), need);
        int left = Mathf.CeilToInt(StartLeft);
        return string.Format(GetString("AutoStart.Remaining"), $"{left / 60:00}:{left % 60:00}");
    }

    [HarmonyPatch(typeof(LobbyBehaviour), nameof(LobbyBehaviour.Start))]
    static class LobbyStartPatch
    {
        public static void Postfix()
        {
            Restart();
        }
    }

    static void Restart()
    {
        enteredAt = countChangedAt = Now;
        lastPlayerCount = 0;
        toldTeam = false;
        joiningSince = -1f;
    }

    [HarmonyPatch(typeof(LobbyBehaviour), nameof(LobbyBehaviour.Update))]
    static class LobbyUpdatePatch
    {
        public static void Postfix()
        {
            if (!AmongUsClient.Instance.AmHost) return;
            var gameId = AmongUsClient.Instance.GameId;
            if (gameId != lastGameId)
            {
                lastGameId = gameId;
                Restart();
            }
            if (!AutoStart.GetBool())
            {
                enteredAt = Now;
                return;
            }
            var count = PlayerControl.AllPlayerControls.Count;
            if (count != lastPlayerCount)
            {
                lastPlayerCount = count;
                countChangedAt = Now;
            }

            var hns = TownOfHostL.Core.VanillaHideAndSeek.IsSuspended;
            var max = hns ? GameOptionsManager.Instance?.currentHideNSeekGameOptions?.MaxPlayers : Main.NormalOptions?.MaxPlayers;
            var full = max != null && count >= max;
            var limit = full ? Mathf.Min(AutoStartFullWait.GetInt(), AutoStartWait.GetInt()) : AutoStartWait.GetInt();
            lastLimit = limit;
            if (PresetAutoVote.HoldsStart() || StartLeft > 0f || !IsReadyToStart(count)) return;
            if (!hns && SuddenDeath.MissingTeam)
            {
                if (!toldTeam) Utils.SendMessage(GetString("SuddendeathLobbyError"));
                toldTeam = true;
                return;
            }

            enteredAt = Now;
            Logger.Info($"ロビーで {limit} 秒経ち {count} 人が揃ったので始める", "AutoStart");
            if (!GameStartManager.InstanceExists) return;
            var gsm = GameStartManager.Instance;
            if (!hns && !GameStartManagerPatch.GameStartManagerBeginGamePatch.PrepareStart()) return;
            RoomRules.WarnNotAgreed();
            gsm.countDownTimer = 0f;
            gsm.startState = GameStartManager.StartingStates.Countdown;
        }
    }


    static bool IsReadyToStart(int count)
    {
        if (count < AutoStartMinPlayers.GetInt()) return false;
        if (!GameStartManager.InstanceExists) return false;
        var gsm = GameStartManager.Instance;
        if (gsm == null || gsm.startState != GameStartManager.StartingStates.NotStarting) return false;
        bool joining = false;
        foreach (var client in AmongUsClient.Instance.allClients)
            if (client != null && client.Character == null) joining = true;
        if (!joining) joiningSince = -1f;
        else
        {
            if (joiningSince < 0f) joiningSince = Now;
            if (Now - joiningSince < JoinWaitSeconds) return false;
        }
        foreach (var pc in PlayerControl.AllPlayerControls)
        {
            if (pc == null || pc.Data == null || pc.Data.Disconnected) return false;
            if (pc.Data.DefaultOutfit == null || pc.Data.DefaultOutfit.ColorId < 0) return false;
        }
        return true;
    }
}
