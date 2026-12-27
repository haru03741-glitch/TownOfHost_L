using System;
using System.Collections.Generic;
using System.Linq;

using AmongUs.GameOptions;
using TownOfHostL.Modules;
using TownOfHostL.Patches;
using TownOfHostL.Roles.Core;
using TownOfHostL.Roles.Core.Interfaces;
using static TownOfHostL.Translator;

namespace TownOfHostL.Roles.Crewmate;

public sealed class Reversal : PortedRole
{
    public static readonly SimpleRoleInfo RoleInfo =
        SimpleRoleInfo.Create(
            typeof(Reversal),
            player => new Reversal(player),
            CustomRoles.Reversal,
            () => OptionCanUseVent?.GetBool() == true ? RoleTypes.Engineer : RoleTypes.Crewmate,
            CustomRoleTypes.Crewmate,
            (int)Options.offsetId.Hamo + 25300,
            SetupOptionItem,
            "rvs",
            "#ff69b4"
        );

    public Reversal(PlayerControl player) : base(RoleInfo, player)
    {
        Holdings.SubscribeShared(CustomRoleManager.MarkOthers, OtherMark);
    }

    public static OptionItem OptionRequiredTaskCount;
    public static OptionItem OptionMeetingSeconds;
    public static OptionItem OptionCanUseVent;
    private enum OptionName
    {
        ReversalRequiredTaskCount,
        ReversalMeetingSeconds,
        ReversalCanUseVent,
    }

    private static readonly HashSet<byte> PendingMeetingPlayerIds = new();
    private static readonly HashSet<byte> ActiveMeetingPlayerIds = new();
    private static readonly HashSet<byte> LockedSelectionPlayerIds = new();
    private static readonly Dictionary<byte, HashSet<byte>> SelectedTargetIds = new();

    private static void SetupOptionItem()
    {
        OptionRequiredTaskCount = IntegerOptionItem.Create(RoleInfo, OptionName.ReversalRequiredTaskCount, new(0, 99, 1), 6, false);
        OptionMeetingSeconds = FloatOptionItem.Create(RoleInfo, OptionName.ReversalMeetingSeconds, new(10f, 350f, 1f), 30f, false)
            .SetValueFormat(OptionFormat.Seconds);
        OptionCanUseVent = BooleanOptionItem.Create(RoleInfo, OptionName.ReversalCanUseVent, false, false);
    }

    public static bool MeetsCondition(PlayerControl player)
    {
        if (player == null) return false;
        var completed = player.GetPlayerTaskState()?.CompletedTasksCount ?? 0;
        return completed >= OptionRequiredTaskCount.GetInt();
    }

    public static int GetMeetingSeconds()
        => (int)OptionMeetingSeconds.GetFloat();

    public static bool IsInReversalMeeting(byte playerId)
        => ActiveMeetingPlayerIds.Contains(playerId);

    public static bool IsAnyReversalMeeting()
        => ActiveMeetingPlayerIds.Count > 0;

    public static bool IsSelectionLocked(byte playerId)
        => LockedSelectionPlayerIds.Contains(playerId);

    public static bool IsSelectedTarget(byte reversalPlayerId, byte targetPlayerId)
        => SelectedTargetIds.TryGetValue(reversalPlayerId, out var targets) && targets.Contains(targetPlayerId);

    [Attributes.GameModuleInitializer]
    public static void Init()
    {
        PendingMeetingPlayerIds.Clear();
        ActiveMeetingPlayerIds.Clear();
        LockedSelectionPlayerIds.Clear();
        SelectedTargetIds.Clear();
    }

    public override bool VotingResults(ref NetworkedPlayerInfo Exiled, ref bool IsTie,
        Dictionary<byte, int> vote, byte[] mostVotedPlayers, bool ClearAndExile)
    {
        if (!AmongUsClient.Instance.AmHost) return false;

        if (IsInReversalMeeting(Player.PlayerId))
        {
            Exiled = null;
            IsTie = false;
            return true;
        }

        if (ClearAndExile || Exiled == null || IsTie) return false;
        if (Exiled.PlayerId != Player.PlayerId || !Player.IsAlive()) return false;
        if (PendingMeetingPlayerIds.Contains(Player.PlayerId)) return false;
        if (!MeetsCondition(Player)) return false;

        PendingMeetingPlayerIds.Add(Player.PlayerId);
        Exiled = null;
        IsTie = false;
        return true;
    }

    public override bool CheckAnyVote(byte votedForId, PlayerControl voter)
    {
        if (!IsInReversalMeeting(Player.PlayerId)) return true;
        if (voter == null) return false;

        if (!IsSelectionLocked(Player.PlayerId))
            return voter.PlayerId == Player.PlayerId && votedForId < 15;

        return IsSelectedTarget(Player.PlayerId, votedForId);
    }

    public static void OnSelfVoteGuess(PlayerControl reversalPlayer, PlayerControl guessedTarget)
    {
        if (!AmongUsClient.Instance.AmHost || reversalPlayer == null) return;
        var reversalId = reversalPlayer.PlayerId;
        if (!IsInReversalMeeting(reversalId) || IsSelectionLocked(reversalId)) return;

        if (guessedTarget != null && guessedTarget.PlayerId == reversalId)
        {
            FinalizeTargetSelection(reversalPlayer);
            return;
        }

        if (guessedTarget == null || !guessedTarget.IsAlive()) return;

        var targets = GetOrCreateSelectedTargets(reversalId);
        if (!targets.Add(guessedTarget.PlayerId))
        {
            targets.Remove(guessedTarget.PlayerId);
            Utils.SendMessage(
                string.Format(GetString("ReversalTargetRemoved"), guessedTarget.ColoredName(), targets.Count),
                reversalId,
                GetString("ReversalMeeting"));
            return;
        }

        Utils.SendMessage(
            string.Format(GetString("ReversalTargetSelected"), guessedTarget.ColoredName(), targets.Count),
            reversalId,
            GetString("ReversalMeeting"));
    }

    public static void FinalizeTargetSelection(PlayerControl reversalPlayer)
    {
        if (!AmongUsClient.Instance.AmHost || reversalPlayer == null) return;
        var reversalId = reversalPlayer.PlayerId;
        if (!IsInReversalMeeting(reversalId) || IsSelectionLocked(reversalId)) return;

        var targets = GetOrCreateSelectedTargets(reversalId);
        targets.RemoveWhere(id =>
        {
            var target = Utils.GetPlayerById(id);
            return target == null || !target.IsAlive();
        });

        if (targets.Count == 0)
        {
            Utils.SendMessage(GetString("ReversalTargetRequired"), reversalId, GetString("ReversalMeeting"));
            return;
        }

        LockedSelectionPlayerIds.Add(reversalId);
        Utils.SendMessage(
            string.Format(GetString("ReversalTargetLocked"), targets.Count),
            reversalId,
            GetString("ReversalMeeting"));
        Utils.NotifyRoles(ForceLoop: true, NoCache: true);
    }

    public override void AfterMeetingTasks()
    {
        if (!AmongUsClient.Instance.AmHost) return;

        if (IsInReversalMeeting(Player.PlayerId))
        {
            ResolveReversalMeeting();
            return;
        }

        if (!PendingMeetingPlayerIds.Remove(Player.PlayerId)) return;
        if (!Player.IsAlive()) return;
        StartReversalMeeting(2f);
    }

    private void StartReversalMeeting(float delay)
    {
        ActiveMeetingPlayerIds.Add(Player.PlayerId);
        LockedSelectionPlayerIds.Remove(Player.PlayerId);
        SelectedTargetIds[Player.PlayerId] = new();

        After(() =>
        {
            if (!IsInReversalMeeting(Player.PlayerId) || !Player.IsAlive()) return;

            _ = new LateTask(() => Utils.AllPlayerKillFlash(), 1f, "Reversal.KillFlash", true);
            ReportDeadBodyPatch.ExReportDeadBody(Player, null, false, "ReversalMeeting", RoleInfo.RoleColorCode);
            Utils.SendMessage(GetString("ReversalMeetingAnnounce"), title: GetString("ReversalMeeting"));
            Utils.SendMessage(GetString("ReversalTargetGuide"), Player.PlayerId, GetString("ReversalMeeting"));
        }, delay, "Reversal.Meeting");
    }

    public override bool OnEnterVent(PlayerPhysics physics, int ventId)
    {
        if (OptionCanUseVent?.GetBool() != true) return true;
        if (!AmongUsClient.Instance.AmHost) return false;
        if (!Player.IsAlive() || GameStates.IsMeeting || IsAnyReversalMeeting() || PendingMeetingPlayerIds.Contains(Player.PlayerId)) return false;
        if (MeetsCondition(Player))
        {
            Utils.AddGameLog("Reversal", string.Format(GetString("Reversal.LogVent"), Player.ColoredName()));
            StartReversalMeeting(0.3f);
        }
        else
        {
            Utils.AddGameLog("Reversal", string.Format(GetString("Reversal.LogFailed"), Player.ColoredName()));
            var state = PlayerState.GetByPlayerId(Player.PlayerId);
            if (state != null) state.DeathReason = CustomDeathReason.Suicide;
            Player.SetRealKiller(Player);
            Kill.Suicide(Player);
        }
        return false;
    }

    public override string GetLowerText(PlayerControl seer, PlayerControl seen = null, bool isForMeeting = false, bool isForHud = false)
    {
        seen ??= seer;
        if (!isForMeeting || seer == null || seen == null) return "";
        if (seer.PlayerId != Player.PlayerId || seen.PlayerId != Player.PlayerId) return "";
        if (!IsInReversalMeeting(Player.PlayerId)) return "";

        var key = IsSelectionLocked(Player.PlayerId)
            ? "ReversalMeetingLockedLowerText"
            : "ReversalMeetingSelectLowerText";
        var message = $"<color={RoleInfo.RoleColorCode}>{GetString(key)}</color>";
        return isForHud ? message : $"<size=55%>{message}</size>";
    }

    public static string OtherMark(PlayerControl seer, PlayerControl seen, bool isForMeeting = false)
    {
        if (!isForMeeting || seen == null) return "";
        if (ActiveMeetingPlayerIds.Any(id => IsSelectionLocked(id) && IsSelectedTarget(id, seen.PlayerId)))
            return $"<color={RoleInfo.RoleColorCode}>Ω</color>";
        return "";
    }

    private static HashSet<byte> GetOrCreateSelectedTargets(byte reversalPlayerId)
    {
        if (!SelectedTargetIds.TryGetValue(reversalPlayerId, out var targets))
        {
            targets = new();
            SelectedTargetIds[reversalPlayerId] = targets;
        }
        return targets;
    }

    private void ResolveReversalMeeting()
    {
        var reversalId = Player.PlayerId;
        var targets = GetOrCreateSelectedTargets(reversalId)
            .Where(id => Utils.GetPlayerById(id)?.IsAlive() == true)
            .ToArray();

        var allTargetsAreImpostors = IsSelectionLocked(reversalId)
            && targets.Length > 0
            && targets.All(id => Utils.GetPlayerById(id).GetCustomRole().IsImpostor());

        if (allTargetsAreImpostors)
        {
            foreach (var targetId in targets)
                Utils.GetPlayerById(targetId)?.SetRealKiller(Player);

            MeetingHudPatch.TryAddAfterMeetingDeathPlayers(CustomDeathReason.Vote, targets);
            if (CustomWinnerHolder.ResetAndSetAndChWinner(CustomWinner.Crewmate, reversalId))
                CustomWinnerHolder.WinnerIds.Add(reversalId);
        }
        else
        {
            Player.SetRealKiller(Player);
            MeetingHudPatch.TryAddAfterMeetingDeathPlayers(CustomDeathReason.Suicide, reversalId);
        }

        ActiveMeetingPlayerIds.Remove(reversalId);
        LockedSelectionPlayerIds.Remove(reversalId);
        SelectedTargetIds.Remove(reversalId);

        _ = new LateTask(
            () => Utils.NotifyRoles(ForceLoop: true, NoCache: true),
            Main.LagTime,
            "Reversal.NotifyAfter");
    }
}
