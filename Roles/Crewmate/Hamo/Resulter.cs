using AmongUs.GameOptions;

using TownOfHostL.Roles.Core;
using TownOfHostL.Roles.Core.Interfaces;
using static TownOfHostL.Modules.SelfVoteManager;

namespace TownOfHostL.Roles.Crewmate;

// ===== リザルター (Resulter) =====
// イントロ：その会議の行方は...
// 陣営：クルーメイト / 置き換え：クルーメイト
//
// 会議中に自投票する事で、そのターン誰かが吊られた時、吊られた人の役職を皆に公開する。
// スキップだった場合は何も起こらない(設定によっては使用回数は減る)。
public sealed class Resulter : PortedRole, ISelfVoter
{
    public static readonly SimpleRoleInfo RoleInfo =
        SimpleRoleInfo.Create(
            typeof(Resulter),
            player => new Resulter(player),
            CustomRoles.Resulter,
            () => RoleTypes.Crewmate,
            CustomRoleTypes.Crewmate,
            (int)Options.offsetId.Hamo + 96200,
            SetupOptionItem,
            "Rst",
            "#F5A623"
        );

    public Resulter(PlayerControl player) : base(RoleInfo, player)
    {
        maxUseCount = OptionUseCount.GetInt();
        taskCountToUnlock = OptionTaskCountToUnlock.GetInt();
        taskCountToSelfAware = OptionTaskCountToSelfAware.GetInt();
        consumeOnSkip = OptionConsumeOnSkip.GetBool();

        remainingUses = maxUseCount;
        isArmedThisMeeting = false;
    }

    static OptionItem OptionUseCount;
    static OptionItem OptionTaskCountToUnlock;
    static OptionItem OptionTaskCountToSelfAware;
    static OptionItem OptionConsumeOnSkip;

    enum OptionName
    {
        ResulterUseCount,
        ResulterTaskCountToUnlock,
        ResulterTaskCountToSelfAware,
        ResulterConsumeOnSkip,
    }

    private readonly int maxUseCount;
    private readonly int taskCountToUnlock;
    private readonly int taskCountToSelfAware;
    private readonly bool consumeOnSkip;

    private int remainingUses;
    // このターン、自投票によって能力を「セット」しているか
    private bool isArmedThisMeeting;

    static void SetupOptionItem()
    {
        OptionUseCount = IntegerOptionItem.Create(RoleInfo, OptionName.ResulterUseCount,
            new(1, 99, 1), 3, false)
            .SetValueFormat(OptionFormat.Times);
        OptionTaskCountToUnlock = IntegerOptionItem.Create(RoleInfo, OptionName.ResulterTaskCountToUnlock,
            new(0, 255, 1), 5, false)
            .SetValueFormat(OptionFormat.Pieces);
        OptionTaskCountToSelfAware = IntegerOptionItem.Create(RoleInfo, OptionName.ResulterTaskCountToSelfAware,
            new(0, 255, 1), 3, false)
            .SetValueFormat(OptionFormat.Pieces);
        OptionConsumeOnSkip = BooleanOptionItem.Create(RoleInfo, OptionName.ResulterConsumeOnSkip, true, false);
    }

    bool ISelfVoter.CanUseVoted() => false;

    private bool CanUseAbility()
    {
        if (!Player.IsAlive() || remainingUses <= 0) return false;
        // 自覚するまでのタスク数に達していない場合、能力そのものを使えない。
        if (taskCountToSelfAware > 0 && MyTaskState.CompletedTasksCount < taskCountToSelfAware) return false;
        // 能力解放に必要なタスク数が設定されている場合、それを満たすまで使用不可。
        if (taskCountToUnlock > 0 && MyTaskState.CompletedTasksCount < taskCountToUnlock) return false;
        return true;
    }

    public override bool CheckAnyVote(byte votedForId, PlayerControl voter)
    {
        if (!Is(voter) || !Canuseability() || !CanUseAbility()) return true;

        if (CheckSelfVoteMode(Player, votedForId, out var status))
        {
            if (status is VoteStatus.Self)
            {
                isArmedThisMeeting = true;
                Utils.SendMessage(GetString("Resulter.Ready"), Player.PlayerId);
                SetMode(Player, false);
                return false;
            }

            if (status is VoteStatus.Skip)
            {
                isArmedThisMeeting = false;
                SetMode(Player, false);
                return false;
            }
        }

        return true;
    }

    public override void OnStartMeeting()
    {
        isArmedThisMeeting = false;
    }

    public override void OnExileWrapUp(NetworkedPlayerInfo exiled, ref bool DecidedWinner)
    {
        if (!isArmedThisMeeting) return;
        isArmedThisMeeting = false;

        if (exiled is null || exiled.PlayerId == byte.MaxValue)
        {
            // スキップだった場合は何も起こらない(設定によっては使用回数のみ減らす)。
            if (consumeOnSkip) remainingUses--;
            return;
        }

        remainingUses--;

        var roleName = Utils.GetRoleName(exiled.GetCustomRole());
        Utils.SendMessage(string.Format(GetString("Resulter.RevealResult"), exiled.PlayerName, roleName));

        Utils.AddGameLog("Resulter",
            string.Format(GetString("Resulter.LogReveal"), Player.ColoredName(), exiled.PlayerName, roleName));
    }

    public override string GetLowerText(PlayerControl seer, PlayerControl seen = null, bool isForMeeting = false, bool isForHud = false)
    {
        seen ??= seer;
        if (!isForMeeting || !Is(seer) || seer.PlayerId != seen.PlayerId || !Player.IsAlive()) return "";

        // 自覚するまでのタスク数に達していない場合、能力自体を教えない(通常のクルーメイトの表示のまま)。
        if (taskCountToSelfAware > 0 && MyTaskState.CompletedTasksCount < taskCountToSelfAware) return "";

        var prefix = isForHud ? "" : "<size=60%>";
        var c = RoleInfo.RoleColorCode;

        if (!CanUseAbility() && remainingUses <= 0)
            return $"{prefix}<color={c}>{GetString("Resulter.NoUses")}</color>";

        if (taskCountToUnlock > 0 && MyTaskState.CompletedTasksCount < taskCountToUnlock)
            return $"{prefix}<color={c}>{GetString("Resulter.Locked")}</color>";

        var stateText = isArmedThisMeeting ? GetString("Resulter.Ready") : GetString("Resulter.HowTo");
        return $"{prefix}<color={c}>{string.Format(GetString("Resulter.Uses"), stateText, remainingUses)}</color>";
    }

}
