using AmongUs.GameOptions;

using TownOfHostL.Modules;
using TownOfHostL.Roles.Core;
using TownOfHostL.Roles.Core.Interfaces;
using static TownOfHostL.Modules.SelfVoteManager;

namespace TownOfHostL.Roles.Crewmate;

public sealed class President : PortedRole, ISelfVoter
{
    public static readonly SimpleRoleInfo RoleInfo =
        SimpleRoleInfo.Create(
            typeof(President),
            player => new President(player),
            CustomRoles.President,
            () => RoleTypes.Crewmate,
            CustomRoleTypes.Crewmate,
            (int)Options.offsetId.Hamo + 39250,
            SetupOptionItem,
            "pre",
            "#20b2aa"
        );

    public President(PlayerControl player)
    : base(
        RoleInfo,
        player
    )
    {
    }

    static OptionItem OptionShowUsedLabel;
    static OptionItem OptionShowBeforeUse;

    enum OptionName
    {
        PresidentShowUsedLabel,
        PresidentShowBeforeUse
    }

    static void SetupOptionItem()
    {
        OptionShowUsedLabel = BooleanOptionItem.Create(RoleInfo, OptionName.PresidentShowUsedLabel, true, false);
        OptionShowBeforeUse = BooleanOptionItem.Create(RoleInfo, OptionName.PresidentShowBeforeUse, false, false)
            .SetParent(OptionShowUsedLabel);
    }

    private bool usedAbility;

    private string pendingExileAnnounce;

    bool ISelfVoter.CanUseVoted() => false;

    public override bool CheckAnyVote(byte votedForId, PlayerControl voter)
    {
        if (usedAbility || !Canuseability()) return true;

        if (Is(voter))
        {
            if (CheckSelfVoteMode(Player, votedForId, out var status))
            {
                if (status is VoteStatus.Self)
                    Utils.SendMessage(string.Format(GetString("SkillMode"), GetString("Mode.President"), GetString("Vote.President")) + GetString("VoteSkillMode"), Player.PlayerId);
                if (status is VoteStatus.Skip)
                    Utils.SendMessage(GetString("VoteSkillFin"), Player.PlayerId);
                if (status is VoteStatus.Vote)
                {
                    ExecuteForceExile(votedForId);
                }
                SetMode(Player, status is VoteStatus.Self);
                return status is VoteStatus.Vote;
            }
        }

        return true;
    }

    public override (byte? votedForId, int? numVotes, bool doVote) ModifyVote(byte voterId, byte sourceVotedForId, bool isIntentional)
    {
        var (votedForId, numVotes, doVote) = base.ModifyVote(voterId, sourceVotedForId, isIntentional);
                var baseVote = (votedForId, numVotes, doVote);
        var target = sourceVotedForId < 253 ? Utils.GetPlayerById(sourceVotedForId) : null;
        if (usedAbility || !isIntentional || !doVote || !Canuseability() || voterId != Player.PlayerId
            || sourceVotedForId == Player.PlayerId || sourceVotedForId >= 253 || !Player.IsAlive()
            || target == null || !target.IsAlive())

        {
            return baseVote;
        }

        ExecuteForceExile(sourceVotedForId);
        return (votedForId, numVotes, false);
    }

    private void ExecuteForceExile(byte targetId)
    {
        var target = Utils.GetPlayerById(targetId);
        if (target == null || !target.IsAlive() || target.PlayerId == Player.PlayerId) return;

        usedAbility = true;

        MeetingHudPatch.TryAddAfterMeetingDeathPlayers(CustomDeathReason.Vote, targetId);
        target.SetRealKiller(Player);
        MeetingVoteManager.Instance.ClearAndExile(Player.PlayerId, targetId);

        pendingExileAnnounce = string.Format(GetString("President.ExileAnnounce"), Player.ColoredName(), target.ColoredName());

        Utils.AddGameLog("President", string.Format(GetString("President.log"), Player.ColoredName(), target.ColoredName()));
    }

    public override void OnStartMeeting()
    {
        if (pendingExileAnnounce == null) return;

        Utils.SendMessage(pendingExileAnnounce);
        pendingExileAnnounce = null;
    }

    protected override void RoleNameAsSeen(PlayerControl seer, ref bool enabled, ref UnityEngine.Color roleColor, ref string roleText, ref bool addon)
    {
        seer ??= Player;
        if (seer == Player) return;
        if (!OptionShowUsedLabel.GetBool() || !Player.IsAlive()) return;
        if (!usedAbility && !OptionShowBeforeUse.GetBool()) return;

        enabled = true;
        addon = false;
        roleColor = StringHelper.CodeColor("#FFD700");
        roleText = GetString("President.UsedLabel");
    }

    public override string GetLowerText(PlayerControl seer, PlayerControl seen = null, bool isForMeeting = false, bool isForHud = false)
    {
        seen ??= seer;

        if (isForMeeting && Player.IsAlive() && !usedAbility && seer.PlayerId == seen.PlayerId && Canuseability())
        {
            var mes = $"<color={RoleInfo.RoleColorCode}>{GetString("SelfVoteRoleInfoMeg")}</color>";
            return isForHud ? mes : $"<size=40%>{mes}</size>";
        }

        return "";
    }
}
