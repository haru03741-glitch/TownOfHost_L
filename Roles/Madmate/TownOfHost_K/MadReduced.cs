using AmongUs.GameOptions;

using TownOfHostL.Roles.Core;
using TownOfHostL.Roles.Core.Interfaces;
using static TownOfHostL.Modules.MeetingVoteManager;

namespace TownOfHostL.Roles.Madmate;

public sealed class MadReduced : PortedRole, IKillFlashSeeable, IDeathReasonSeeable
{
    public static readonly SimpleRoleInfo RoleInfo =
        SimpleRoleInfo.Create(
            typeof(MadReduced),
            player => new MadReduced(player),
            CustomRoles.MadReduced,
            () => OptionCanVent.GetBool() ? RoleTypes.Engineer : RoleTypes.Crewmate,
            CustomRoleTypes.Madmate,
            (int)Options.offsetId.Hamo + 20800,
            SetupOptionItem,
            "mre",
            introSound: () => GetIntroSound(RoleTypes.Impostor)
        );
    public MadReduced(PlayerControl player)
    : base(
        RoleInfo,
        player
        )
    {
        canSeeKillFlash = Options.MadmateCanSeeKillFlash.GetBool();
        canSeeDeathReason = Options.MadmateCanSeeDeathReason.GetBool();
        Vote = OptionVote.GetInt();
        forvote = byte.MaxValue;
    }
    private static OptionItem OptionCanVent;
    private static OptionItem OptionVote;
    private static bool canSeeKillFlash;
    private static bool canSeeDeathReason;
    private static int Vote;
    bool Skill;
    byte forvote;
    enum OptionName
    {
        MadReduecdVote
    }

    public bool? CheckKillFlash(MurderInfo info) => canSeeKillFlash;
    public bool? CheckSeeDeathReason(PlayerControl seen) => canSeeDeathReason;
    public override CustomRoles TellResults(PlayerControl player) => Options.MadTellOpt();

    public static void SetupOptionItem()
    {
        OptionCanVent = BooleanOptionItem.Create(RoleInfo, GeneralOption.CanVent, false, false);
        OptionVote = IntegerOptionItem.Create(RoleInfo, OptionName.MadReduecdVote, new(1, 99, 1), 1, false)
            .SetValueFormat(OptionFormat.Votes);
    }
    public override (byte? votedForId, int? numVotes, bool doVote) ModifyVote(byte voterId, byte sourceVotedForId, bool isIntentional)
    {
        // 既定値
        var (votedForId, numVotes, doVote) = base.ModifyVote(voterId, sourceVotedForId, isIntentional);

        if (Options.firstturnmeeting && Options.FirstTurnMeetingCantability.GetBool() && MeetingStates.FirstMeeting) return (votedForId, numVotes, doVote);
        if (voterId == Player.PlayerId)
        {
            if (sourceVotedForId == NoVote)
            {
                Skill = false;
                numVotes = 1;
                forvote = 255;
            }
            else if (sourceVotedForId == Skip)
            {
                Skill = false;
                numVotes = 1;
                forvote = 255;
            }
            else if (sourceVotedForId == Player.PlayerId)
            {
                Skill = false;
                numVotes = 1;
                forvote = 255;
            }
            else
            {
                Skill = true;
                numVotes = Vote * -1;
                forvote = sourceVotedForId;
            }
        }
        return (votedForId, numVotes, doVote);
    }
    public override void OnStartMeeting()
    {
        if (!Player.IsAlive())
        {
            forvote = 255;
            Skill = false;
            return;
        }
        if (Skill)
        {
            var T = Utils.GetPlayerById(forvote);
            Voteresult += string.Format(GetString("Skill.MadReduced"), T.ColoredName(), $"<b> {Vote}</b>");
        }
    }
}
