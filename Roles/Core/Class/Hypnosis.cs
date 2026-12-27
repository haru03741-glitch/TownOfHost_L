using System;
using System.Collections.Generic;
using System.Linq;
using TownOfHostL.Attributes;
using TownOfHostL.Modules;
using static TownOfHostL.Translator;

namespace TownOfHostL.Roles.Core;

public static class Hypnosis
{
    public sealed class Settings
    {
        private enum OptionName { HypnotistMethod, HypnotistMeetingEffect, HypnotistCooldown, HypnotistUses, HypnotistPerTurn, HypnotistSameTarget, HypnotistTellTarget }
        private static readonly string[] Methods = { "HypnotistMethod.Task", "HypnotistMethod.Meeting", "HypnotistMethod.Both" };
        private static readonly string[] Effects = { "HypnotistMeetingEffect.This", "HypnotistMeetingEffect.Next" };

        private readonly OptionItem method, effect, cooldown, uses, perTurn, sameTarget, tellTarget;

        public Settings(SimpleRoleInfo info, bool tellDefault)
        {
            method = StringOptionItem.Create(info, OptionName.HypnotistMethod, Methods, 0, false);
            effect = StringOptionItem.Create(info, OptionName.HypnotistMeetingEffect, Effects, 0, false);
            cooldown = FloatOptionItem.Create(info, OptionName.HypnotistCooldown, new(0f, 180f, 2.5f), 25f, false)
                .SetValueFormat(OptionFormat.Seconds);
            uses = IntegerOptionItem.Create(info, OptionName.HypnotistUses, new(1, 15, 1), 3, false)
                .SetValueFormat(OptionFormat.Times);
            perTurn = IntegerOptionItem.Create(info, OptionName.HypnotistPerTurn, new(1, 14, 1), 1, false)
                .SetValueFormat(OptionFormat.Players);
            sameTarget = BooleanOptionItem.Create(info, OptionName.HypnotistSameTarget, true, false);
            tellTarget = BooleanOptionItem.Create(info, OptionName.HypnotistTellTarget, tellDefault, false);
        }

        public bool InTask => method.GetValue() != 1;
        public bool InMeeting => method.GetValue() != 0;
        public bool EffectNextMeeting => effect.GetValue() == 1;
        public float Cooldown => cooldown.GetFloat();
        public int Uses => uses.GetInt();
        public int PerTurn => perTurn.GetInt();
        public bool SameTarget => sameTarget.GetBool();
        public bool TellTarget => tellTarget.GetBool();
    }

    private sealed class Link
    {
        public byte By;
        public bool Pending;
        public bool Done;
        public bool Fresh = true;
    }

    private static readonly Dictionary<byte, Link> links = new();
    private static readonly HashSet<(byte target, byte by)> previous = new();

    [GameModuleInitializer]
    public static void Init()
    {
        links.Clear();
        previous.Clear();
    }

    public static bool IsUnder(byte targetId, byte hypnotistId) => links.TryGetValue(targetId, out var l) && l.By == hypnotistId;
    public static int CastCount(byte hypnotistId) => links.Values.Count(l => l.By == hypnotistId && l.Fresh);
    public static bool HasActive(byte hypnotistId) => links.Values.Any(l => l.By == hypnotistId && !l.Pending && !l.Done);

    public static bool CanTarget(byte targetId, byte hypnotistId, Settings settings)
        => !IsUnder(targetId, hypnotistId) && (settings.SameTarget || !previous.Contains((targetId, hypnotistId)));

    public static void Cast(PlayerControl hypnotist, PlayerControl target, string roleKey, bool pending = false)
    {
        links[target.PlayerId] = new Link { By = hypnotist.PlayerId, Pending = pending };
        Logger.Info($"{hypnotist.GetNameWithRole()} が {target.GetNameWithRole()} に催眠をかけた{(pending ? " (次の会議で効く)" : "")}", nameof(Hypnosis));
        Utils.AddGameLog(roleKey, string.Format(GetString("HypnotistLog"), hypnotist.ColoredName(), target.ColoredName()));
    }

    public static bool TryCastByVote(PlayerControl hypnotist, byte votedForId, string roleKey, Settings settings, string title, out bool voteCounts)
    {
        var pick = SelfVoteManager.SelfVotePick(hypnotist, votedForId, "HypnotistMode", "HypnotistVote");
        voteCounts = pick == SelfVoteManager.PickResult.Pass;
        if (pick != SelfVoteManager.PickResult.Pick) return false;
        var target = Utils.GetPlayerById(votedForId);
        if (!target.IsAlive() || !CanTarget(votedForId, hypnotist.PlayerId, settings))
        {
            SelfVoteManager.SetMode(hypnotist, true);
            Utils.SendMessage(GetString("HypnotistCantTarget"), hypnotist.PlayerId, title);
            return false;
        }
        bool next = settings.EffectNextMeeting;
        Cast(hypnotist, target, roleKey, next);
        Utils.SendMessage(string.Format(GetString(next ? "HypnotistDoneNext" : "HypnotistDone"), target.ColoredName()), hypnotist.PlayerId, title);
        if (!next && settings.TellTarget) Utils.SendMessage(GetString("HypnotistTold"), target.PlayerId, title);
        return true;
    }

    public static void Release(byte hypnotistId)
    {
        foreach (var id in links.Where(l => l.Value.By == hypnotistId).Select(l => l.Key).ToArray()) links.Remove(id);
    }

    public static void TellTargets(byte hypnotistId, string title)
    {
        foreach (var (targetId, l) in links)
            if (l.By == hypnotistId && !l.Pending && !l.Done && Utils.GetPlayerById(targetId).IsAlive())
                RoleHooks.MeetingStartMessages.Add((targetId, GetString("HypnotistTold"), title));
    }

    public static void Apply(MeetingVoteManager manager)
    {
        if (links.Count == 0) return;
        var moves = new List<(byte target, byte by, byte voteFor)>();
        foreach (var (targetId, l) in links)
        {
            if (l.Pending || l.Done) continue;
            l.Done = true;
            if (!Utils.GetPlayerById(targetId).IsAlive() || !Utils.GetPlayerById(l.By).IsAlive()) continue;
            if (!manager.AllVotes.TryGetValue(l.By, out var vote) || vote.VotedFor == MeetingVoteManager.NoVote) continue;
            moves.Add((targetId, l.By, vote.VotedFor));
        }
        foreach (var (target, by, voteFor) in moves)
        {
            Logger.Info($"{Utils.GetPlayerById(by).GetNameWithRole()} の催眠で {Utils.GetPlayerById(target).GetNameWithRole()} の票を {MeetingVoteManager.GetVoteName(voteFor)} へ移す", nameof(Hypnosis));
            try { manager.SetVote(target, voteFor, isIntentional: false); }
            catch (Exception ex) { Logger.Exception(ex, "Hypnosis.Apply"); }
        }
    }

    public static void AfterMeeting()
    {
        previous.Clear();
        foreach (var (targetId, l) in links.ToArray())
        {
            if (l.Pending)
            {
                l.Pending = false;
                l.Fresh = false;
                continue;
            }
            previous.Add((targetId, l.By));
            links.Remove(targetId);
        }
    }
}
