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
            if (!AmongUsClient.Instance.AmHost || !ReturnToLobby.GetBool()) return;
            var generation = ++returnGeneration;
            Countdown(__instance, generation, ReturnToLobbyDelay.GetInt());
        }
    }

    static void Countdown(EndGameManager manager, int generation, int seconds)
    {
        if (generation != returnGeneration || manager == null || GameStates.IsLobby) { ClearText(); return; }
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
        if (AutoRehost.DueAfterGame() && AutoRehost.RehostNow($"{AutoRehost.EveryGames.GetInt()} 試合ごとの作り直し")) return;
        TryNextGame(manager, generation, 1);
    }

    static void TryNextGame(EndGameManager manager, int generation, int attempt)
    {
        if (generation != returnGeneration || !AmongUsClient.Instance.AmHost || GameStates.IsLobby || manager == null) return;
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
    static float lobbyTimer;
    static int lastPlayerCount;
    static int lastGameId;
    static float countChangedAt;

    public static float LobbySeconds => lobbyTimer;
    static float lastLimit = -1f;

    public static float? AutoStartRemaining
    {
        get
        {
            if (GameStartManager.InstanceExists && GameStartManager.Instance.startState == GameStartManager.StartingStates.Countdown)
                return GameStartManager.Instance.countDownTimer;
            if (AutoStart == null || !AutoStart.GetBool() || lastLimit < 0f) return null;
            return Mathf.Max(0f, lastLimit - lobbyTimer);
        }
    }

    public static string AutoStartLine()
    {
        if (AutoStart == null || !AutoStart.GetBool() || lastLimit < 0f) return null;
        if (GameStartManager.InstanceExists && GameStartManager.Instance.startState != GameStartManager.StartingStates.NotStarting) return null;
        int need = AutoStartMinPlayers.GetInt() - PlayerControl.AllPlayerControls.Count;
        if (need > 0) return string.Format(GetString("AutoStart.NeedPlayers"), need);
        int left = Mathf.CeilToInt(Mathf.Max(PresetAutoVote.HoldLeft, lastLimit - lobbyTimer));
        return string.Format(GetString("AutoStart.Remaining"), $"{left / 60:00}:{left % 60:00}");
    }

    [HarmonyPatch(typeof(LobbyBehaviour), nameof(LobbyBehaviour.Start))]
    static class LobbyStartPatch
    {
        public static void Postfix()
        {
            lobbyTimer = 0f;
            lastPlayerCount = 0;
            countChangedAt = Time.time;
        }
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
                lobbyTimer = 0f;
                lastPlayerCount = 0;
                countChangedAt = Time.time;
            }
            if (!AutoStart.GetBool())
            {
                lobbyTimer = 0f;
                return;
            }
            var count = PlayerControl.AllPlayerControls.Count;
            if (count != lastPlayerCount)
            {
                lastPlayerCount = count;
                countChangedAt = Time.time;
            }
            lobbyTimer += Time.deltaTime;

            var hns = TownOfHostL.Core.VanillaHideAndSeek.IsSuspended;
            var max = hns ? GameOptionsManager.Instance?.currentHideNSeekGameOptions?.MaxPlayers : Main.NormalOptions?.MaxPlayers;
            var full = max != null && count >= max;
            var limit = full ? Mathf.Min(AutoStartFullWait.GetInt(), AutoStartWait.GetInt()) : AutoStartWait.GetInt();
            lastLimit = limit;
            if (PresetAutoVote.HoldsStart() || lobbyTimer < limit || !IsReadyToStart(count)) return;

            lobbyTimer = 0f;
            Logger.Info($"ロビーで {limit} 秒経ち {count} 人が揃ったので始める", "AutoStart");
            if (!GameStartManager.InstanceExists) return;
            var gsm = GameStartManager.Instance;
            if (!hns && !GameStartManagerPatch.GameStartManagerBeginGamePatch.PrepareStart()) return;
            gsm.countDownTimer = 5f;
            gsm.startState = GameStartManager.StartingStates.Countdown;
            autoCountdown = true;
        }
    }


    static bool autoCountdown;
    static bool inLeaveOrUpdate;

    [HarmonyPatch(typeof(AmongUsClient), nameof(AmongUsClient.OnPlayerLeft))]
    static class PlayerLeftGuardPatch
    {
        public static void Prefix() => inLeaveOrUpdate = true;
        public static System.Exception Finalizer(System.Exception __exception) { inLeaveOrUpdate = false; return __exception; }
    }

    [HarmonyPatch(typeof(GameStartManager), nameof(GameStartManager.Update))]
    static class StartManagerUpdateGuardPatch
    {
        public static void Prefix(GameStartManager __instance)
        {
            if (autoCountdown && __instance && __instance.startState == GameStartManager.StartingStates.NotStarting) autoCountdown = false;
            inLeaveOrUpdate = true;
        }
        public static System.Exception Finalizer(System.Exception __exception) { inLeaveOrUpdate = false; return __exception; }
    }

    [HarmonyPatch(typeof(GameStartManager), nameof(GameStartManager.ResetStartState))]
    static class KeepAutoCountdownPatch
    {
        [HarmonyPriority(Priority.First)]
        public static bool Prefix(GameStartManager __instance)
        {
            if (!autoCountdown || !inLeaveOrUpdate || !AmongUsClient.Instance || !AmongUsClient.Instance.AmHost) return true;
            if (!__instance || __instance.startState != GameStartManager.StartingStates.Countdown || !AutoStart.GetBool()) return true;
            int alive = 0;
            foreach (var pc in PlayerControl.AllPlayerControls)
                if (pc && pc.Data != null && !pc.Data.Disconnected) alive++;
            if (alive - 1 < AutoStartMinPlayers.GetInt())
            {
                autoCountdown = false;
                return true;
            }
            Logger.Info($"自動スタートの秒読み中に人が抜けたが、{alive} 人いるので秒読みを続ける", "AutoStart");
            return false;
        }
    }

    static bool IsReadyToStart(int count)
    {
        if (count < AutoStartMinPlayers.GetInt()) return false;
        if (Time.time - countChangedAt < JoinSettleSeconds) return false;
        if (!GameStartManager.InstanceExists) return false;
        var gsm = GameStartManager.Instance;
        if (gsm == null || gsm.startState != GameStartManager.StartingStates.NotStarting) return false;
        foreach (var pc in PlayerControl.AllPlayerControls)
        {
            if (pc == null || pc.Data == null || pc.Data.Disconnected) return false;
            if (pc.Data.DefaultOutfit == null || pc.Data.DefaultOutfit.ColorId < 0) return false;
        }
        return true;
    }
}
