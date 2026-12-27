using System.Collections.Generic;
using AmongUs.GameOptions;

using TownOfHostL.Modules;
using TownOfHostL.Roles.Core;

namespace TownOfHostL.Roles.Crewmate;
public sealed class Nimrod : RoleBase
{
    public static readonly SimpleRoleInfo RoleInfo =
        SimpleRoleInfo.Create(
            typeof(Nimrod),
            player => new Nimrod(player),
            CustomRoles.Nimrod,
            () => RoleTypes.Crewmate,
            CustomRoleTypes.Crewmate,
            (int)Options.offsetId.CrewY + 1300,
            null,
            "ニムロッド",
            "#9fcc5b"
        );
    public Nimrod(PlayerControl player)
    : base(
        RoleInfo,
        player
    )
    { }
    [TownOfHostL.Attributes.GameModuleInitializer]
    public static void Init()
    {
        playerIdList = new();
        ExecutionMeetingPlayerId = byte.MaxValue;
    }
    public override void OnDestroy()
    {
        playerIdList.Remove(Player.PlayerId);
    }

    public static List<byte> playerIdList = new();
    private static byte ExecutionMeetingPlayerId = byte.MaxValue;

    public override void Add()
    {
        playerIdList.Add(Player.PlayerId);
    }
    public static bool IsExecutionMeeting()
        => ExecutionMeetingPlayerId != byte.MaxValue;

    public static bool EscapesExile(NetworkedPlayerInfo exiled) => exiled != null && playerIdList.Contains(exiled.PlayerId);
    public static void OnEscapedExile(NetworkedPlayerInfo Exiled)
    {
        _ = new LateTask(() =>
        {
            var nimrod = Utils.GetPlayerById(Exiled.PlayerId);
            if (nimrod == null || !nimrod.IsAlive() || Exiled.IsDead || Exiled.Disconnected || !GameStates.IsInTask || MeetingStates.MeetingCalled) return;
            ExecutionMeetingPlayerId = Exiled.PlayerId;
            Logger.Info($"{nimrod.GetNameWithRole()} : ニムロッド会議", "Nimrod");
            Utils.NotifyRoles(true, ForceLoop: true);

            if (!nimrod.NoCheckStartMeeting(null)) ExecutionMeetingPlayerId = byte.MaxValue;
        }, 14.5f, "NimrodExiled");
    }
    public override (byte? votedForId, int? numVotes, bool doVote) ModifyVote(byte voterId, byte sourceVotedForId, bool isIntentional)
    {
        var (votedForId, numVotes, doVote) = base.ModifyVote(voterId, sourceVotedForId, isIntentional);
        var baseVote = (votedForId, numVotes, doVote);
        if (!isIntentional || ExecutionMeetingPlayerId != Player.PlayerId || voterId != Player.PlayerId)
        {
            return baseVote;
        }

        if (sourceVotedForId <= 15)
        {
            Utils.GetPlayerById(sourceVotedForId).SetRealKiller(Player);
            PlayerState.GetByPlayerId(sourceVotedForId).DeathReason = CustomDeathReason.Execution;
            Logger.Info($"{Utils.GetPlayerById(ExecutionMeetingPlayerId).GetNameWithRole()} : ニムロッド追放→{Utils.GetPlayerById(sourceVotedForId).GetNameWithRole()}", "Nimrod");
        }
        MeetingVoteManager.Instance.ClearAndExile(Player.PlayerId, sourceVotedForId);
        return (votedForId, numVotes, false);
    }
    public override void AfterMeetingTasks()
    {
        if (!IsExecutionMeeting()) return;

        FinishNimrodMeeting();
    }
    private static void FinishNimrodMeeting()
    {
        MeetingHudPatch.TryAddAfterMeetingDeathPlayers(CustomDeathReason.Vote, ExecutionMeetingPlayerId);
        Logger.Info($"{Utils.GetPlayerById(ExecutionMeetingPlayerId).GetNameWithRole()} : ニムロッド会議の解除", "Nimrod");
        ExecutionMeetingPlayerId = byte.MaxValue;
    }

    public override void OnReportDeadBody(PlayerControl reporter, NetworkedPlayerInfo target)
    {
        if (IsExecutionMeeting() && reporter != null && reporter.PlayerId != ExecutionMeetingPlayerId)
            ExecutionMeetingPlayerId = byte.MaxValue;
    }
    public override void OnStartMeeting()
    {
        if (ExecutionMeetingPlayerId != Player.PlayerId) return;

        Utils.SendMessageAutoSplit(Translator.GetString("IsNimrodMeetingText"),
            true, $"<color={RoleInfo.RoleColorCode}>{Translator.GetString("IsNimrodMeetingTitle")}</color>");
    }
    public static (string, int) AddMeetingDisplay()
    {
        if (!IsExecutionMeeting()) return ("", 0);

        string text = Translator.GetString("MDisplay.NimrodTitle").Color(RoleInfo.RoleColor);
        text += "\n";
        return (text, 1);
    }
}
