using AmongUs.GameOptions;
using UnityEngine;
using TownOfHostL.Core.Win;
using TownOfHostL.Modules;
using TownOfHostL.Roles.Core;
using TownOfHostL.Roles.Core.Interfaces;
using static TownOfHostL.Translator;

namespace TownOfHostL.Roles.Neutral;

// 平和主義者: 誰も追放されない会議が決めた回数続くと、平和を達成する。勝ち方は設定で決める
// (勝った陣営と一緒に勝つ・その場で単独で勝つ・試合の終わりに勝ちを奪う)。
public sealed class Pacifist : RoleBase, IAdditionalWinner, ISoloWinner
{
    public static readonly SimpleRoleInfo RoleInfo =
        SimpleRoleInfo.Create(
            typeof(Pacifist),
            player => new Pacifist(player),
            CustomRoles.Pacifist,
            () => RoleTypes.Crewmate,
            CustomRoleTypes.Neutral,
            (int)Options.offsetId.NeuL + 900,
            SetupOptionItem,
            "pcf",
            "#9fd8c4"
        );

    public Pacifist(PlayerControl player)
    : base(RoleInfo, player, () => HasTask.False)
    {
    }

    private static OptionItem OptionGoal, OptionOnExile, OptionCountTie, OptionCountDeath, OptionCountOwnButton, OptionSkipVotes, OptionWinMode, OptionNeedSurvive, OptionKeepAfterDone, OptionTellAll, OptionLooksCrew;
    private enum OptionName
    {
        PacifistGoal,
        PacifistOnExile,
        PacifistCountTie,
        PacifistCountDeath,
        PacifistCountOwnButton,
        PacifistSkipVotes,
        PacifistWinMode,
        PacifistNeedSurvive,
        PacifistKeepAfterDone,
        PacifistTellAll,
        PacifistLooksCrew,
    }
    private static readonly string[] ExileModes = { "PacifistOnExile.Reset", "PacifistOnExile.Minus", "PacifistOnExile.Keep" };
    private const int ExileReset = 0, ExileMinus = 1;
    private static readonly string[] WinModes = { "PacifistWinMode.Share", "PacifistWinMode.Solo", "PacifistWinMode.TakeOver" };
    private const int WinShare = 0, WinSolo = 1, WinTakeOver = 2;

    private static void SetupOptionItem()
    {
        OptionGoal = IntegerOptionItem.Create(RoleInfo, OptionName.PacifistGoal, new(1, 15, 1), 3, false).KeepRule()
            .SetValueFormat(OptionFormat.Times);
        OptionOnExile = StringOptionItem.Create(RoleInfo, OptionName.PacifistOnExile, ExileModes, ExileReset, false);
        OptionCountTie = BooleanOptionItem.Create(RoleInfo, OptionName.PacifistCountTie, true, false);
        OptionCountDeath = BooleanOptionItem.Create(RoleInfo, OptionName.PacifistCountDeath, true, false);
        OptionCountOwnButton = BooleanOptionItem.Create(RoleInfo, OptionName.PacifistCountOwnButton, false, false);
        OptionSkipVotes = IntegerOptionItem.Create(RoleInfo, OptionName.PacifistSkipVotes, new(1, 15, 1), 1, false).KeepRule()
            .SetValueFormat(OptionFormat.Votes);
        OptionWinMode = StringOptionItem.Create(RoleInfo, OptionName.PacifistWinMode, WinModes, WinShare, false);
        OptionNeedSurvive = BooleanOptionItem.Create(RoleInfo, OptionName.PacifistNeedSurvive, true, false);
        OptionKeepAfterDone = BooleanOptionItem.Create(RoleInfo, OptionName.PacifistKeepAfterDone, true, false);
        OptionTellAll = BooleanOptionItem.Create(RoleInfo, OptionName.PacifistTellAll, false, false);
        OptionLooksCrew = BooleanOptionItem.Create(RoleInfo, OptionName.PacifistLooksCrew, false, false);
    }

    private int peace;
    private bool done;
    private bool resolved = true;
    // 前の会議の後に誰かが死んだ / 自分がボタンで開いた会議
    private bool someoneDied, ownButton;

    private static string Title => Utils.ColorString(RoleInfo.RoleColor, GetString("Pacifist"));

    public override CustomRoles TellResults(PlayerControl player)
        => OptionLooksCrew.GetBool() ? CustomRoles.Crewmate : CustomRoles.NotAssigned;

    public override void OnReportDeadBody(PlayerControl reporter, NetworkedPlayerInfo target)
        => ownButton = target == null && reporter != null && reporter.PlayerId == Player.PlayerId;

    public override void OnPlayerDead(PlayerControl player)
    {
        if (GameStates.IsInTask && !GameStates.IsMeeting && player != null && player.PlayerId != CustomRoleManager.ExileWrapUpPlayerId) someoneDied = true;
    }

    public override void OnStartMeeting() => resolved = false;

    // 自分のスキップを、決めた票の数にする
    public override (byte? votedForId, int? numVotes, bool doVote) ModifyVote(byte voterId, byte sourceVotedForId, bool isIntentional)
    {
        var (votedForId, numVotes, doVote) = base.ModifyVote(voterId, sourceVotedForId, isIntentional);
        if (voterId == Player.PlayerId && sourceVotedForId == MeetingVoteManager.Skip) numVotes = OptionSkipVotes.GetInt();
        return (votedForId, numVotes, doVote);
    }

    // 会議明けの処理は 1 回の会議で 2 度来るので、1 度目で決める
    public override void AfterMeetingTasks()
    {
        if (resolved || !AmongUsClient.Instance.AmHost) return;
        resolved = true;
        bool died = someoneDied, own = ownButton;
        someoneDied = ownButton = false;
        var exiledId = MeetingVoteManager.LastExiledId;
        if (!Player.IsAlive() || exiledId == Player.PlayerId || (done && OptionKeepAfterDone.GetBool())) return;

        var before = peace;
        if (exiledId != byte.MaxValue)
        {
            peace = OptionOnExile.GetValue() switch { ExileReset => 0, ExileMinus => Mathf.Max(0, peace - 1), _ => peace };
        }
        else if ((MeetingVoteManager.LastWasTie && !OptionCountTie.GetBool()) || (died && !OptionCountDeath.GetBool()) || (own && !OptionCountOwnButton.GetBool()))
        {
            // 数えない会議: 増えも減りもしない
            Utils.SendMessage(string.Format(GetString("PacifistNotCounted"), peace, OptionGoal.GetInt()), Player.PlayerId, Title);
            return;
        }
        else peace++;

        done = peace >= OptionGoal.GetInt();
        Logger.Info($"{Player.GetNameWithRole()}: 平和 {before} → {peace}/{OptionGoal.GetInt()}", nameof(Pacifist));
        if (done) Utils.AddGameLog(nameof(Pacifist), string.Format(GetString("PacifistLogDone"), Player.ColoredName()));
        if (done && OptionWinMode.GetValue() == WinSolo)
        {
            CustomWinnerHolder.ResetAndSetAndChWinner(CustomWinner.Pacifist, Player.PlayerId);
            return;
        }
        if (peace != before)
            Utils.SendMessage(done ? GetString(OptionWinMode.GetValue() == WinTakeOver ? "PacifistDoneTakeOver" : "PacifistDone")
                : string.Format(GetString(peace > before ? "PacifistCounted" : "PacifistBroken"), peace, OptionGoal.GetInt()), Player.PlayerId, Title);
        if (OptionTellAll.GetBool() && peace > before)
            foreach (var pc in Main.AllAlivePlayerControls)
                if (pc.PlayerId != Player.PlayerId) Utils.SendMessage(string.Format(GetString("PacifistTellAllMessage"), peace, OptionGoal.GetInt()), pc.PlayerId, Title);
        Utils.NotifyRoles(SpecifySeer: Player);
    }

    private bool Achieved => done && (!OptionNeedSurvive.GetBool() || Player.IsAlive());

    public bool CheckWin(ref CustomRoles winnerRole)
        => Achieved && CustomWinnerHolder.WinnerTeam != CustomWinner.Default && !CustomWinnerHolder.WinnerIds.Contains(Player.PlayerId);

    public SoloWinTier SoloWinTier => SoloWinTier.Survival;
    public bool CheckSoloWin(WinnerResolver.Context ctx, out CustomWinner winner)
    {
        winner = CustomWinner.Pacifist;
        return OptionWinMode.GetValue() == WinTakeOver && Achieved;
    }

    public override string GetProgressText(bool comms = false)
        => done ? Utils.ColorString(RoleInfo.RoleColor, "(✓)") : Utils.ColorString(Player.IsAlive() ? RoleInfo.RoleColor : Color.gray, $"({peace}/{OptionGoal.GetInt()})");
}
