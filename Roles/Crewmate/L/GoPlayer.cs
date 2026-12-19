using AmongUs.GameOptions;
using TownOfHostL.Modules;
using TownOfHostL.Roles.Core;
using static TownOfHostL.Translator;

namespace TownOfHostL.Roles.Crewmate;

// 碁打ち: 会議中に自投票で碁打ちのモードに入り、2 人に続けて投票して「石を置く」。
// 次の会議の始めに 2 人とも生きていれば、その会議では自分の票が 2 票になる。どちらかが死んでいたら (追放も含む)、その会議では自分の票が 0 票になる。
// 石を置けるのは 1 回の会議で 1 度まで。選んでいる間の票は数えない。
public sealed class GoPlayer : RoleBase
{
    public static readonly SimpleRoleInfo RoleInfo =
        SimpleRoleInfo.Create(
            typeof(GoPlayer),
            player => new GoPlayer(player),
            CustomRoles.GoPlayer,
            () => RoleTypes.Crewmate,
            CustomRoleTypes.Crewmate,
            (int)Options.offsetId.CrewL + 900,
            SetupOptionItem,
            "go",
            "#c8c8b4"
        );

    public GoPlayer(PlayerControl player)
    : base(RoleInfo, player)
    {
        usesLeft = OptionNumOfUse.GetInt();
    }

    private static OptionItem OptionNumOfUse;
    private enum OptionName { GoPlayerNumOfUse }

    private static void SetupOptionItem()
    {
        OptionNumOfUse = IntegerOptionItem.Create(RoleInfo, OptionName.GoPlayerNumOfUse, new(1, 15, 1), 15, false)
            .SetValueFormat(OptionFormat.Times);
    }

    private int usesLeft;
    private byte first = byte.MaxValue;
    // 置いた石 (2 人) と、置いた会議の日
    private byte stoneA = byte.MaxValue, stoneB = byte.MaxValue;
    private int placedDay = -1;
    // この会議の自分の票の数 (-1 はふつう)
    private int votesThisMeeting = -1;
    private int votesDay = -1;

    private bool CanUse => Player.IsAlive() && usesLeft > 0 && placedDay != MeetingStates.Day && SelfVoteManager.Canuseability();

    public override void OnStartMeeting()
    {
        first = byte.MaxValue;
        // 前の会議で置いた石を見る
        if (stoneA == byte.MaxValue || placedDay == MeetingStates.Day || !Player.IsAlive()) return;
        var a = Utils.GetPlayerById(stoneA);
        var b = Utils.GetPlayerById(stoneB);
        bool alive = a != null && a.IsAlive() && b != null && b.IsAlive();
        votesThisMeeting = alive ? 2 : 0;
        votesDay = MeetingStates.Day;
        string an = a?.ColoredName() ?? "?", bn = b?.ColoredName() ?? "?";
        stoneA = stoneB = byte.MaxValue;
        Logger.Info($"{Player.GetNameWithRole()}: 石の 2 人は {(alive ? "生きている → 2 票" : "どちらかが死んだ → 0 票")}", nameof(GoPlayer));
        _ = new LateTask(() => Utils.SendMessage(string.Format(GetString(alive ? "GoPlayerAlive" : "GoPlayerDead"), an, bn), Player.PlayerId,
            Utils.ColorString(RoleInfo.RoleColor, GetString("GoPlayer"))), 3f, "GoPlayer Result");
    }

    public override bool CheckAnyVote(byte votedForId, PlayerControl voter)
    {
        if (!Is(voter) || !CanUse) return true;
        var pick = SelfVoteManager.SelfVotePick(Player, votedForId, "GoPlayerMode", "GoPlayerVote");
        if (pick == SelfVoteManager.PickResult.Cancel)
        {
            first = byte.MaxValue;
            return false;
        }
        if (pick == SelfVoteManager.PickResult.Pass) return true;
        var target = Utils.GetPlayerById(votedForId);
        if (target == null || !target.IsAlive())
        {
            SelfVoteManager.SetMode(Player, true);
            return false;
        }
        if (first == byte.MaxValue || first == votedForId)
        {
            first = votedForId;
            SelfVoteManager.SetMode(Player, true);
            Utils.SendMessage(string.Format(GetString("GoPlayerFirst"), target.ColoredName()), Player.PlayerId,
                Utils.ColorString(RoleInfo.RoleColor, GetString("GoPlayer")));
            return false;
        }
        var a = Utils.GetPlayerById(first);
        first = byte.MaxValue;
        if (a == null || !a.IsAlive()) return false;
        usesLeft--;
        stoneA = a.PlayerId;
        stoneB = target.PlayerId;
        placedDay = MeetingStates.Day;
        Utils.SendMessage(string.Format(GetString("GoPlayerPlaced"), a.ColoredName(), target.ColoredName()), Player.PlayerId,
            Utils.ColorString(RoleInfo.RoleColor, GetString("GoPlayer")));
        Logger.Info($"{Player.GetNameWithRole()}: {a.GetNameWithRole()} と {target.GetNameWithRole()} に石を置いた", nameof(GoPlayer));
        Utils.NotifyRoles(SpecifySeer: Player, ForceLoop: false);
        return false;
    }

    public override (byte? votedForId, int? numVotes, bool doVote) ModifyVote(byte voterId, byte sourceVotedForId, bool isIntentional)
    {
        var (votedForId, numVotes, doVote) = base.ModifyVote(voterId, sourceVotedForId, isIntentional);
        if (voterId == Player.PlayerId && votesDay == MeetingStates.Day && votesThisMeeting >= 0)
        {
            if (votesThisMeeting == 0) doVote = false;
            else numVotes = votesThisMeeting;
        }
        return (votedForId, numVotes, doVote);
    }

    public override int? UsesRemaining => usesLeft;
    public override bool StealOneUse()
    {
        if (usesLeft <= 0) return false;
        usesLeft--;
        return true;
    }

    public override string GetProgressText(bool comms = false)
    {
        string state = stoneA != byte.MaxValue ? "●" : votesDay == MeetingStates.Day && votesThisMeeting >= 0 ? $"×{votesThisMeeting}" : "";
        return Utils.ColorString(usesLeft > 0 ? RoleInfo.RoleColor : UnityEngine.Color.gray, $"({usesLeft}){state}");
    }

    public override string GetSuffix(PlayerControl seer, PlayerControl seen = null, bool isForMeeting = false)
    {
        seen ??= seer;
        if (!isForMeeting || !Is(seer) || !Is(seen) || !CanUse) return "";
        return GetString("GoPlayerSuffix").Color(RoleInfo.RoleColor);
    }
}
