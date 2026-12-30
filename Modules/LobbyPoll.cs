using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using HarmonyLib;
using TownOfHostL.Attributes;
using TownOfHostL.SettingsUI;
using UnityEngine;
using static TownOfHostL.Translator;

namespace TownOfHostL.Modules;

/// <remarks>ロビーの投票とプリセットの投票は TownOfHost-hamo (rar006/TownOfHost-hamo@f7b00a9e Modules/LobbyVote.cs) と EndlessHostRoles (Patches/ChatCommandPatch.cs PollCommand) を元にした。</remarks>
public static class LobbyPoll
{
    public const int MaxChoices = 9;
    public static int Seconds => PresetAutoVote.Seconds;

    public static bool Active { get; private set; }
    public static string Question { get; private set; } = "";
    public static IReadOnlyList<string> Choices => choices;
    public enum Kind { Question, Preset, Map }
    public static Kind Current { get; private set; }
    public static bool IsPresetVote => Current == Kind.Preset;
    public static float ClosedAt { get; private set; } = -10f;
    public static float Remaining => Active ? Mathf.Max(0f, endAt - Time.time) : 0f;

    static readonly List<string> choices = new();
    static readonly Dictionary<byte, int> votes = new();
    static float endAt;
    static int gameId;
    static bool announcedTen;

    public static void OnPlayerLeft(byte playerId) => votes.Remove(playerId);

    public static int CountOf(int choice) => votes.Count(kv => kv.Value == choice && Utils.GetPlayerById(kv.Key) != null);
    public static int? VoteOf(byte playerId) => votes.TryGetValue(playerId, out var v) ? v : null;

    public static void PollCommand(ChatCommandContext c)
    {
        var words = c.Args.Skip(1).Where(a => a.Length > 0).ToArray();
        if (words.Length == 0 && Active)
        {
            Utils.SendMessageAutoSplit(Tally(final: false), true, GetString("LobbyPoll.Title"));
            return;
        }
        if (words.Length < 3)
        {
            Reply(c.Player, GetString("LobbyPoll.Usage"));
            return;
        }
        Start(words[0], words.Skip(1).Take(MaxChoices).ToArray(), Kind.Question, c.Player);
    }

    public static void StartPresetVote() => StartPresetVote(null);

    public static void PresetVoteCommand(ChatCommandContext c)
    {
        var words = string.Join(' ', c.Args.Skip(1)).Normalize(NormalizationForm.FormKC).Split(new[] { ' ', '.', ',', '、', '・' }, StringSplitOptions.RemoveEmptyEntries);
        var picks = new List<string>();
        foreach (var w in words)
        {
            if (PresetCommand.Find(w) is not { } name) { Reply(c.Player, string.Format(GetString("Preset.NotFound"), w.RemoveHtmlTags())); return; }
            if (!picks.Contains(name)) picks.Add(name);
        }
        StartPresetVote(c.Player, words.Length == 0 ? null : picks);
    }

    public static void StartPresetVote(PlayerControl by, IEnumerable<string> picks = null)
    {
        var names = (picks ?? PresetStore.Names()).ToList();
        var locked = names.Where(n => PackNeeds.MissingOf(n).Length > 0).ToList();
        names.RemoveAll(locked.Contains);
        if (locked.Count > 0) Reply(by, string.Format(GetString("LobbyPoll.NeedPacks"), string.Join(", ", locked)));
        if (names.Count < 2)
        {
            Reply(by, GetString("LobbyPoll.NoPresets"));
            return;
        }
        if (names.Count > MaxChoices) Reply(by, string.Format(GetString("LobbyPoll.TooMany"), MaxChoices));
        Start(GetString("LobbyPoll.PresetQuestion"), names.Take(MaxChoices).ToArray(), Kind.Preset, by);
    }

    public static bool Start(string question, string[] options, Kind kind, PlayerControl by = null)
    {
        if (!AmongUsClient.Instance.AmHost) return false;
        if (!GameStates.IsLobby)
        {
            Reply(by, GetString("LobbyPoll.LobbyOnly"));
            return false;
        }
        if (Active)
        {
            Reply(by, GetString("LobbyPoll.AlreadyRunning"));
            return false;
        }
        Active = true;
        Current = kind;
        Question = question;
        choices.Clear();
        choices.AddRange(options);
        votes.Clear();
        endAt = Time.time + Seconds;
        gameId = AmongUsClient.Instance.GameId;
        announcedTen = Seconds <= 15;
        var sb = new StringBuilder();
        sb.Append(question).Append('\n');
        for (var i = 0; i < choices.Count; i++) sb.Append($"{i + 1}: {choices[i]}{(kind == Kind.Preset ? PresetCommand.DescLine(choices[i]) : "")}\n");
        sb.Append(string.Format(GetString("LobbyPoll.HowTo"), Seconds));
        Utils.SendMessageAutoSplit(sb.ToString(), true, GetString("LobbyPoll.Title"));
        Logger.Info($"投票を始めた: {question} [{string.Join(", ", choices)}]", nameof(LobbyPoll));
        return true;
    }

    public static bool TryVote(PlayerControl player, string text)
    {
        if (!Active || player == null || AmongUsClient.Instance.GameId != gameId) return false;
        var t = text.Trim();
        if (t.Length == 1 && t[0] >= '１' && t[0] <= '９') t = ((char)(t[0] - '１' + '1')).ToString();
        if (!int.TryParse(t, out var n) || n < 1 || n > choices.Count) return false;
        votes[player.PlayerId] = n - 1;
        return true;
    }

    public static void VoteAsHost(int choice)
    {
        if (!Active || choice < 0 || choice >= choices.Count) return;
        votes[PlayerControl.LocalPlayer.PlayerId] = choice;
    }

    public static void Finish()
    {
        if (!Active) return;
        Active = false;
        ClosedAt = Time.time;
        PresetPage.OnVoteClosed();
        Utils.SendMessageAutoSplit(Tally(final: true), true, GetString("LobbyPoll.Title"));
        if (Current == Kind.Question || votes.Count == 0) return;
        var best = Enumerable.Range(0, choices.Count).Select(i => (choice: i, count: CountOf(i))).ToList();
        var max = best.Max(b => b.count);
        if (max == 0) return;
        var top = best.Where(b => b.count == max).Select(b => b.choice).ToList();
        var pick = top[IRandom.Instance.Next(top.Count)];
        if (Current == Kind.Map)
        {
            Utils.SendMessageAutoSplit(MapPoll.Win(pick), true, GetString("LobbyPoll.Title"));
            return;
        }
        var result = PresetStore.Load(choices[pick]);
        MapPoll.Apply();
        SettingsPages.RefreshAllSafe();
        Utils.SendMessageAutoSplit(result, true, GetString("LobbyPoll.Title"));
    }

    static void Cancel()
    {
        Active = false;
        votes.Clear();
    }

    static string Tally(bool final)
    {
        var sb = new StringBuilder();
        sb.Append(Question).Append('\n');
        var max = choices.Count == 0 ? 0 : Enumerable.Range(0, choices.Count).Max(CountOf);
        for (var i = 0; i < choices.Count; i++)
        {
            var count = CountOf(i);
            var line = $"{i + 1}: {choices[i]}  {string.Format(GetString("LobbyPoll.Votes"), count)}";
            sb.Append(final && count == max && max > 0 ? $"<color=#ffd84d>{line}</color>" : line).Append('\n');
        }
        sb.Append(GetString(final ? "LobbyPoll.Closed" : "LobbyPoll.Running"));
        return sb.ToString();
    }

    internal static void Reply(PlayerControl by, string text)
    {
        if (by == null || by.AmOwner) TownOfHostL.Modules.HostNote.Post(text);
        else Utils.SendMessageAutoSplit(text, true, sendTo: by.PlayerId);
    }

    [HarmonyPatch(typeof(LobbyBehaviour), nameof(LobbyBehaviour.Update))]
    [TownOfHostL.Core.Modes.PatchBundle(TownOfHostL.Core.Modes.PatchBundles.Host)]
    static class LobbyUpdatePatch
    {
        public static void Postfix()
        {
            if (!Active || !AmongUsClient.Instance.AmHost) return;
            if (AmongUsClient.Instance.GameId != gameId)
            {
                Cancel();
                return;
            }
            var left = endAt - Time.time;
            if (!announcedTen && left <= 10f)
            {
                announcedTen = true;
                Utils.SendMessageAutoSplit(string.Format(GetString("LobbyPoll.TimeLeft"), 10), true, GetString("LobbyPoll.Title"));
            }
            // 開始の秒読みの間は部屋の設定を差し替えない (始まれば投票は取り消し、止めれば締め切る)
            if (left <= 0f && !GameStates.IsCountDown) Finish();
        }
    }

    [GameModuleInitializer]
    public static void OnGameStart() => Cancel();
}
