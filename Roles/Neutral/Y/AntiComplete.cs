using System.Collections.Generic;
using AmongUs.GameOptions;

using UnityEngine;
using TownOfHostL.Modules;
using TownOfHostL.Roles.Core;
using static TownOfHostL.Utils;

namespace TownOfHostL.Roles.Neutral;

public sealed class AntiComplete : RoleBase
{
    public static readonly SimpleRoleInfo RoleInfo =
         SimpleRoleInfo.Create(
            typeof(AntiComplete),
            player => new AntiComplete(player),
            CustomRoles.AntiComplete,
            () => RoleTypes.Crewmate,
            CustomRoleTypes.Neutral,
            (int)Options.offsetId.NeuY + 0,
            SetupOptionItem,
            "アンチコンプリート",
            "#ec62a5"
        );
    public AntiComplete(PlayerControl player)
    : base(
        RoleInfo,
        player,
        () => KnowOption ? HasTask.ForRecompute : HasTask.False
    )
    {
        StartGuardCount = OptionGuardCount.GetInt();
        KnowOption = OptionKnowOption.GetBool();
        KnowNotask = OptionKnowNotask.GetBool();
        KnowCompTask = OptionKnowCompTask.GetBool();
        AddGuardCount = OptionAddGuardCount.GetInt();
    }

    private static OptionItem OptionGuardCount;
    private static OptionItem OptionKnowOption;
    private static OptionItem OptionKnowNotask;
    private static OptionItem OptionKnowCompTask;
    private static OptionItem OptionAddGuardCount;
    private static Options.OverrideTasksData Tasks;
    private enum OptionName
    {
        AntiCompGuardCount,
        AntiCompKnowOption,
        AntiCompKnowNotask,
        AntiCompKnowCompTask,
        AntiCompAddGuardCount,
    }
    private static int StartGuardCount;
    private static bool KnowOption;
    private static bool KnowNotask;
    private static bool KnowCompTask;
    private static int AddGuardCount;

    int GuardCount;

    private static void SetupOptionItem()
    {
        OptionGuardCount = IntegerOptionItem.Create(RoleInfo, OptionName.AntiCompGuardCount, new(0, 20, 1), 2, false)
                .SetValueFormat(OptionFormat.Times);
        OptionKnowOption = BooleanOptionItem.Create(RoleInfo, OptionName.AntiCompKnowOption, false, false);
        OptionKnowNotask = BooleanOptionItem.Create(RoleInfo, OptionName.AntiCompKnowNotask, true, false, OptionKnowOption);
        OptionKnowCompTask = BooleanOptionItem.Create(RoleInfo, OptionName.AntiCompKnowCompTask, false, false, OptionKnowOption);
        OptionAddGuardCount = IntegerOptionItem.Create(RoleInfo, OptionName.AntiCompAddGuardCount, new(0, 10, 1), 0, false, OptionKnowOption)
                .SetValueFormat(OptionFormat.Times);
        Tasks = Options.OverrideTasksData.Create(RoleInfo, OptionKnowOption);
    }
    public override bool NeedsSeenNames => true;

    public override void Add()
    {
        GuardCount = StartGuardCount;
    }

    public override bool OnCheckMurderAsTarget(MurderInfo info)
    {
        (var killer, var target) = info.AttemptTuple;
        if (killer.GetCustomRole().IsDirectKillRole()) return true;
        if (GuardCount <= 0) return true;

        killer.RpcProtectedMurderPlayer(target);
        target.RpcProtectedMurderPlayer(target);
        info.CanKill = false;

        GuardCount--;
        NotifyRoles(SpecifySeer: target);
        Logger.Info($"{target.GetNameWithRole()} : ガード残り{GuardCount}回", "AntiComp");
        return true;
    }
    public override bool OnCompleteTask()
    {
        if (IsTaskFinished && Player.IsAlive())
            GuardCount += AddGuardCount;
        return true;
    }

    public override string GetMark(PlayerControl seer, PlayerControl seen, bool isForMeeting = false)
    {
        seen ??= seer;

        if (seer.Is(CustomRoles.AntiComplete) && KnowOption && seer.GetPlayerTaskState().IsTaskFinished && seer != seen)
        {
            if (KnowCompTask && seen.GetPlayerTaskState().IsTaskFinished && !isForMeeting)
                return ColorString(RoleInfo.RoleColor, "◎");

            if (KnowNotask && !seen.GetPlayerTaskState().hasTasks)
                return ColorString(RoleInfo.RoleColor, "×");
        }
        return string.Empty;
    }
    public override string GetSuffix(PlayerControl seer, PlayerControl seen = null, bool isForMeeting = false)
    {
        if (!isForMeeting || !Player.IsAlive() || !TownOfHostL.Modules.SelfVoteManager.Canuseability()) return string.Empty;

        seen ??= seer;
        if (!Is(seer) || !Is(seen)) return "";

        return Translator.GetString("AbilityVote").Color(RoleInfo.RoleColor);
    }

    public override string GetProgressText(bool comms = false) => ColorString(GuardCount > 0 ? RoleInfo.RoleColor : Color.gray, $"〔{GuardCount}〕");

    bool abilityArmed;
    public override bool CheckAnyVote(byte votedForId, PlayerControl voter)
    {
        if (!Is(voter)) return true;
        abilityArmed = false;
        if (!(Player.IsAlive()) || !SelfVoteManager.Canuseability()) return true;
        var pick = SelfVoteManager.SelfVotePick(Player, votedForId, "Mode.AntiComplete", "Vote.AntiComplete");
        if (pick == SelfVoteManager.PickResult.Cancel) return false;
        abilityArmed = pick == SelfVoteManager.PickResult.Pick;
        return true;
    }
    public override (byte? votedForId, int? numVotes, bool doVote) ModifyVote(byte voterId, byte sourceVotedForId, bool isIntentional)
    {
        var (votedForId, numVotes, doVote) = base.ModifyVote(voterId, sourceVotedForId, isIntentional);
        var baseVote = (votedForId, numVotes, doVote);
        if (isIntentional && voterId == Player.PlayerId)
        {
            var armed = abilityArmed;
            abilityArmed = false;
            if (!armed) return baseVote;
        }
        if (!isIntentional
            || voterId != Player.PlayerId
            || sourceVotedForId == Player.PlayerId
            || sourceVotedForId >= 253
            || !Player.IsAlive())
        {
            return baseVote;
        }
        
        MeetingVoteManager.Instance.ClearAndExile(Player.PlayerId, sourceVotedForId, true);

        var taskState = PlayerState.GetByPlayerId(sourceVotedForId).GetTaskState();
        if (taskState.IsTaskFinished)
            MyState.DeathReason = CustomDeathReason.Win;
        else
            MyState.DeathReason = CustomDeathReason.Suicide;

        return (voterId, numVotes, false);
    }

    public override void OnExileWrapUp(NetworkedPlayerInfo exiled, ref bool DecidedWinner)
    {
        if (!AmongUsClient.Instance.AmHost || Player.PlayerId != exiled.PlayerId) return;
        if (MyState.DeathReason != CustomDeathReason.Win) return;

        if (CustomWinnerHolder.ResetAndSetAndChWinner(CustomWinner.AntiComplete, exiled.PlayerId)) DecidedWinner = true;
    }
}
