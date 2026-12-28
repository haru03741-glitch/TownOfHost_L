using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using HarmonyLib;
using TownOfHostL.SettingsUI;
using UnityEngine;
using static TownOfHostL.Translator;

namespace TownOfHostL.Modules;

public static class PresetAutoVote
{
    private const string Tag = "PresetAutoVote";
    private const float AfterVote = 10f;

    public static OptionItem Enable;
    public static OptionItem Wait;
    public static OptionItem MinPlayers;
    public static OptionItem EveryLobby;
    public static OptionItem VoteTime;

    private static readonly string PicksPath = Path.GetFullPath("./TOHL_DATA/votepresets.txt");
    private static List<string> picks;
    private static float startedAt, lastTick = -10f, heldUntil;
    private static bool lobbyDone, votedRoom, afterGame;
    private static int votedGame;

    public static int Seconds => Mathf.Max(10, VoteTime?.GetInt() ?? 30);
    public static bool Kept(string key) => key.StartsWith("PresetAutoVote", StringComparison.Ordinal) || key.StartsWith("PresetVoteTime", StringComparison.Ordinal) || MapPoll.Kept(key);

    public static void SetupCustomOption()
    {
        VoteTime = IntegerOptionItem.Create("PresetVoteTime", new(10, 300, 1), 30, TabGroup.ModMainSettings, false).KeepRule()
            .SetColor(Color.cyan)
            .SetValueFormat(OptionFormat.Seconds)
            .SetGameMode(CustomGameMode.All)
            .SetAnyMode();
        Enable = StringOptionItem.Create("PresetAutoVote", new string[] { "ColoredOff", "ColoredOn" }, 0, TabGroup.ModMainSettings, false)
            .SetColor(Color.cyan)
            .SetGameMode(CustomGameMode.All)
            .SetAnyMode();
        Wait = FloatOptionItem.Create("PresetAutoVoteWait", new(0.5f, 10f, 0.5f), 2f, TabGroup.ModMainSettings, false).SetParent(Enable)
            .SetValueFormat(OptionFormat.Minutes)
            .SetGameMode(CustomGameMode.All);
        MinPlayers = IntegerOptionItem.Create("PresetAutoVoteMinPlayers", new(1, 15, 1), 4, TabGroup.ModMainSettings, false).SetParent(Enable)
            .SetValueFormat(OptionFormat.Players)
            .SetGameMode(CustomGameMode.All);
        EveryLobby = StringOptionItem.Create("PresetAutoVoteEveryLobby", new string[] { "ColoredOff", "ColoredOn" }, 0, TabGroup.ModMainSettings, false).SetParent(Enable)
            .SetGameMode(CustomGameMode.All);
        MapPoll.SetupCustomOption();
    }

    public static IReadOnlyList<string> Picks
    {
        get
        {
            if (picks == null)
            {
                picks = new();
                try { if (File.Exists(PicksPath)) picks.AddRange(File.ReadAllLines(PicksPath).Select(l => l.Trim()).Where(l => l.Length > 0)); }
                catch (Exception e) { Logger.Warn($"自動投票のプリセットを読めません: {e.Message}", Tag); }
            }
            return picks.Where(PresetStore.Exists).ToList();
        }
    }

    public static void SetPicks(IEnumerable<string> names)
    {
        picks = names.ToList();
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(PicksPath));
            File.WriteAllLines(PicksPath, picks);
        }
        catch (Exception e) { Logger.Warn($"自動投票のプリセットを残せません: {e.Message}", Tag); }
    }

    private static bool Voting => LobbyPoll.Active && LobbyPoll.IsPresetVote;
    private static bool Pending => Enable != null && Enable.GetBool() && !Done && Time.time - lastTick < 1f;
    private static bool Done => lobbyDone || !EveryLobby.GetBool() && votedRoom && votedGame == AmongUsClient.Instance.GameId;
    private static float Elapsed => Time.realtimeSinceStartup - startedAt;
    private static float Left => Mathf.Max(0f, Wait.GetFloat() * 60f - Elapsed);
    public static bool WillVote => Pending && PlayerControl.AllPlayerControls.Count >= MinPlayers.GetInt();

    public static bool VotingNow => LobbyPoll.Active && LobbyPoll.Current != LobbyPoll.Kind.Question;
    public static bool HoldsStart()
    {
        if (VotingNow || WillVote || MapPoll.WillVote) heldUntil = Time.time + AfterVote;
        return Time.time < heldUntil;
    }
    public static float HoldLeft => VotingNow ? LobbyPoll.Remaining + AfterVote : WillVote ? Left + Seconds + AfterVote : MapPoll.WillVote ? MapPoll.Left + Seconds + AfterVote : Mathf.Max(0f, heldUntil - Time.time);

    public static string Line()
    {
        if (LobbyPoll.Active) return string.Format(GetString("PresetAutoVote.Voting"), Clock(LobbyPoll.Remaining));
        if (!Pending) return MapPoll.Line();
        int need = MinPlayers.GetInt() - PlayerControl.AllPlayerControls.Count;
        return need > 0 && Left <= 0f ? string.Format(GetString("PresetAutoVote.NeedPlayers"), need) : string.Format(GetString("PresetAutoVote.Remaining"), Clock(Left));
    }

    public static string Clock(float seconds) { int s = Mathf.CeilToInt(Mathf.Max(0f, seconds)); return $"{s / 60:00}:{s % 60:00}"; }

    private static void Tick()
    {
        lastTick = Time.time;
        if (Voting) MarkDone();
        if (!Enable.GetBool()) { startedAt = Time.realtimeSinceStartup; return; }
        if (Done) return;
        if (Left > 0f || LobbyPoll.Active || PlayerControl.AllPlayerControls.Count < MinPlayers.GetInt()) return;
        if (!GameStartManager.InstanceExists || GameStartManager.Instance.startState != GameStartManager.StartingStates.NotStarting) return;
        MarkDone();
        Logger.Info($"部屋で {Elapsed:0} 秒たったので、プリセットの投票を始める", Tag);
        StartVote();
        PresetPage.RefreshFromOutside();
    }

    public static void StartVote()
    {
        var chosen = Picks.Where(n => PackNeeds.MissingOf(n).Length == 0).ToList();
        LobbyPoll.StartPresetVote(null, chosen.Count >= 2 ? chosen : null);
    }

    private static void MarkDone()
    {
        lobbyDone = votedRoom = true;
        votedGame = AmongUsClient.Instance.GameId;
    }

    [HarmonyPatch(typeof(AmongUsClient), nameof(AmongUsClient.OnGameEnd))]
    [TownOfHostL.Core.Modes.PatchBundle(TownOfHostL.Core.Modes.PatchBundles.Core)]
    static class GameEndPatch
    {
        public static void Postfix() => afterGame = true;
    }

    [HarmonyPatch(typeof(LobbyBehaviour), nameof(LobbyBehaviour.Start))]
    [TownOfHostL.Core.Modes.PatchBundle(TownOfHostL.Core.Modes.PatchBundles.Core)]
    static class LobbyStartPatch
    {
        public static void Postfix()
        {
            MapPoll.OnLobby(newRoom: !afterGame);
            if (!afterGame) votedRoom = false;
            afterGame = lobbyDone = false;
            heldUntil = 0f;
            startedAt = Time.realtimeSinceStartup;
        }
    }

    [HarmonyPatch(typeof(LobbyBehaviour), nameof(LobbyBehaviour.Update))]
    [TownOfHostL.Core.Modes.PatchBundle(TownOfHostL.Core.Modes.PatchBundles.Host)]
    static class LobbyUpdatePatch
    {
        public static void Postfix()
        {
            if (!AmongUsClient.Instance.AmHost || Enable == null) return;
            Tick();
            MapPoll.Tick();
        }
    }
}
