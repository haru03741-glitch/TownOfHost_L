using AmongUs.GameOptions;

using TownOfHostL.Modules;
using TownOfHostL.Roles.Core;
using TownOfHostL.Roles.Core.Interfaces;

namespace TownOfHostL.Roles.Crewmate;
public sealed class Dictator : RoleBase, IGavelUser
{
    public static readonly SimpleRoleInfo RoleInfo =
        SimpleRoleInfo.Create(
            typeof(Dictator),
            player => new Dictator(player),
            CustomRoles.Dictator,
            () => GavelOn ? RoleTypes.Judge : RoleTypes.Crewmate,
            CustomRoleTypes.Crewmate,
            (int)Options.offsetId.CrewTOH + 900,
            SetupOptionItem,
            "ディクテーター",
            "#df9b00"
        );
    public Dictator(PlayerControl player)
    : base(
        RoleInfo,
        player
    )
    { }

    private static OptionItem OptionSelfVote;
    private static OptionItem OptionGavel;
    enum OptionName { DictatorSelfVote, UseGavelButton }
    private static void SetupOptionItem()
    {
        OptionSelfVote = BooleanOptionItem.Create(RoleInfo, OptionName.DictatorSelfVote, true, false);
        SaruWarningOption.AddTo(RoleInfo);
        OptionGavel = BooleanOptionItem.Create(RoleInfo, OptionName.UseGavelButton, true, false);
    }
    private static bool GavelOn => OptionGavel?.GetBool() ?? false;
    bool IGavelUser.UsesGavel => GavelOn;
    public override void ApplyGameOptions(IGameOptions opt)
    {
        if (GavelOn) AURoleOptions.JudgeTaskRequirementPercentage = 0f;
    }
    bool IGavelUser.GavelReady => true;
    void IGavelUser.OnGavel(PlayerControl target) => Exile(target);
    bool abilityArmed;
    public override bool CheckAnyVote(byte votedForId, PlayerControl voter)
    {
        if (!Is(voter)) return true;
        abilityArmed = false;
        if (!OptionSelfVote.GetBool())
        {
            abilityArmed = !GavelOn && Player.IsAlive() && SelfVoteManager.Canuseability();
            return true;
        }
        if (!(Player.IsAlive()) || !SelfVoteManager.Canuseability()) return true;
        var pick = SelfVoteManager.SelfVotePick(Player, votedForId, "Mode.Dictator", "Vote.Dictator");
        if (pick == SelfVoteManager.PickResult.Cancel) return false;
        abilityArmed = pick == SelfVoteManager.PickResult.Pick;
        return true;
    }
    public override (byte? votedForId, int? numVotes, bool doVote) ModifyVote(byte voterId, byte sourceVotedForId, bool isIntentional)
    {
        var (votedForId, numVotes, doVote) = base.ModifyVote(voterId, sourceVotedForId, isIntentional);
        var baseVote = (votedForId, numVotes, doVote);
        if (voterId == Player.PlayerId)
        {
            var armed = abilityArmed;
            abilityArmed = false;
            if (!armed) return baseVote;
        }
        if (!isIntentional || voterId != Player.PlayerId || sourceVotedForId == Player.PlayerId || sourceVotedForId >= 253 || !Player.IsAlive())
        {
            return baseVote;
        }
        Exile(Utils.GetPlayerById(sourceVotedForId));
        return (votedForId, numVotes, false);
    }
    private void Exile(PlayerControl target)
    {
        MeetingHudPatch.TryAddAfterMeetingDeathPlayers(CustomDeathReason.Suicide, Player.PlayerId);
        target.SetRealKiller(Player);
        MeetingVoteManager.Instance.ClearAndExile(Player.PlayerId, target.PlayerId);
    }

    public override string GetSuffix(PlayerControl seer, PlayerControl seen = null, bool isForMeeting = false)
    {
        if (!isForMeeting || !Player.IsAlive() || !TownOfHostL.Modules.SelfVoteManager.Canuseability()) return string.Empty;

        seen ??= seer;
        if (!Is(seer) || !Is(seen)) return "";

        return Translator.GetString(GavelOn ? "GavelHint" : OptionSelfVote.GetBool() ? "DictatorVote" : "NomalVoteRoleInfoMeg").Color(RoleInfo.RoleColor);
    }
}
