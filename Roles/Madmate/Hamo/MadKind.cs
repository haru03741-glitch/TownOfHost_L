using AmongUs.GameOptions;
using TownOfHostL.Roles.Core;
using TownOfHostL.Roles.Core.Interfaces;

namespace TownOfHostL.Roles.Madmate;

// マッドカインド: タスクを終わらせると、インポスターとは勝てなくなる代わりにクルーメイトとして勝てるマッドメイト。
// 死亡した時は、その時点でタスクが終わっていればクルーメイトとして、終わっていなければインポスター陣営として勝てる。
public sealed class MadKind : PortedRole, IKillFlashSeeable, IDeathReasonSeeable
{
    public static readonly SimpleRoleInfo RoleInfo =
        SimpleRoleInfo.Create(
            typeof(MadKind),
            player => new MadKind(player),
            CustomRoles.MadKind,
            () => OptionCanVent.GetBool() ? RoleTypes.Engineer : RoleTypes.Crewmate,
            CustomRoleTypes.Madmate,
            (int)Options.offsetId.Hamo + 992400,
            SetupOptionItem,
            "mkd",
            "#FF1919",
            introSound: () => GetIntroSound(RoleTypes.Impostor)
        );

    public MadKind(PlayerControl player)
    : base(RoleInfo, player, () => HasTask.ForRecompute)
    {
        canSeeKillFlash = Options.MadmateCanSeeKillFlash.GetBool();
        canSeeDeathReason = Options.MadmateCanSeeDeathReason.GetBool();
        diedWithTasksDone = null;
    }

    private static OptionItem OptionCanVent;
    private static bool canSeeKillFlash;
    private static bool canSeeDeathReason;
    // 死亡した時にタスクが終わっていたか(生きている間は null)
    private bool? diedWithTasksDone;

    public bool? CheckKillFlash(MurderInfo info) => canSeeKillFlash;
    public bool? CheckSeeDeathReason(PlayerControl seen) => canSeeDeathReason;
    public override CustomRoles TellResults(PlayerControl player) => Options.MadTellOpt();

    private static void SetupOptionItem()
    {
        OptionCanVent = BooleanOptionItem.Create(RoleInfo, GeneralOption.CanVent, false, false);
        // コモン3・ロング3・ショート4
        Options.OverrideTasksData.Create(RoleInfo, RoleInfo.RoleName, tasks: (true, 3, 3, 4));
    }

    // クルーメイト側に寝返ったか(生きていれば今のタスク、死んでいれば死んだ時のタスクで決まる)
    private bool IsCrewSide => diedWithTasksDone ?? IsTaskFinished;

    public override void OnPlayerDead(PlayerControl player)
    {
        if (player != Player || diedWithTasksDone != null) return;
        diedWithTasksDone = IsTaskFinished;
    }

    public override bool OnCompleteTask()
    {
        if (IsTaskFinished) Utils.NotifyRoles(SpecifySeer: Player);
        return true;
    }

    public override void CheckWinner(GameOverReason reason)
    {
        if (!IsCrewSide) return; // タスクが終わっていなければ、普通のマッドメイトと同じ
        var id = Player.PlayerId;
        if (CustomWinnerHolder.WinnerTeam == CustomWinner.Impostor)
        {
            CustomWinnerHolder.WinnerIds.Remove(id);
            CustomWinnerHolder.CantWinPlayerIds.Add(id);
        }
        else if (CustomWinnerHolder.WinnerTeam == CustomWinner.Crewmate)
        {
            CustomWinnerHolder.WinnerIds.Add(id);
            CustomWinnerHolder.CantWinPlayerIds.Remove(id);
        }
    }

    public override string GetProgressText(bool comms = false)
        => IsCrewSide ? Utils.ColorString(Palette.CrewmateBlue, $" {GetString("MadKind.CrewSide")}") : "";
}
