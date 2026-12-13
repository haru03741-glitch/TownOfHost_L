using System.Linq;
using AmongUs.GameOptions;

using TownOfHostL.Roles.Core;

namespace TownOfHostL.Roles.Neutral;

public sealed class Terrorist : RoleBase
{
    public static readonly SimpleRoleInfo RoleInfo =
        SimpleRoleInfo.Create(
            typeof(Terrorist),
            player => new Terrorist(player),
            CustomRoles.Terrorist,
            () => RoleTypes.Engineer,
            CustomRoleTypes.Neutral,
            (int)Options.offsetId.NeuTOH + 200,
            SetupOptionItem,
            "テロリスト",
            "#00ff00",
            introSound: () => ShipStatus.Instance.CommonTasks.Where(task => task.TaskType == TaskTypes.FixWiring).FirstOrDefault().MinigamePrefab.OpenSound
        );
    public Terrorist(PlayerControl player)
    : base(
        RoleInfo,
        player,
        () => HasTask.ForRecompute
    )
    {
        canSuicideWin = OptionCanSuicideWin.GetBool();
    }
    private static OptionItem OptionCanSuicideWin;
    private static Options.OverrideTasksData Tasks;
    private enum OptionName
    {
        CanTerroristSuicideWin
    }
    private static bool canSuicideWin;

    private static void SetupOptionItem()
    {
        OptionCanSuicideWin = BooleanOptionItem.Create(RoleInfo, OptionName.CanTerroristSuicideWin, false, false);
        // 20-23を使用
        Tasks = Options.OverrideTasksData.Create(RoleInfo);
    }

    public override void ApplyGameOptions(IGameOptions opt)
    {
        AURoleOptions.EngineerCooldown = 0;
        AURoleOptions.EngineerInVentMaxTime = 0;
    }
    public override void OnMurderPlayerAsTarget(MurderInfo info)
    {
        Logger.Info($"{Player.GetRealName()}はTerroristだった", nameof(Terrorist));
        if (CanWin())
        {
            MyState.DeathReason = CustomDeathReason.Suicide;
            Win();
        }
    }
    public override void OnExileWrapUp(NetworkedPlayerInfo exiled, ref bool DecidedWinner)
    {
        if (exiled.PlayerId != Player.PlayerId)
        {
            return;
        }

        if (CanWin() && Win()) DecidedWinner = true;
    }
    public bool CanWin()
    {
        if (!canSuicideWin && MyState.IsSuicide())
        {
            return false;
        }
        return IsTaskFinished;
    }
    // 勝った時に全員を爆破しない (勝利優先度で、同時に勝った陣営と比べられるように)
    public bool Win() => CustomWinnerHolder.ResetAndSetAndChWinner(CustomWinner.Terrorist, Player.PlayerId);
}
