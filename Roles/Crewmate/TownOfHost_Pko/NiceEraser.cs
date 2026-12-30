using System.Collections.Generic;
using System.Linq;
using AmongUs.GameOptions;
using Hazel;
using TownOfHostL.Roles.Core;
using TownOfHostL.Roles.Core.Interfaces;
using TownOfHostL.Roles.Madmate;
using UnityEngine;
using static TownOfHostL.Modules.SelfVoteManager;

namespace TownOfHostL.Roles.Crewmate;

public sealed class NiceEraser : PortedRole, ISelfVoter, IGavelUser
{
    public static readonly SimpleRoleInfo RoleInfo =
        SimpleRoleInfo.Create(
            typeof(NiceEraser),
            player => new NiceEraser(player),
            CustomRoles.NiceEraser,
            () => RoleTypes.Crewmate,
            CustomRoleTypes.Crewmate,
            (int)Options.offsetId.Hamo + 33300,
            SetupOptionItem,
            "nicer",
            "#d0ff00"
        );

    private static OptionItem OptionMaxUseCount;
    private static OptionItem OptionVoteMode;
    private static OptionItem OptionTaskCount;
    private static OptionItem OptionOneMeetingMaximum;
    private static OptionItem OptionAwakening;

    private int maxUseCount;
    private int taskCount;
    private int oneMeetingMaximum;
    private AbilityVoteMode voteMode;

    private int usedCount;
    private int meetingUsedCount;
    private bool awakened;

    private readonly List<byte> queuedReformTargets = new();

    enum OptionName
    {
        NiceEraserMaxUseCount,
        NiceEraserVoteMode,
        NiceEraserTaskCount,
        NiceEraserOneMeetingMaximum,
    }

    private static void SetupOptionItem()
    {
        OptionMaxUseCount = IntegerOptionItem.Create(RoleInfo, OptionName.NiceEraserMaxUseCount, new(1, 99, 1), 1, false)
            .SetValueFormat(OptionFormat.Times);
        OptionVoteMode = StringOptionItem.Create(RoleInfo, OptionName.NiceEraserVoteMode, EnumHelper.GetAllNames<AbilityVoteMode>(), 1, false);
        OptionTaskCount = IntegerOptionItem.Create(RoleInfo, OptionName.NiceEraserTaskCount, new(0, 99, 1), 5, false);
        OptionOneMeetingMaximum = IntegerOptionItem.Create(RoleInfo, OptionName.NiceEraserOneMeetingMaximum, new(1, 99, 1), 1, false)
            .SetValueFormat(OptionFormat.Times);
        OptionAwakening = BooleanOptionItem.Create(RoleInfo, GeneralOption.AbilityAwakening, true, false);
    }

    public NiceEraser(PlayerControl player)
        : base(RoleInfo, player)
    {
        ReloadOptions();
        ResetRuntime();
    }

    public override void Add()
    {
        ReloadOptions();
        ResetRuntime();
    }

    private void ReloadOptions()
    {
        maxUseCount = OptionMaxUseCount.GetInt();
        taskCount = OptionTaskCount.GetInt();
        oneMeetingMaximum = OptionOneMeetingMaximum.GetInt();
        voteMode = (AbilityVoteMode)OptionVoteMode.GetValue();
        awakened = !OptionAwakening.GetBool() || taskCount <= 0;
    }

    private void ResetRuntime()
    {
        usedCount = 0;
        meetingUsedCount = 0;
        queuedReformTargets.Clear();
        SetMode(Player, false);
    }

    public override void OnStartMeeting()
    {
        meetingUsedCount = 0;
        SetMode(Player, false);
    }

    public override void AfterMeetingTasks()
    {
        if (!AmongUsClient.Instance.AmHost)
        {
            queuedReformTargets.Clear();
            return;
        }

        if (queuedReformTargets.Count <= 0) return;

        foreach (var targetId in queuedReformTargets.ToArray())
        {
            var target = Utils.GetPlayerById(targetId);
            if (target == null || target.Data.Disconnected || !target.IsAlive()) continue;

            var beforeRole = target.GetCustomRole();
            if (beforeRole == CustomRoles.Crewmate) continue;

            if (Walkure.TryRejectRoleChange(Player, target, Walkure.RoleChangeSource.Crewmate)) break;

            target.RpcChangeRole(CustomRoles.Crewmate);
            Utils.AddGameLog("NiceEraser", string.Format(GetString("NiceEraserReformLog"), Player.ColoredName(), target.ColoredName()));
            Logger.Info($"{Player.GetNameWithRole().RemoveHtmlTags()} reformed => {target.GetNameWithRole().RemoveHtmlTags()} ({beforeRole.Key()} -> Crewmate)", "NiceEraser");
        }

        queuedReformTargets.Clear();
        Utils.NotifyRoles();
    }

    public override bool OnCompleteTask()
    {
        if (!awakened && MyTaskState.HasCompletedEnoughCountOfTasks(taskCount))
        {
            awakened = true;
            SendRoleInfoNextMeeting(Player.PlayerId);
        }
        return true;
    }

    public override CustomRoles Misidentify() => awakened ? CustomRoles.NotAssigned : CustomRoles.Crewmate;

    private bool CanUseAbilityNow()
    {
        if (!Canuseability()) return false;
        if (!Player.IsAlive()) return false;
        if (!awakened) return false;
        if (!MyTaskState.HasCompletedEnoughCountOfTasks(taskCount)) return false;
        if (usedCount >= maxUseCount) return false;
        if (meetingUsedCount >= oneMeetingMaximum) return false;
        return true;
    }

    bool ISelfVoter.CanUseVoted() => CanUseAbilityNow();

    GavelState IGavelUser.Gavel => new(CanUseAbilityNow(), taskCount, maxUseCount - usedCount, meetingUsedCount >= oneMeetingMaximum);
    public override bool CheckAnyVote(byte votedForId, PlayerControl voter)
    {
        if (!Is(voter)) return true;
        if (!CanUseAbilityNow()) return true;

        if (voteMode == AbilityVoteMode.NomalVote)
        {
            if (votedForId == Player.PlayerId || votedForId == SkipId || votedForId >= 253) return true;
            TryQueueReform(votedForId);
            return false;
        }

        if (CheckSelfVoteMode(Player, votedForId, out var status))
        {
            if (status is VoteStatus.Self)
                Utils.SendMessage(string.Format(GetString("SkillMode"), GetString("Mode.NiceEraser"), GetString("Vote.NiceEraser")) + GetString("VoteSkillMode"), Player.PlayerId);
            if (status is VoteStatus.Skip)
                Utils.SendMessage(GetString("VoteSkillFin"), Player.PlayerId);
            if (status is VoteStatus.Vote)
                TryQueueReform(votedForId);

            SetMode(Player, status is VoteStatus.Self);
            return false;
        }

        return true;
    }

    private void TryQueueReform(byte votedForId)
    {
        var target = Utils.GetPlayerById(votedForId);
        if (target == null || target.Data.Disconnected || !target.IsAlive() || target.PlayerId == Player.PlayerId)
        {
            Utils.SendMessage(GetString("NiceEraserInvalidTarget"), Player.PlayerId);
            return;
        }
        if (target.GetRoleClass() is MadPsycho ms)
        {
            ms.Psycho(Player, 1, true);
            return;
        }
        if (queuedReformTargets.Contains(target.PlayerId))
        {
            Utils.SendMessage(GetString("NiceEraserAlreadyQueued"), Player.PlayerId);
            return;
        }

        if (usedCount >= maxUseCount || meetingUsedCount >= oneMeetingMaximum) return;

        usedCount++;
        meetingUsedCount++;
        queuedReformTargets.Add(target.PlayerId);

        Utils.NotifyRoles(SpecifySeer: Player);

        var oneMeetingLeft = oneMeetingMaximum - meetingUsedCount;
        var totalLeft = maxUseCount - usedCount;
        var msg = string.Format(GetString("NiceEraserQueued"), target.ColoredName())
            + "\n"
            + string.Format(GetString("RemainingOneMeetingCount"), oneMeetingLeft)
            + "\n"
            + string.Format(GetString("RemainingCount"), totalLeft)
            + (voteMode == AbilityVoteMode.SelfVote ? "\n\n" + GetString("VoteSkillFin") : "");
        Utils.SendMessage(msg, Player.PlayerId);
    }

    public override string GetProgressText(bool comms = false)
    {
        if (OptionAwakening.GetBool() && !awakened) return "";
        return Utils.ColorString(usedCount >= maxUseCount ? Color.gray : Color.cyan, $"({maxUseCount - usedCount})");
    }

    public override string GetLowerText(PlayerControl seer, PlayerControl seen = null, bool isForMeeting = false, bool isForHud = false)
    {
        seen ??= seer;
        if (!isForMeeting || seer.PlayerId != seen.PlayerId || seer.PlayerId != Player.PlayerId) return "";
        if (!CanUseAbilityNow()) return "";

        var key = voteMode == AbilityVoteMode.SelfVote ? "SelfVoteRoleInfoMeg" : "NomalVoteRoleInfoMeg";
        var mes = $"<color={RoleInfo.RoleColorCode}>{GetString(key)}</color>";
        return isForHud ? mes : $"<size=40%>{mes}</size>";
    }

    public override string GetMark(PlayerControl seer, PlayerControl seen = null, bool isForMeeting = false)
    {
        seen ??= seer;
        if (seer.PlayerId != Player.PlayerId) return "";
        if (!queuedReformTargets.Contains(seen.PlayerId)) return "";
        return "<color=#79c36a>◎</color>";
    }

}
