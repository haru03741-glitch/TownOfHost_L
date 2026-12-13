using System.Linq;
using AmongUs.GameOptions;
using UnityEngine;

using TownOfHostL.Roles.Core;
namespace TownOfHostL.Roles.Neutral;

public sealed class Workaholic : RoleBase
{
    public static readonly SimpleRoleInfo RoleInfo =
         SimpleRoleInfo.Create(
            typeof(Workaholic),
            player => new Workaholic(player),
            CustomRoles.Workaholic,
            () => RoleTypes.Engineer,
            CustomRoleTypes.Neutral,
            (int)Options.offsetId.NeuY + 100,
            SetupOptionItem,
            "ワーカホリック",
            "#008b8b",
            introSound: () => ShipStatus.Instance.CommonTasks.Where(task => task.TaskType == TaskTypes.FixWiring).FirstOrDefault().MinigamePrefab.OpenSound
        );
    public Workaholic(PlayerControl player)
    : base(
        RoleInfo,
        player,
        () => (CannotWinAtDeath && player.Data.IsDead) ? HasTask.False : HasTask.ForRecompute
    )
    {
        Holdings.Subscribe(CustomRoleManager.EveryoneNeedsSeenNamesOthers, () => Seen);
        Seen = OptionSeen.GetBool();
        TaskSeen = OptionTaskSeen.GetBool();
        CannotWinAtDeath = OptionCannotWinAtDeath.GetBool();
        ventCooldown = OptionVentCooldown.GetFloat();
    }

    private static OptionItem OptionSeen;
    private static OptionItem OptionTaskSeen;
    private static OptionItem OptionCannotWinAtDeath;
    private static OptionItem OptionVentCooldown;
    private static Options.OverrideTasksData Tasks;
    private enum OptionName
    {
        WorkaholicSeen,
        WorkaholicTaskSeen,
        WorkaholicCannotWinAtDeath,
    }
    public static bool Seen;
    public override bool ShowsRoleColorToAll(bool isMeeting) => Seen;
    public static bool TaskSeen;
    public override bool ShowsTaskProgressToAll => Seen && TaskSeen;
    public override bool KeepsOwnNameInSyncColorMeeting => true;
    private static bool CannotWinAtDeath;
    private static float ventCooldown;

    private static void SetupOptionItem()
    {
        OptionSeen = BooleanOptionItem.Create(RoleInfo, OptionName.WorkaholicSeen, true, false);
        OptionTaskSeen = BooleanOptionItem.Create(RoleInfo, OptionName.WorkaholicTaskSeen, true, false, OptionSeen);
        OptionCannotWinAtDeath = BooleanOptionItem.Create(RoleInfo, OptionName.WorkaholicCannotWinAtDeath, false, false);
        OptionVentCooldown = FloatOptionItem.Create(RoleInfo, GeneralOption.VentCooldown, new(0f, 180f, 2.5f), 0f, false)
                .SetValueFormat(OptionFormat.Seconds);
        // 20-23を使用
        Tasks = Options.OverrideTasksData.Create(RoleInfo);
    }

    public override void ApplyGameOptions(IGameOptions opt)
    {
        AURoleOptions.EngineerCooldown = ventCooldown;
        AURoleOptions.EngineerInVentMaxTime = 0;
    }

    public override bool OnCompleteTask()
    {
        // 終わりを送り始めた後 (ほかの勝ちや、同時に終えたもう 1 人のワーカホリック) は、終わりの流れを重ねない
        if (IsTaskFinished && !(CannotWinAtDeath && !Player.IsAlive()) && !GameEndChecker.EndingStarted)
        {   //全タスク完了で、死亡後勝利無効でない場合
            //生存者は全員爆破
            //foreach (var otherPlayer in Main.AllAlivePlayerControls)
            //{
            //    if (otherPlayer == Player) continue;

            //    otherPlayer.SetRealKiller(Player);
            //    Kill.Suicide(otherPlayer);
            //    var playerState = PlayerState.GetByPlayerId(otherPlayer.PlayerId);
            //    playerState.DeathReason = CustomDeathReason.Bombed;
            //    playerState.SetDead();
            //}
            // 勝利優先度で、先に決まった勝者に負けている時は勝たない
            if (!CustomWinnerHolder.ResetAndSetAndChWinner(CustomWinner.Workaholic, Player.PlayerId)) return true;
            GameManager.Instance.enabled = false;
            if (!AmongUsClient.Instance.AmHost) return true;
            GameEndChecker.StartEndGame(TownOfHostL.Core.Win.WinnerResolver.ResolveAdditional(GameOverReason.CrewmatesByTask));
        }
        return true;
    }

    public override void OverrideDisplayRoleNameAsSeen(PlayerControl seer, bool isMeeting, ref TownOfHostL.Core.RoleNameView view)
    {
        if (!Seen) return;        
        view.Enabled = true;
        view.Replace(Utils.ColorString(Utils.GetRoleColor(CustomRoles.Workaholic), Utils.GetRoleName(CustomRoles.Workaholic)));
    }

}