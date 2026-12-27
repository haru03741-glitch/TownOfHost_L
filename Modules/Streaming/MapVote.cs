using System;
using System.Collections.Generic;
using AmongUs.GameOptions;
using TownOfHostL.Attributes;

namespace TownOfHostL.Modules.Streaming;

/// <remarks>コメントのマップ投票は TownOfHost-hamo (rar006/TownOfHost-hamo Modules/YouTubeMapVote.cs) を元にした。</remarks>
public static class MapVote
{
    public readonly record struct MapChoice(byte MapId, string Name, string[] Words);

    public static readonly MapChoice[] Maps =
    {
        new(0, "Skeld", new[] { "skeld", "スケルド" }),
        new(3, "dlekS", new[] { "dleks", "反転", "反転スケルド", "はんてん" }),
        new(1, "MIRA HQ", new[] { "mira", "mirahq", "ミラ" }),
        new(2, "Polus", new[] { "polus", "ポーラス" }),
        new(4, "Airship", new[] { "airship", "エアシップ" }),
        new(5, "Fungle", new[] { "fungle", "ファングル" }),
    };

    static readonly Dictionary<string, byte> votes = new(StringComparer.Ordinal);
    static readonly int[] counts = new int[Maps.Length];
    public static int Version { get; private set; }
    public static int Total => votes.Count;
    public static int CountAt(int index) => counts[index];

    public static bool Active => StreamHub.MapVoteOn.Value && GameStates.IsLobby && normalMode;
    static bool normalMode = true;

    public static void Tick()
    {
        if (AmongUsClient.Instance == null)
        {
            if (votes.Count > 0) Clear();
            return;
        }
        if (StreamHub.MapVoteOn.Value && GameStates.IsLobby)
        {
            try
            {
                var gm = GameOptionsManager.Instance;
                normalMode = gm == null || gm.CurrentGameOptions == null || gm.CurrentGameOptions.GameMode != GameModes.HideNSeek;
            }
            catch { normalMode = true; }
        }
        if (!Active && votes.Count > 0 && !Decided) Clear();
    }

    public static void OnComment(string voterId, string text)
    {
        if (!Active || string.IsNullOrWhiteSpace(voterId) || string.IsNullOrWhiteSpace(text)) return;
        var t = text.Trim().Replace('！', '!');
        if (!t.StartsWith('!')) return;
        var end = t.IndexOfAny(new[] { ' ', '　' });
        var word = (end < 0 ? t[1..] : t[1..end]).ToLowerInvariant();
        for (var i = 0; i < Maps.Length; i++)
        {
            if (Array.IndexOf(Maps[i].Words, word) < 0) continue;
            if (votes.TryGetValue(voterId, out var before) && before == Maps[i].MapId) return;
            votes[voterId] = Maps[i].MapId;
            Recount();
            return;
        }
    }

    static void Recount()
    {
        Array.Clear(counts);
        foreach (var v in votes.Values)
            for (var i = 0; i < Maps.Length; i++)
                if (Maps[i].MapId == v) counts[i]++;
        Version++;
    }

    public static void Clear()
    {
        if (votes.Count == 0) return;
        votes.Clear();
        Recount();
    }

    public static bool ApplyAtGameStart()
    {
        if (!StreamHub.MapVoteOn.Value || votes.Count == 0 || Main.NormalOptions == null) return false;
        Decided = true;
        var max = 0;
        foreach (var c in counts) max = Math.Max(max, c);
        var top = new List<int>();
        for (var i = 0; i < Maps.Length; i++)
            if (counts[i] == max) top.Add(i);
        var pick = Maps[top[IRandom.Instance.Next(top.Count)]];
        Logger.Info($"配信のマップ投票で {pick.Name} に決めた ({max}/{votes.Count} 票)", nameof(MapVote));
        Clear();
        if ((byte)GameMap.Current == pick.MapId) return false;
        DleksMap.SetLobbyMap(Main.NormalOptions.Cast<IGameOptions>(), pick.MapId);
        return true;
    }

    public static bool Decided { get; private set; }

    public static void EndStart() => Decided = false;

    [GameModuleInitializer]
    public static void Init() => Decided = false;

    public static void SyncSettings()
    {
        if (PlayerControl.LocalPlayer == null || GameOptionsManager.Instance == null || Main.NormalOptions == null) return;
        var opt = Main.NormalOptions.Cast<IGameOptions>();
        PlayerControl.LocalPlayer.RpcSyncSettings(GameOptionsManager.Instance.gameOptionsFactory.ToBytes(opt, AprilFoolsMode.IsAprilFoolsModeToggledOn));
    }
}
