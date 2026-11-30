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
    // 同じ役職が複数いる時に、1 人の作成や破棄で他の持ち主の分まで消さないよう、共有の一覧は試合の開始で空にし、破棄では自分の分だけ外す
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

    public static NetworkedPlayerInfo VoteChange(NetworkedPlayerInfo Exiled)
    {
        if (Exiled == null || !playerIdList.Contains(Exiled.PlayerId)) return Exiled;

        // 会議終了後にニムロッド会議を開く
        _ = new LateTask(() =>
        {
            // 待つ間に抜けた・別の会議が始まった・試合が終わった時は開かない (開くと、始まっている会議がニムロッド会議として振る舞う)
            var nimrod = Utils.GetPlayerById(Exiled.PlayerId);
            if (nimrod == null || Exiled.IsDead || Exiled.Disconnected || !GameStates.IsInTask || MeetingStates.MeetingCalled) return;
            // ニムロッド会議
            ExecutionMeetingPlayerId = Exiled.PlayerId;
            Logger.Info($"{nimrod.GetNameWithRole()} : ニムロッド会議", "Nimrod");
            // バニラ側の表示更新
            Utils.NotifyRoles(true, ForceLoop: true);

            if (nimrod.AmOwner)
            {
                nimrod.CmdReportDeadBody(null);
                // 会議が捨てられたら、次の会議をニムロッド会議として扱わない
                if (!MeetingStates.MeetingCalled && !Revive.HasHeldReport) ExecutionMeetingPlayerId = byte.MaxValue;
            }
            else
            {
                // 一時的な幽霊・鬼の体を戻してから開く経路を通す。開けなかったら、次の会議をニムロッド会議として扱わない
                if (!nimrod.NoCheckStartMeeting(null)) ExecutionMeetingPlayerId = byte.MaxValue;
            }
        }, 14.5f, "NimrodExiled");

        // 一旦誰も追放されずに終わる
        return null;
    }
    public override (byte? votedForId, int? numVotes, bool doVote) ModifyVote(byte voterId, byte sourceVotedForId, bool isIntentional)
    {
        // 既定値
        var (votedForId, numVotes, doVote) = base.ModifyVote(voterId, sourceVotedForId, isIntentional);
        var baseVote = (votedForId, numVotes, doVote);
        if (ExecutionMeetingPlayerId != Player.PlayerId || voterId != Player.PlayerId)
        {
            return baseVote;
        }

        // 誰かに投票していたら、その人を追放する
        if (sourceVotedForId <= 15)
        {
            Utils.GetPlayerById(sourceVotedForId).SetRealKiller(Player);
            PlayerState.GetByPlayerId(sourceVotedForId).DeathReason = CustomDeathReason.Execution;
            Logger.Info($"{Utils.GetPlayerById(ExecutionMeetingPlayerId).GetNameWithRole()} : ニムロッド追放→{Utils.GetPlayerById(sourceVotedForId).GetNameWithRole()}", "Nimrod");
        }
        // 会議の強制終了
        MeetingVoteManager.Instance.ClearAndExile(Player.PlayerId, sourceVotedForId);
        return (votedForId, numVotes, false);
    }
    public override void AfterMeetingTasks()
    {
        if (!IsExecutionMeeting()) return;

        // ニムロッド会議終了の共通処理
        FinishNimrodMeeting();
    }
    private static void FinishNimrodMeeting()
    {
        // 自身は死亡する
        MeetingHudPatch.TryAddAfterMeetingDeathPlayers(CustomDeathReason.Vote, ExecutionMeetingPlayerId);
        // ニムロッド会議を解除する
        Logger.Info($"{Utils.GetPlayerById(ExecutionMeetingPlayerId).GetNameWithRole()} : ニムロッド会議の解除", "Nimrod");
        ExecutionMeetingPlayerId = byte.MaxValue;
    }

    // ニムロッド会議が捨てられた後に別の人の会議が開く時は印を下ろす (残すと、その会議がニムロッド会議として振る舞う)
    public override void OnReportDeadBody(PlayerControl reporter, NetworkedPlayerInfo target)
    {
        if (IsExecutionMeeting() && reporter != null && reporter.PlayerId != ExecutionMeetingPlayerId)
            ExecutionMeetingPlayerId = byte.MaxValue;
    }
    public override void OnStartMeeting()
    {
        // 案内は会議を開いた本人の分だけ送る (同じ役職が複数いても重ねない)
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
