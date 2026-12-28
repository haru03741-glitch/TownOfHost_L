using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using TownOfHostL.SettingsUI;
using TownOfHostL.Modules.Streaming;
using UnityEngine;
using static TownOfHostL.Translator;

namespace TownOfHostL.Modules;

public static class MapPoll
{
    private const string Prefix = "MapAutoVote";

    public static OptionItem Enable;
    public static OptionItem Wait, MinPlayers, EveryLobby;
    private static readonly OptionItem[] include = new OptionItem[MapVote.Maps.Length];
    public static IReadOnlyList<OptionItem> Include => include;
    public static bool Included(int i) => include[i].GetValue() != 0;
    public static string NameAt(int i) => NameOf(MapVote.Maps[i].MapId);

    private static readonly List<byte> choices = new();
    private static byte? decided;
    private static float startedAt, lastTick = -10f;
    private static bool lobbyDone, votedRoom;

    public static bool Decided => decided.HasValue;
    public static bool Kept(string key) => key.StartsWith(Prefix, StringComparison.Ordinal);

    public static void SetupCustomOption()
    {
        Enable = StringOptionItem.Create(Prefix, new string[] { "ColoredOff", "ColoredOn" }, 0, TabGroup.ModMainSettings, false)
            .SetColor(Color.cyan)
            .SetGameMode(CustomGameMode.All)
            .SetAnyMode();
        Wait = FloatOptionItem.Create(Prefix + "Wait", new(0.5f, 10f, 0.5f), 1f, TabGroup.ModMainSettings, false).SetParent(Enable)
            .SetValueFormat(OptionFormat.Minutes)
            .SetGameMode(CustomGameMode.All);
        MinPlayers = IntegerOptionItem.Create(Prefix + "MinPlayers", new(1, 15, 1), 4, TabGroup.ModMainSettings, false).SetParent(Enable)
            .SetValueFormat(OptionFormat.Players)
            .SetGameMode(CustomGameMode.All);
        EveryLobby = StringOptionItem.Create(Prefix + "EveryLobby", new string[] { "ColoredOff", "ColoredOn" }, 1, TabGroup.ModMainSettings, false).SetParent(Enable)
            .SetGameMode(CustomGameMode.All);
        for (var i = 0; i < include.Length; i++)
            include[i] = StringOptionItem.Create($"{Prefix}Map{MapVote.Maps[i].MapId}", new string[] { "ColoredOff", "ColoredOn" }, 1, TabGroup.ModMainSettings, false).SetParent(Enable)
                .SetGameMode(CustomGameMode.All);
    }

    private static string NameOf(byte id) => GetString($"MapPoll.Map{id}");

    private static List<byte> Picks()
        => Enumerable.Range(0, include.Length).Where(Included).Select(i => MapVote.Maps[i].MapId).ToList();

    public static void Command(ChatCommandContext c)
    {
        var words = string.Join(' ', c.Args.Skip(1)).Normalize(NormalizationForm.FormKC).ToLowerInvariant()
            .Split(new[] { ' ', '.', ',', '、', '・' }, StringSplitOptions.RemoveEmptyEntries);
        var maps = new List<byte>();
        foreach (var w in words)
        {
            var hit = Array.FindIndex(MapVote.Maps, m => m.Words.Contains(w) || NameOf(m.MapId).ToLowerInvariant() == w);
            if (hit < 0) { LobbyPoll.Reply(c.Player, string.Format(GetString("MapPoll.NotFound"), w.RemoveHtmlTags(), string.Join(" ", MapVote.Maps.Select(m => m.Words[0])))); return; }
            if (!maps.Contains(MapVote.Maps[hit].MapId)) maps.Add(MapVote.Maps[hit].MapId);
        }
        Start(c.Player, words.Length == 0 ? Picks() : maps);
    }

    public static void Start() => Start(null, Picks());

    private static void Start(PlayerControl by, List<byte> maps)
    {
        if (maps.Count < 2) { LobbyPoll.Reply(by, GetString("MapPoll.NeedTwo")); return; }
        if (!LobbyPoll.Start(GetString("MapPoll.Question"), maps.Select(NameOf).ToArray(), LobbyPoll.Kind.Map, by)) return;
        choices.Clear();
        choices.AddRange(maps);
    }

    public static string Win(int choice)
    {
        decided = choices[choice];
        Apply();
        Logger.Info($"マップの投票で {decided} に決めた", nameof(MapPoll));
        return string.Format(GetString("MapPoll.Decided"), NameOf(choices[choice]));
    }

    public static void Apply()
    {
        if (decided is not { } id || !GameStates.IsLobby || GameOptionsManager.Instance?.CurrentGameOptions == null) return;
        DleksMap.SetLobbyMap(GameOptionsManager.Instance.CurrentGameOptions, id);
        VanillaGame.Dirty = true;
        VanillaGame.OnMenuClosed();
        SettingsPages.RefreshAllSafe();
    }

    private static bool Done => lobbyDone || !EveryLobby.GetBool() && votedRoom;
    private static bool Pending => Enable != null && Enable.GetBool() && !Done && Time.time - lastTick < 1f;
    private static int Missing => MinPlayers.GetInt() - PlayerControl.AllPlayerControls.Count;
    public static bool WillVote => Pending && Missing <= 0;
    public static float Left => Mathf.Max(0f, Wait.GetFloat() * 60f - (Time.realtimeSinceStartup - startedAt));

    public static string Line()
    {
        if (!Pending) return null;
        return Missing > 0 && Left <= 0f ? string.Format(GetString("MapPoll.NeedPlayers"), Missing) : string.Format(GetString("MapPoll.Remaining"), PresetAutoVote.Clock(Left));
    }

    public static void OnLobby(bool newRoom)
    {
        if (newRoom) votedRoom = false;
        lobbyDone = false;
        decided = null;
        startedAt = Time.realtimeSinceStartup;
    }

    public static void Tick()
    {
        lastTick = Time.time;
        if (LobbyPoll.Active && LobbyPoll.Current == LobbyPoll.Kind.Map) lobbyDone = votedRoom = true;
        if (!Enable.GetBool()) { startedAt = Time.realtimeSinceStartup; return; }
        if (Done || Left > 0f || Missing > 0 || LobbyPoll.Active || PresetAutoVote.WillVote) return;
        if (Time.time - LobbyPoll.ClosedAt < 4f) return;
        if (!GameStartManager.InstanceExists || GameStartManager.Instance.startState != GameStartManager.StartingStates.NotStarting) return;
        lobbyDone = votedRoom = true;
        Logger.Info("マップの投票を自動で始める", nameof(MapPoll));
        Start();
        PresetPage.RefreshFromOutside();
    }
}
