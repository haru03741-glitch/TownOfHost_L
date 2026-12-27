using System;
using System.Linq;
using System.Collections.Generic;
using TownOfHostL.Roles.Core;
using TownOfHostL.Roles.AddOns.Common;
using TownOfHostL.Roles.Madmate;
using TownOfHostL.Roles.Crewmate;
using System.Diagnostics.Metrics;
using UnityEngine;

using TownOfHostL.Core.Modes;

namespace TownOfHostL.Modules;

public class MeetingVoteManager
{
    public IReadOnlyDictionary<byte, VoteData> AllVotes => allVotes;
    private Dictionary<byte, VoteData> allVotes = new(15);
    private readonly MeetingHud meetingHud;

    public static MeetingVoteManager Instance => _instance;
    private static MeetingVoteManager _instance;
    private static LogHandler logger = Logger.Handler(nameof(MeetingVoteManager));

    private MeetingVoteManager()
    {
        meetingHud = MeetingHud.Instance;
        ClearVotes();
    }

    public static byte LastExiledId { get; private set; } = byte.MaxValue;
    public static bool LastWasTie { get; private set; }

    public static void Start()
    {
        LastExiledId = byte.MaxValue;
        LastWasTie = false;
        _instance = new();
        TieBreaker.OnStartMeeting();
    }

    public void ClearVotes()
    {
        foreach (var voteArea in meetingHud.playerStates)
        {
            byte playerId = voteArea.PlayerId;
            allVotes[playerId] = new(playerId);
        }
    }
    public void ClearAndExile(byte voter, byte exiled, bool isAntiComp = false)
    {
        logger.Info($"{Utils.GetPlayerById(voter).GetNameWithRole()} によって {GetVoteName(exiled)} が追放されます");
        ClearVotes();
        var vote = new VoteData(voter);
        vote.DoVote(exiled, 1);
        allVotes[voter] = vote;
        byte antiCompId = isAntiComp ? voter : byte.MaxValue;
        RoleHooks.InClearAndExile = true;
        try { EndMeeting(false, antiCompId); }
        finally { RoleHooks.InClearAndExile = false; }
    }
    public void ClearAndExiles(byte[] voters, byte exiled)
    {
        logger.Info($"ClearAndExilesにより、{GetVoteName(exiled)} が追放されます");
        ClearVotes();
        foreach (var voter in voters)
        {
            var vote = new VoteData(voter);
            vote.DoVote(exiled, 1);
            allVotes[voter] = vote;
        }
        RoleHooks.InClearAndExile = true;
        try { EndMeeting(false); }
        finally { RoleHooks.InClearAndExile = false; }
    }
    public void ClearAndEndMeeting()
    {
        logger.Info("削除して会議を終了します");
        ClearVotes();
        RoleHooks.InClearAndExile = true;
        try { EndMeeting(false); }
        finally { RoleHooks.InClearAndExile = false; }
    }
    public static string Voteresult = "";
    [TownOfHostL.Attributes.GameModuleInitializer]
    public static void ResetVoteresult() => Voteresult = "";
    public void SetVote(byte voter, byte voteFor, int numVotes = 1, bool isIntentional = true,
                        byte judgeExiledId = byte.MaxValue, ushort judgeNonce = 0, bool isoverride = true)
    {
        if (PendingEnd != null)
        {
            logger.Info($"ID: {voter}の票は、締めを待っている間なので数えません");
            return;
        }
        if (!allVotes.TryGetValue(voter, out var vote))
        {
            logger.Warn($"ID: {voter}の投票データがありません。新規作成します");
            vote = new(voter);
        }
        if (vote.HasVoted)
        {
            if (!isoverride && vote.VotedFor != NoVote) return;
            logger.Info($"ID: {voter}の投票を上書きします");
        }
        var voterPc = Utils.GetPlayerById(voter);

        if (vote.IsJudgeOverrule && judgeExiledId == byte.MaxValue)
        {
            return;
        }

        if (judgeExiledId != byte.MaxValue)
        {
            vote.DoVote(voteFor, numVotes, judgeExiledId, judgeNonce);
            return;
        }

        bool doVote = true;
        foreach (var role in CustomRoleManager.AllActiveRoles.Values.ToArray())
        {
            byte? roleVoteFor; int? roleNumVotes; bool roleDoVote;
            try { (roleVoteFor, roleNumVotes, roleDoVote) = role.ModifyVote(voter, voteFor, isIntentional); }
            catch (Exception ex) { Logger.Exception(ex, "ModifyVote"); continue; }
            if (roleVoteFor.HasValue)
            {
                logger.Info($"{role.Player.GetNameWithRole()} が {voterPc.GetNameWithRole()} の投票先を {GetVoteName(roleVoteFor.Value)} に変更します");
                voteFor = roleVoteFor.Value;
            }
            if (roleNumVotes.HasValue)
            {
                logger.Info($"{role.Player.GetNameWithRole()} が {voterPc.GetNameWithRole()} の投票数を {roleNumVotes.Value} に変更します");
                numVotes = roleNumVotes.Value;
            }
            if (!roleDoVote)
            {
                logger.Info($"{role.Player.GetNameWithRole()} によって投票は取り消されます");
                doVote = roleDoVote;
            }
        }
        if (numVotes > 0) numVotes = PlusVote.OnVote(voter, numVotes);
        numVotes = Mistletoe.OnVote(voter, numVotes);
        numVotes = Minimum.OnVote(voter, numVotes);
        numVotes = TownOfHostL.Roles.AddOns.Hamo.HamoAddOns.VoteCount(voter, numVotes);
        numVotes = RuleEffects.Votes(voter, numVotes);
        TieBreaker.OnVote(voter, voteFor);

        if (doVote)
        {
            vote.DoVote(voteFor, numVotes);
        }
    }
    public void CheckAndEndMeeting()
    {
        if (IsEarlyPhase)
        {
            PendingCheck = true;
            return;
        }
        PendingCheck = false;
        if (PendingEnd is { } end) { end(); return; }
        bool timeExpired = MeetingTimeManager.CurrentVotingTime > 0
            && meetingHud.discussionTimer - (float)MeetingTimeManager.CurrentDiscussionTime >= MeetingTimeManager.CurrentVotingTime;
        bool allVoted = AllVotes.Values.All(vote => vote.HasVoted);
        if (timeExpired || allVoted)
        {
            EndMeeting(Roles.Crewmate.Balancer.Id == byte.MaxValue);
        }
    }
    public bool PendingCheck { get; private set; }
    public Action PendingEnd { get; private set; }
    private bool IsEarlyPhase => meetingHud != null && meetingHud.state is MeetingHud.MeetingStates.Animating or MeetingHud.MeetingStates.Discussion;

    public static void OnMeetingKill(byte targetId)
    {
        if (!AmongUsClient.Instance.AmHost || Instance is not { } manager) return;
        foreach (var vote in manager.allVotes.Values)
            if (vote.VotedFor == targetId) vote.DoVote(NoVote, 1);
        _ = new LateTask(() => Instance?.CheckAndEndMeeting(), 3f, "CheckForEndVoting.AfterMeetingKill");
    }

    private const int MaxShownVotes = 99;
    public static readonly Dictionary<byte, byte> LastVotes = new();

    public void EndMeeting(bool applyVoteMode = true, byte antiCompId = byte.MaxValue)
    {
        if (IsEarlyPhase)
        {
            bool inClear = RoleHooks.InClearAndExile;
            PendingEnd = () =>
            {
                RoleHooks.InClearAndExile = inClear;
                try { EndMeeting(applyVoteMode, antiCompId); }
                finally { RoleHooks.InClearAndExile = false; }
            };
            logger.Info("会議の出だしの演出の間なので、締めを投票の段階まで待ちます");
            return;
        }
        PendingEnd = null;
        if (!RoleHooks.InClearAndExile) Hypnosis.Apply(this);
        var result = CountVotes(applyVoteMode, antiCompId != byte.MaxValue);
        var exiled = (antiCompId == byte.MaxValue) ? result.Exiled : Utils.GetPlayerInfoById(antiCompId);

        var logName = exiled == null ? (result.IsTie ? "同数" : "スキップ") : exiled.Object?.GetNameWithRole() ?? exiled.PlayerName;
        logger.Info($"追放者: {logName} で会議を終了します");
        try { GameLog.OnVoteResult(exiled, result.IsTie); }
        catch (Exception ex) { Logger.Exception(ex, "GameLog.OnVoteResult"); }
        try { HamoMeeting.OnVoteResult(exiled, result.IsTie); }
        catch (Exception ex) { Logger.Exception(ex, "HamoMeeting.OnVoteResult"); }

        var states = new List<MeetingHud.VoterState>();
        foreach (var voteArea in meetingHud.playerStates)
        {
            byte playerId = voteArea.PlayerId;
            var voteData = AllVotes.TryGetValue(playerId, out var value) ? value : null;
            if (voteData == null)
            {
                logger.Warn($"{Utils.GetPlayerById(playerId).GetNameWithRole()} の投票データがありません");
                continue;
            }
            if (voteData.VotedFor == NoVote || !CanBeVotedFor(voteData.VotedFor)) continue;
            for (var i = 0; i < Math.Min(voteData.NumVotes, MaxShownVotes); i++)
            {
                states.Add(new()
                {
                    VoterId = playerId,
                    VotedForId = voteData.VotedFor,
                });
            }
        }

        try { MeetingExtras.OnVotes(states); }
        catch (Exception ex) { Logger.Exception(ex, "MeetingExtras.OnVotes"); }
        try { ReplayRecorder.OnVotes(states, exiled, result.IsTie); }
        catch (Exception ex) { Logger.Exception(ex, "ReplayRecorder.OnVotes"); }
        if (exiled != null) AntiBlackout.ExiledPlayerId = exiled.PlayerId;
        LastExiledId = exiled?.PlayerId ?? byte.MaxValue;
        LastVotes.Clear();
        foreach (var (voterId, vote) in AllVotes) LastVotes[voterId] = vote.VotedFor;
        LastWasTie = exiled == null && result.IsTie && result.VotedCounts.Values.Any(n => n > 0);
        Logger.Info($"ExiledPlayerIdSet exiled: {exiled?.name}", "AntiBlackout");

        bool isOverruled = result.OverrideExiled != byte.MaxValue;

        if (AntiBlackout.OverrideExiledPlayer)
        {
            ExileControllerWrapUpPatch.AntiBlackout_LastExiled = exiled;
            AntiBlackout.SetIsDead();

            meetingHud.RpcVotingComplete(states.ToArray(), null, result.IsTie, false, 0);
            if (isOverruled) MeetingHudPatch.SetJudgeOverrulePatch.ShowOverruleLocally(result.OverruleNonce);
        }
        else
        {
            meetingHud.RpcVotingComplete(states.ToArray(), exiled, result.IsTie,
                                         isOverruled && exiled != null, result.OverruleNonce);
        }
        try
        {
            if (exiled != null)
            {
                MeetingHudPatch.CheckForDeathOnExile(CustomDeathReason.Vote, exiled.PlayerId);
                // 暗転対策で追放者を伏せて送った時も、本当の追放者で属性の処理を通す。
                // 残りのキル役の数から道連れで死ぬ人を外すので、道連れを決めた後に組む
                try { ExileScreenText.OnExiled(exiled.Object, showOnExileScreen: !AntiBlackout.OverrideExiledPlayer); }
                catch (Exception ex) { Logger.Exception(ex, "ExileScreenText.OnExiled"); }
            }
        }
        finally
        {
            Destroy();
        }
    }
    public VoteResult CountVotes(bool applyVoteMode, bool isAntiComp = false)
    {
        if (applyVoteMode && Options.VoteMode.GetBool())
        {
            ApplySkipAndNoVoteMode();
        }

        if (ModeCatalog.IsCatchCat)
        {
            ChangeSkipByGameMode();
        }

        Dictionary<byte, int> votes = new();
        foreach (var voteArea in meetingHud.playerStates)
        {
            votes[(byte)voteArea.PlayerId] = 0;
        }
        votes[Skip] = 0;

        byte overrideExiled = byte.MaxValue;
        ushort overruleNonce = 0;

        foreach (var vote in AllVotes.Values)
        {
            if (vote.VotedFor == NoVote)
            {
                continue;
            }
            var voter = Utils.GetPlayerById(vote.Voter);
            if (voter == null) continue;
            if (PlayerState.GetByPlayerId(vote.Voter).IsDead) continue;

            if (vote.IsJudgeOverrule)
            {
                overrideExiled = vote.JudgeExiledId;
                overruleNonce = vote.JudgeNonce;
            }

            if (!CanBeVotedFor(vote.VotedFor)) continue;

            votes[vote.VotedFor] += vote.NumVotes;
        }
        Suspect.AddHiddenVotes(votes);

        return new VoteResult(votes, isAntiComp, overrideExiled, overruleNonce);
    }
    private void ApplySkipAndNoVoteMode()
    {
        var ignoreSkipModeDueToFirstMeeting = MeetingStates.FirstMeeting && Options.WhenSkipVoteIgnoreFirstMeeting.GetBool();
        var ignoreSkipModeDueToNoDeadBody = !MeetingStates.IsExistDeadBody && Options.WhenSkipVoteIgnoreNoDeadBody.GetBool();
        var ignoreSkipModeDueToEmergency = MeetingStates.IsEmergencyMeeting && Options.WhenSkipVoteIgnoreEmergency.GetBool();
        var ignoreSkipMode = ignoreSkipModeDueToFirstMeeting || ignoreSkipModeDueToNoDeadBody || ignoreSkipModeDueToEmergency;

        var skipMode = Options.GetWhenSkipVote();
        var noVoteMode = Options.GetWhenNonVote();
        foreach (var voteData in AllVotes)
        {
            var vote = voteData.Value;
            if (!vote.HasVoted)
            {
                var voterName = Utils.GetPlayerById(vote.Voter).GetNameWithRole();
                switch (noVoteMode)
                {
                    case VoteMode.Suicide:
                        MeetingHudPatch.TryAddAfterMeetingDeathPlayers(CustomDeathReason.Suicide, vote.Voter);
                        logger.Info($"無投票のため {voterName} を自殺させます");
                        break;
                    case VoteMode.SelfVote:
                        SetVote(vote.Voter, vote.Voter, isIntentional: false);
                        logger.Info($"無投票のため {voterName} に自投票させます");
                        break;
                    case VoteMode.Skip:
                        SetVote(vote.Voter, Skip, isIntentional: false);
                        logger.Info($"無投票のため {voterName} にスキップさせます");
                        break;
                }
            }
            else if (!ignoreSkipMode && vote.IsSkip)
            {
                var voterName = Utils.GetPlayerById(vote.Voter).GetNameWithRole();
                switch (skipMode)
                {
                    case VoteMode.Suicide:
                        MeetingHudPatch.TryAddAfterMeetingDeathPlayers(CustomDeathReason.Suicide, vote.Voter);
                        logger.Info($"スキップしたため {voterName} を自殺させます");
                        break;
                    case VoteMode.SelfVote:
                        SetVote(vote.Voter, vote.Voter, isIntentional: false);
                        logger.Info($"スキップしたため {voterName} に自投票させます");
                        break;
                }
            }
        }
    }
    private void ChangeSkipByGameMode()
    {
        foreach (var voteData in AllVotes)
        {
            var vote = voteData.Value;
            var voter = Utils.GetPlayerById(vote.Voter);
            if (voter == null) continue;
            if (!vote.IsSkip && voter.Data != null && !voter.Data.IsDead)
            {
                SetVote(vote.Voter, Skip, isIntentional: false);
                logger.Info($"スキップ以外のため{voter.GetNameWithRole()}にスキップさせました");
            }
        }
    }
    public void Destroy()
    {
        _instance = null;
    }

    private static bool CanBeVotedFor(byte target)
    {
        if (target == Skip) return true;
        var info = Utils.GetPlayerInfoById(target);
        return info != null && !info.Disconnected && !PlayerState.GetByPlayerId(target).IsDead;
    }

    public static string GetVoteName(byte num)
    {
        string name = "invalid";
        var player = Utils.GetPlayerById(num);
        if (num < 15 && player != null) name = player?.GetNameWithRole();
        else if (num == Skip) name = "Skip";
        else if (num == NoVote) name = "None";
        else if (num == 255) name = "Dead";
        return name;
    }

    public class VoteData
    {
        public byte Voter { get; private set; } = byte.MaxValue;
        public byte VotedFor { get; private set; } = NoVote;
        public int NumVotes { get; private set; } = 1;
        public bool IsSkip => VotedFor == Skip && !PlayerState.GetByPlayerId(Voter).IsDead;
        public bool HasVoted => VotedFor != NoVote || PlayerState.GetByPlayerId(Voter).IsDead;
        public bool IsJudgeOverrule => JudgeExiledId != byte.MaxValue;
        public byte JudgeExiledId { get; private set; } = byte.MaxValue;
        public ushort JudgeNonce { get; private set; }

        public VoteData(byte voter) => Voter = voter;

        public void DoVote(byte voteTo, int numVotes)
        {
            logger.Info($"投票: {Utils.GetPlayerById(Voter).GetNameWithRole()} => {GetVoteName(voteTo)} x {numVotes}");
            VotedFor = voteTo;
            NumVotes = numVotes;
        }
        public void DoVote(byte voteTo, int numVotes, byte judgeExiledId, ushort judgeNonce)
        {
            VotedFor = voteTo;
            NumVotes = numVotes;
            JudgeExiledId = judgeExiledId;
            JudgeNonce = judgeNonce;
        }
    }

    public readonly struct VoteResult
    {
        public IReadOnlyDictionary<byte, int> VotedCounts => votedCounts;
        private readonly Dictionary<byte, int> votedCounts;
        public readonly NetworkedPlayerInfo Exiled;
        public readonly bool IsTie;
        public readonly byte OverrideExiled;
        public readonly ushort OverruleNonce;

        public VoteResult(Dictionary<byte, int> votedCounts, bool isAntiComp = false,
                          byte overrideExiled = byte.MaxValue, ushort overruleNonce = 0)
        {
            this.votedCounts = votedCounts;
            OverrideExiled = overrideExiled;
            OverruleNonce = overruleNonce;

            var orderedVotes = votedCounts.OrderByDescending(vote => vote.Value);
            var maxVoteNum = orderedVotes.FirstOrDefault().Value;
            var mostVotedPlayers = votedCounts.Where(vote => vote.Value == maxVoteNum).Select(vote => vote.Key).ToArray();

            if (mostVotedPlayers.Length > 1)
            {
                IsTie = true;
                Exiled = null;
                logger.Info($"{string.Join(',', mostVotedPlayers.Select(id => GetVoteName(id)))} が同数");
            }
            else
            {
                IsTie = false;
                Exiled = GameData.Instance.GetPlayerById(mostVotedPlayers[0]);
                logger.Info($"最多得票者: {GetVoteName(mostVotedPlayers[0])}");
            }

            if (overrideExiled != byte.MaxValue)
            {
                Exiled = GameData.Instance.GetPlayerById(overrideExiled);
                IsTie = false;
                return;
            }

            NetworkedPlayerInfo escaped = null;
            if (!isAntiComp)
            {
                (IsTie, Exiled) = TieBreaker.BreakingVote(IsTie, Exiled, votedCounts, maxVoteNum);
                if (Refusing.EscapesExile(Exiled) || Nimrod.EscapesExile(Exiled) || MadNimrod.EscapesExile(Exiled))
                {
                    escaped = Exiled;
                    Exiled = null;
                }
            }

            var skipVoteMode = RoleHooks.VotingResults(ref Exiled, ref IsTie, votedCounts, mostVotedPlayers);

            if (escaped != null && Exiled == null && !skipVoteMode)
            {
                if (Refusing.EscapesExile(escaped)) Refusing.OnEscapedExile(escaped);
                else if (Nimrod.EscapesExile(escaped)) Nimrod.OnEscapedExile(escaped);
                else MadNimrod.OnEscapedExile(escaped);
            }

            if (IsTie && Options.VoteMode.GetBool() && !skipVoteMode && maxVoteNum > 0)
            {
                var tieMode = (TieMode)Options.WhenTie.GetValue();
                switch (tieMode)
                {
                    case TieMode.All:
                        var toExile = mostVotedPlayers.Where(id => id != Skip).ToArray();
                        foreach (var playerId in toExile)
                        {
                            Utils.GetPlayerById(playerId)?.SetRealKiller(null);
                        }
                        MeetingHudPatch.TryAddAfterMeetingDeathPlayers(CustomDeathReason.Vote, toExile);
                        Exiled = null;
                        logger.Info("全員追放します");
                        break;
                    case TieMode.Random:
                        var exileId = mostVotedPlayers.OrderBy(_ => Guid.NewGuid()).FirstOrDefault();
                        Exiled = GameData.Instance.GetPlayerById(exileId);
                        IsTie = false;
                        logger.Info($"ランダム追放: {GetVoteName(exileId)}");
                        break;
                }
            }
        }
    }

    public const byte Skip = 253;
    public const byte NoVote = 254;

    public static void ResetVoteManager(byte killtargetid)
    {
        PlayerControl pc = Utils.GetPlayerById(killtargetid);
        if (pc == null) return;
        bool amOwner = pc.AmOwner;

        if (AmongUsClient.Instance.AmHost)
        {
            pc.Data.IsDead = true;
            pc.RpcExileV3(CustomDeathReason.etc, keepExisting: true);
        }
        PlayerState.GetByPlayerId(killtargetid).SetDead(CustomDeathReason.etc, keepExisting: true);

        MeetingHud meetingHud = MeetingHud.Instance;
        if (meetingHud == null) return;
        HudManager hudManager = DestroyableSingleton<HudManager>.Instance;
        bool resetVote = (meetingHud.discussionTimer - (float)MeetingTimeManager.CurrentDiscussionTime - (float)MeetingTimeManager.CurrentVotingTime) < 3;

        foreach (var x in meetingHud.playerStates) x.MaskArea.gameObject.SetActive(false);
        hudManager.KillOverlay.ShowKillAnimation(pc.Data, pc.Data);
        _ = new LateTask(() =>
        {
            if (meetingHud == null || meetingHud.playerStates == null) return;
            foreach (var x in meetingHud.playerStates)
            {
                if (x == null || x.MaskArea == null || x.MaskArea.gameObject == null) continue;
                x.MaskArea.gameObject.SetActive(true);
            }
        }, 2f, "ResetMask");
        if (AmongUsClient.Instance.AmHost) foreach (var p in Main.AllPlayerControls) p.KillFlash();

        if (amOwner)
        {
            hudManager.ShadowQuad.gameObject.SetActive(false);
            pc.cosmetics.nameText.GetComponent<MeshRenderer>().material.SetInt("_Mask", 0);
            ImportantTextTask importantTextTask = new GameObject("_Player").AddComponent<ImportantTextTask>();
            importantTextTask.transform.SetParent(AmongUsClient.Instance.transform, false);
            meetingHud.SetForegroundForDead();
        }
        PlayerVoteArea voteArea = meetingHud.playerStates.FirstOrDefault(x => x.PlayerId == pc.PlayerId);
        if (voteArea != null)
        {
            if (resetVote)
            {
                if (voteArea.DidVote) voteArea.UnsetVote();
                voteArea.AmDead = true;
                voteArea.Overlay.gameObject.SetActive(true);
                voteArea.Overlay.color = Color.white;
                voteArea.XMark.gameObject.SetActive(true);
                voteArea.XMark.transform.localScale = Vector3.one;
                if (AmongUsClient.Instance.AmHost)
                {
                    meetingHud.RpcClearVote(pc.PlayerId);
                    meetingHud.ClearVote(pc.PlayerId, pc == PlayerControl.LocalPlayer);
                    voteArea.UnsetVote();
                }
            }
            else
            {
                Instance?.SetVote(pc.PlayerId, NoVote);
            }
        }

        foreach (var playerVoteArea in meetingHud.playerStates)
        {
            if (playerVoteArea.VotedForId != pc.PlayerId) continue;
            var voteAreaPlayer = Utils.GetPlayerById(playerVoteArea.PlayerId);
            if (voteAreaPlayer == null) continue;
            if (AmongUsClient.Instance.AmHost)
            {
                if (resetVote)
                {
                    meetingHud.RpcClearVote(voteAreaPlayer.PlayerId);
                    meetingHud.ClearVote(voteAreaPlayer.PlayerId, voteAreaPlayer == PlayerControl.LocalPlayer);
                    playerVoteArea.UnsetVote();
                }
                else
                {
                    Instance?.SetVote(voteAreaPlayer.PlayerId, NoVote);
                }
            }
        }
        if (AmongUsClient.Instance.AmHost)
        {
            _ = new LateTask(() => Instance?.CheckAndEndMeeting(), 3f, "CheckForEndVoteing");
        }
    }
}
