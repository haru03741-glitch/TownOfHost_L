using TownOfHostL.Modules;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using AmongUs.GameOptions;
using TownOfHostL.Roles.Core;
using TownOfHostL.Roles.Core.Interfaces;

using static TownOfHostL.Utils;
using static TownOfHostL.Translator;

namespace TownOfHostL.Roles.Crewmate;
public sealed class FortuneTeller : RoleBase, IGavelUser
{
    public static readonly SimpleRoleInfo RoleInfo =
         SimpleRoleInfo.Create(
            typeof(FortuneTeller),
            player => new FortuneTeller(player),
            CustomRoles.FortuneTeller,
            () => RoleTypes.Crewmate,
            CustomRoleTypes.Crewmate,
            (int)Options.offsetId.CrewY + 1100,
            SetupOptionItem,
            "占い師",
            "#9370db"
        );
    public FortuneTeller(PlayerControl player)
    : base(
        RoleInfo,
        player
    )
    {
        NumOfForecast = OptionNumOfForecast.GetInt();
        ForecastTaskTrigger = OptionForecastTaskTrigger.GetInt();
        CanForecastNoDeadBody = OptionCanForecastNoDeadBody.GetBool();
        ConfirmCamp = OptionConfirmCamp.GetBool();
        KillerOnly = OptionKillerOnly.GetBool();

        ForecastTarget = null;
        ForecastResult = new();
    }

    public static OptionItem OptionNumOfForecast;
    public static OptionItem OptionForecastTaskTrigger;
    private static OptionItem OptionCanForecastNoDeadBody;
    public static OptionItem OptionConfirmCamp;
    private static OptionItem OptionKillerOnly;
    public static OptionItem OptionVoteMode;
    enum OptionName
    {
        FortuneTellerNumOfForecast,
        TaskTrigger,
        FortuneTellerCanForecastNoDeadBody,
        FortuneTellerConfirmCamp,
        FortuneTellerKillerOnly,
        AbilityVotemode,
    }

    private static int NumOfForecast;
    private static int ForecastTaskTrigger;
    private static bool CanForecastNoDeadBody;
    private static bool ConfirmCamp;
    private static bool KillerOnly;

    private PlayerControl ForecastTarget = null;
    private Dictionary<byte, PlayerControl> ForecastResult = new();

    private static void SetupOptionItem()
    {
        OptionNumOfForecast = IntegerOptionItem.Create(RoleInfo, OptionName.FortuneTellerNumOfForecast, new(1, 20, 1), 2, false)
            .SetValueFormat(OptionFormat.Times);
        OptionForecastTaskTrigger = IntegerOptionItem.Create(RoleInfo, OptionName.TaskTrigger, new(0, 20, 1), 5, false)
            .SetValueFormat(OptionFormat.Pieces);
        OptionCanForecastNoDeadBody = BooleanOptionItem.Create(RoleInfo, OptionName.FortuneTellerCanForecastNoDeadBody, false, false);
        OptionConfirmCamp = BooleanOptionItem.Create(RoleInfo, OptionName.FortuneTellerConfirmCamp, true, false);
        OptionKillerOnly = BooleanOptionItem.Create(RoleInfo, OptionName.FortuneTellerKillerOnly, true, false);
        OptionVoteMode = StringOptionItem.Create(RoleInfo, OptionName.AbilityVotemode, new[] { "NomalVote", "SelfVote" }, 1, false);
        SaruWarningOption.AddTo(RoleInfo);
        Options.OverrideTasksData.Create(RoleInfo);
    }

    public override bool NeedsSeenNames => HasForecastResult();

    bool abilityArmed;
    GavelState IGavelUser.Gavel => new(CanAbilityVote(), ForecastTaskTrigger, NumOfForecast - ForecastResult.Count, Why: TaskFinished() && ForecastResult.Count < NumOfForecast ? GetString("GavelNeedDead") : null);
    public override bool CheckAnyVote(byte votedForId, PlayerControl voter)
    {
        if (!Is(voter)) return true;
        abilityArmed = false;
        if (!(CanAbilityVote()) || !SelfVoteManager.Canuseability()) return true;
        if (OptionVoteMode.GetValue() == 0) return abilityArmed = true;
        var pick = SelfVoteManager.SelfVotePick(Player, votedForId, "Mode.Divied", "Vote.Divied");
        if (pick == SelfVoteManager.PickResult.Cancel) return false;
        abilityArmed = pick == SelfVoteManager.PickResult.Pick;
        return true;
    }
    public override (byte? votedForId, int? numVotes, bool doVote) ModifyVote(byte voterId, byte sourceVotedForId, bool isIntentional)
    {
        var baseVote = base.ModifyVote(voterId, sourceVotedForId, isIntentional);
        if (isIntentional && voterId == Player.PlayerId)
        {
            var armed = abilityArmed;
            abilityArmed = false;
            if (!armed) return baseVote;
        }
        if (isIntentional && voterId == Player.PlayerId && sourceVotedForId != Player.PlayerId && sourceVotedForId < 253 && Player.IsAlive())
        {
            VoteForecastTarget(sourceVotedForId);
        }
        return baseVote;
    }
    bool TaskFinished() => IsTaskFinished || MyTaskState.CompletedTasksCount >= ForecastTaskTrigger;
    bool CanAbilityVote() => Player.IsAlive() && ForecastResult.Count < NumOfForecast && TaskFinished()
        && !(!CanForecastNoDeadBody && !GameData.Instance.AllPlayers.ToArray().Any(x => x.IsDead));

    private void VoteForecastTarget(byte targetId)
    {
        if (!CanForecastNoDeadBody &&
            !GameData.Instance.AllPlayers.ToArray().Any(x => x.IsDead))
        {
            Logger.Info($"VoteForecastTarget NotForecast NoDeadBody player: {Player.name}, targetId: {targetId}", "FortuneTeller");
            return;
        }
        if (!TaskFinished())
        {
            Logger.Info($"VoteForecastTarget NotForecast LessTasks player: {Player.name}, targetId: {targetId}, task: {MyTaskState.CompletedTasksCount}/{ForecastTaskTrigger}", "FortuneTeller");
            return;
        }

        var target = GetPlayerById(targetId);
        if (target == null || !target.IsAlive()) return;
        if (ForecastResult.ContainsKey(targetId)) return;

        ForecastTarget = target;
        Logger.Info($"SetForecastTarget player: {Player.name}, target: {ForecastTarget.name}", "FortuneTeller");
    }
    public override void OnReportDeadBody(PlayerControl reporter, NetworkedPlayerInfo target)
    {
        SetForecastResult();
    }
    private void SetForecastResult()
    {
        if (ForecastTarget == null) return;
        if (!ForecastTarget.IsAlive() || ForecastResult.Count >= NumOfForecast)
        {
            Logger.Info($"SetForecastResult NotSet player: {Player?.name}, target: {ForecastTarget?.name} dead: {ForecastTarget?.Data.IsDead}, disconnected: {ForecastTarget?.Data.Disconnected}, canCount: {NumOfForecast}", "FortuneTeller");
            ForecastTarget = null;
            return;
        }

        ForecastResult[ForecastTarget.PlayerId] = ForecastTarget;
        var canSeeRole = ForecastTarget.GetRoleClass() is IKiller;
        Logger.Info($"SetForecastResult SetTarget player: {Player?.name}, target: {ForecastTarget.name}, canSeeRole: {canSeeRole}", "FortuneTeller");

        ForecastTarget = null;
    }
    public bool HasForecastResult() => ForecastResult.Count > 0;
    private int ForecastLimit => NumOfForecast - ForecastResult.Count;
    public override string GetProgressText(bool comms = false)
    {
        if (!TaskFinished()) return string.Empty;
        return ColorString(ForecastLimit > 0 ? RoleInfo.RoleColor : Color.gray, $"[{ForecastLimit}]");
    }
    public override string GetMark(PlayerControl seer, PlayerControl seen, bool isForMeeting = false)
    {
        if (seen == null || !isForMeeting) return string.Empty;
        return ForecastResult.ContainsKey(seen.PlayerId) ? Utils.ColorString(RoleInfo.RoleColor, "★") : string.Empty;
    }
    public override void OverrideDisplayRoleNameAsSeer(PlayerControl seen, bool isMeeting, ref TownOfHostL.Core.RoleNameView view)
    {
        if (!isMeeting) return;
        if (!ForecastResult.ContainsKey(seen.PlayerId)) return;
        if (KillerOnly &&
            !TownOfHostL.Core.PlayerTraits.IsKillerForDivination(seen)) return;

        view.Enabled = true;

        if (!ConfirmCamp) return;

        view.Replace(TownOfHostL.Core.NameParts.TeamText(seen));
    }
    public override bool KnowsRoleColorOf(PlayerControl target, bool isMeeting)
    {
        if (!isMeeting) return false;
        if (!ForecastResult.ContainsKey(target.PlayerId)) return false;
        if (ConfirmCamp) return false;
        if (KillerOnly &&
            !TownOfHostL.Core.PlayerTraits.IsKillerForDivination(target)) return false;
        return true;
    }

    public override string GetSuffix(PlayerControl seer, PlayerControl seen = null, bool isForMeeting = false)
    {
        if (!CanAbilityVote() || !isForMeeting || !TownOfHostL.Modules.SelfVoteManager.Canuseability()) return string.Empty;

        seen ??= seer;
        if (!Is(seer) || !Is(seen)) return "";

        return GetString(OptionVoteMode.GetValue() == 0 ? "NomalVoteRoleInfoMeg" : "ForecastVote").Color(RoleInfo.RoleColor);
    }
}