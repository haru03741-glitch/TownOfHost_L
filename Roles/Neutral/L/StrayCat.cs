using System.Linq;
using AmongUs.GameOptions;
using UnityEngine;
using TownOfHostL.Roles.Core;
using TownOfHostL.Roles.Core.Interfaces;
using static TownOfHostL.Translator;

namespace TownOfHostL.Roles.Neutral;

// 迷い猫: 最後に自分へ投票してくれた人に懐く。試合の終わりに、懐いた人が勝っていれば一緒に勝つ (追加勝利)。
// 懐く相手は、自分へ票が入るたびに新しい人へ替わる。誰にも投票されないままなら、設定で「負け」か「クルーの勝ちに乗る」。
// 設定で、迷い猫への票を数えない (追放されない)・懐いた人の名前や陣営が分かる・生き残りが要る、を決められる。
public sealed class StrayCat : RoleBase, IAdditionalWinner
{
    public static readonly SimpleRoleInfo RoleInfo =
        SimpleRoleInfo.Create(
            typeof(StrayCat),
            player => new StrayCat(player),
            CustomRoles.StrayCat,
            () => RoleTypes.Crewmate,
            CustomRoleTypes.Neutral,
            (int)Options.offsetId.NeuL + 600,
            SetupOptionItem,
            "sc",
            "#d9a066"
        );

    public StrayCat(PlayerControl player)
    : base(RoleInfo, player, () => HasTask.False)
    {
    }

    private static OptionItem OptionNeedSurvive, OptionVotesDontCount, OptionNoVoter, OptionKnowVoter, OptionKnowTeam, OptionSelfVoteNotCount;
    private enum OptionName { StrayCatNeedSurvive, StrayCatVotesDontCount, StrayCatNoVoter, StrayCatKnowVoter, StrayCatKnowTeam, StrayCatSelfVoteNotCount }
    private static readonly string[] NoVoterModes = { "StrayCatNoVoter.Lose", "StrayCatNoVoter.Crew" };

    private static void SetupOptionItem()
    {
        OptionNeedSurvive = BooleanOptionItem.Create(RoleInfo, OptionName.StrayCatNeedSurvive, false, false);
        OptionVotesDontCount = BooleanOptionItem.Create(RoleInfo, OptionName.StrayCatVotesDontCount, false, false);
        OptionNoVoter = StringOptionItem.Create(RoleInfo, OptionName.StrayCatNoVoter, NoVoterModes, 0, false);
        OptionKnowVoter = BooleanOptionItem.Create(RoleInfo, OptionName.StrayCatKnowVoter, true, false);
        OptionKnowTeam = BooleanOptionItem.Create(RoleInfo, OptionName.StrayCatKnowTeam, false, false, OptionKnowVoter);
        OptionSelfVoteNotCount = BooleanOptionItem.Create(RoleInfo, OptionName.StrayCatSelfVoteNotCount, true, false);
    }

    // 懐いている人
    private byte owner = byte.MaxValue;
    private byte newOwnerThisMeeting = byte.MaxValue;

    // 票を数える時に、迷い猫へ入った票を見る (数え終わる順に呼ばれるので、後から入った票の人が「最後」)
    public override (byte? votedForId, int? numVotes, bool doVote) ModifyVote(byte voterId, byte sourceVotedForId, bool isIntentional)
    {
        var (votedForId, numVotes, doVote) = base.ModifyVote(voterId, sourceVotedForId, isIntentional);
        if (sourceVotedForId != Player.PlayerId || !Player.IsAlive()) return (votedForId, numVotes, doVote);
        if (voterId == Player.PlayerId)
        {
            if (OptionSelfVoteNotCount.GetBool()) return (votedForId, OptionVotesDontCount.GetBool() ? 0 : numVotes, doVote);
        }
        else
        {
            var voter = Utils.GetPlayerById(voterId);
            if (voter != null && voter.IsAlive() && !voter.Is(CustomRoles.StrayCat))
            {
                owner = voterId;
                newOwnerThisMeeting = voterId;
                Logger.Info($"{Player.GetNameWithRole()} が {voter.GetNameWithRole()} に懐いた", nameof(StrayCat));
            }
        }
        if (OptionVotesDontCount.GetBool()) numVotes = 0;
        return (votedForId, numVotes, doVote);
    }

    public override void AfterMeetingTasks()
    {
        if (newOwnerThisMeeting == byte.MaxValue) return;
        var pc = Utils.GetPlayerById(newOwnerThisMeeting);
        newOwnerThisMeeting = byte.MaxValue;
        if (pc == null || !OptionKnowVoter.GetBool() || !Player.IsAlive()) return;
        var text = string.Format(GetString("StrayCatNewOwner"), pc.ColoredName());
        if (OptionKnowTeam.GetBool()) text += "\n" + string.Format(GetString("StrayCatOwnerTeam"), TeamName(pc));
        Utils.SendMessage(text, Player.PlayerId, Utils.ColorString(RoleInfo.RoleColor, GetString("StrayCat")));
        Utils.NotifyRoles(SpecifySeer: Player);
    }

    private static string TeamName(PlayerControl pc)
    {
        var role = pc.GetCustomRole();
        if (role.IsImpostor() || role.IsMadmate()) return Utils.ColorString(Palette.ImpostorRed, GetString("StrayCatTeam.Impostor"));
        if (role.IsNeutral()) return Utils.ColorString(Color.gray, GetString("StrayCatTeam.Neutral"));
        return Utils.ColorString(Palette.CrewmateBlue, GetString("StrayCatTeam.Crew"));
    }

    public bool CheckWin(ref CustomRoles winnerRole)
    {
        if (OptionNeedSurvive.GetBool() && !Player.IsAlive()) return false;
        if (owner == byte.MaxValue)
            return OptionNoVoter.GetValue() == 1 && CustomWinnerHolder.WinnerTeam == CustomWinner.Crewmate;
        if (CustomWinnerHolder.WinnerIds.Contains(owner)) return true;
        var pc = Utils.GetPlayerById(owner);
        if (pc == null || pc.Is(CustomRoles.StrayCat)) return false;
        return CustomWinnerHolder.WinnerRoles.Contains(pc.GetCustomRole());
    }

    // 懐いた人の名前の横に、自分にだけ肉球を出す
    public override string GetMark(PlayerControl seer, PlayerControl seen = null, bool isForMeeting = false)
    {
        seen ??= seer;
        if (!Is(seer) || owner == byte.MaxValue || seen.PlayerId != owner || !OptionKnowVoter.GetBool()) return "";
        return Utils.ColorString(RoleInfo.RoleColor, "♥");
    }

    public override string GetProgressText(bool comms = false)
        => Utils.ColorString(owner == byte.MaxValue ? Color.gray : RoleInfo.RoleColor, owner == byte.MaxValue ? "(?)" : "(♥)");
}
