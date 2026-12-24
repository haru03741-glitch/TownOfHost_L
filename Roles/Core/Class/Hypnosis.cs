using System;
using System.Collections.Generic;
using System.Linq;
using TownOfHostL.Attributes;
using TownOfHostL.Modules;
using static TownOfHostL.Translator;

namespace TownOfHostL.Roles.Core;

/// <summary>
/// 催眠 (ナイス催眠術師・マッド催眠術師)。かけられた人の票は、会議の締めの時に、術師が投票した所へ移る。
/// 術師が死んだ・投票しなかった時は、もとの票のまま。催眠は会議 1 回で解ける。
/// </summary>
public static class Hypnosis
{
    /// <summary>2 つの役で同じ形の設定</summary>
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
        /// <summary>次の会議から効く (会議でかけた催眠を次の会議に回す設定)</summary>
        public bool Pending;
        /// <summary>もう票を移した</summary>
        public bool Done;
        /// <summary>このターン (会議が明けるまで) にかけた</summary>
        public bool Fresh = true;
    }

    // かけられた人 → 催眠 (後からかけた方が勝つ)
    private static readonly Dictionary<byte, Link> links = new();
    // 前の会議で催眠が効いていた組 (続けてかけられない設定で見る)
    private static readonly HashSet<(byte target, byte by)> previous = new();

    [GameModuleInitializer]
    public static void Init()
    {
        links.Clear();
        previous.Clear();
    }

    public static bool IsUnder(byte targetId, byte hypnotistId) => links.TryGetValue(targetId, out var l) && l.By == hypnotistId;
    /// <summary>このターンにかけた人数</summary>
    public static int CastCount(byte hypnotistId) => links.Values.Count(l => l.By == hypnotistId && l.Fresh);
    /// <summary>今の会議 (タスク中なら次の会議) で効く催眠があるか</summary>
    public static bool HasActive(byte hypnotistId) => links.Values.Any(l => l.By == hypnotistId && !l.Pending && !l.Done);

    public static bool CanTarget(byte targetId, byte hypnotistId, Settings settings)
        => !IsUnder(targetId, hypnotistId) && (settings.SameTarget || !previous.Contains((targetId, hypnotistId)));

    public static void Cast(PlayerControl hypnotist, PlayerControl target, string roleKey, bool pending = false)
    {
        links[target.PlayerId] = new Link { By = hypnotist.PlayerId, Pending = pending };
        Logger.Info($"{hypnotist.GetNameWithRole()} が {target.GetNameWithRole()} に催眠をかけた{(pending ? " (次の会議で効く)" : "")}", nameof(Hypnosis));
        Utils.AddGameLog(roleKey, string.Format(GetString("HypnotistLog"), hypnotist.ColoredName(), target.ColoredName()));
    }

    /// <summary>
    /// 会議で自分に投票して催眠をかける。CheckAnyVote で、かけられる時に呼ぶ。
    /// voteCounts: この投票をふつうの投票として数えるか。戻り値: 催眠をかけたか
    /// </summary>
    public static bool TryCastByVote(PlayerControl hypnotist, byte votedForId, string roleKey, Settings settings, string title, out bool voteCounts)
    {
        var pick = SelfVoteManager.SelfVotePick(hypnotist, votedForId, "HypnotistMode", "HypnotistVote");
        voteCounts = pick == SelfVoteManager.PickResult.Pass;
        if (pick != SelfVoteManager.PickResult.Pick) return false;
        var target = Utils.GetPlayerById(votedForId);
        if (!target.IsAlive() || !CanTarget(votedForId, hypnotist.PlayerId, settings))
        {
            // 選べない相手の時は、催眠のモードのまま選び直させる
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

    /// <summary>術師の役職が外れた時</summary>
    public static void Release(byte hypnotistId)
    {
        foreach (var id in links.Where(l => l.Value.By == hypnotistId).Select(l => l.Key).ToArray()) links.Remove(id);
    }

    /// <summary>会議の始め: かけられた人に知らせる (誰にかけられたかは出さない)</summary>
    public static void TellTargets(byte hypnotistId, string title)
    {
        foreach (var (targetId, l) in links)
            if (l.By == hypnotistId && !l.Pending && !l.Done && Utils.GetPlayerById(targetId).IsAlive())
                RoleHooks.MeetingStartMessages.Add((targetId, GetString("HypnotistTold"), title));
    }

    /// <summary>会議の締めで票を数える前に呼ぶ。役職がその場で決めた締め (ディクテーターなど) では呼ばない</summary>
    public static void Apply(MeetingVoteManager manager)
    {
        if (links.Count == 0) return;
        // 術師どうしがかけ合っても順番で変わらないよう、移す前の票を先に読む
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

    /// <summary>会議が明けた時に 1 回呼ぶ (Utils.AfterMeetingTasks)。使われなかった催眠も解き、次の会議に回した物を効くようにする</summary>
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
