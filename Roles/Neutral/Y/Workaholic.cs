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
            () => OptionCanVent.GetBool() ? RoleTypes.Engineer : RoleTypes.Crewmate,
            CustomRoleTypes.Neutral,
            (int)Options.offsetId.NeuY + 100,
            SetupOptionItem,
            "ワーカホリック",
            "#008b8b",
            introSound: () => ShipStatus.Instance.CommonTasks.Where(task => task.TaskType == TaskTypes.FixWiring).FirstOrDefault().MinigamePrefab.OpenSound,
            flags: RoleFlags.KeepsTasksWhenDead
        );
    public Workaholic(PlayerControl player)
    : base(
        RoleInfo,
        player,
        () => (CannotWinAtDeath && !player.IsAlive()) ? HasTask.False : HasTask.ForRecompute
    )
    {
        Holdings.Subscribe(CustomRoleManager.EveryoneNeedsSeenNamesOthers, () => Seen || revealed);
        Seen = OptionSeen.GetBool();
        TaskSeen = OptionTaskSeen.GetBool();
        CannotWinAtDeath = OptionCannotWinAtDeath.GetBool();
        ventCooldown = OptionVentCooldown.GetFloat();
    }

    private static OptionItem OptionSeen;
    private static OptionItem OptionTaskSeen;
    private static OptionItem OptionCannotWinAtDeath;
    private static OptionItem OptionVentCooldown;
    private static OptionItem OptionCanVent, OptionRevealIfIdle, OptionRevealDelay;
    // 一定の時間タスクをしないでいて、役職が見えている間か
    private bool revealed;
    private float idleTime;
    private static bool anyRevealed;
    private static Options.OverrideTasksData Tasks;
    private static readonly (bool defo, int common, int Long, int Short) DefaultTasks = (true, 2, 5, 10);
    private enum OptionName
    {
        WorkaholicSeen,
        WorkaholicTaskSeen,
        WorkaholicCannotWinAtDeath,
        WorkaholicRevealIfIdle,
        WorkaholicRevealDelay,
    }
    public static bool Seen;
    public override bool ShowsRoleColorToAll(bool isMeeting) => Seen || revealed;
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
        OptionCanVent = BooleanOptionItem.Create(RoleInfo, GeneralOption.CanVent, true, false);
        OptionVentCooldown = FloatOptionItem.Create(RoleInfo, GeneralOption.VentCooldown, new(0f, 180f, 2.5f), 0f, false)
                .SetValueFormat(OptionFormat.Seconds);
        OptionRevealIfIdle = BooleanOptionItem.Create(RoleInfo, OptionName.WorkaholicRevealIfIdle, false, false);
        OptionRevealDelay = FloatOptionItem.Create(RoleInfo, OptionName.WorkaholicRevealDelay, new(5f, 60f, 5f), 20f, false, OptionRevealIfIdle)
                .SetValueFormat(OptionFormat.Seconds);
        // クルーより多いタスクを終えるのがこの役職の勝ち方なので、初めから専用の数にしておく
        Tasks = Options.OverrideTasksData.Create(RoleInfo, CustomRoles.Workaholic, DefaultTasks);
    }

    public override void ApplyGameOptions(IGameOptions opt)
    {
        AURoleOptions.EngineerCooldown = ventCooldown;
        AURoleOptions.EngineerInVentMaxTime = 0;
    }

    void Reveal(bool on)
    {
        idleTime = 0f;
        if (revealed == on) return;
        revealed = on;
        Utils.NotifyRoles();
    }
    public override void OnFixedUpdate(PlayerControl player)
    {
        if (!AmongUsClient.Instance.AmHost || !OptionRevealIfIdle.GetBool() || Seen || revealed) return;
        if (!GameStates.IsInTask || GameStates.Intro || !Player.IsAlive() || IsTaskFinished) return;
        idleTime += UnityEngine.Time.fixedDeltaTime;
        if (idleTime >= OptionRevealDelay.GetFloat()) Reveal(true);
    }
    public override void OnStartMeeting() => idleTime = 0f;
    public override bool OnCompleteTask()
    {
        if (AmongUsClient.Instance.AmHost) Reveal(false);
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
            // ここは終了判定を通らないので、役職の勝ちで終わらせない設定を自分で見る
            if (Options.NoGameEndByRole.GetBool()) return true;
            // 勝利優先度で、先に決まった勝者に負けている時は勝たない
            if (!CustomWinnerHolder.ResetAndSetAndChWinner(CustomWinner.Workaholic, Player.PlayerId)) return true;
            // 公証人に公証されていれば、勝ちを取り消して試合を続ける (ここは終了判定を通らないので、自分で見る)
            if (TownOfHostL.Roles.Crewmate.Notary.TryCancelDirectWin()) return true;
            GameManager.Instance.enabled = false;
            if (!AmongUsClient.Instance.AmHost) return true;
            GameEndChecker.StartEndGame(TownOfHostL.Core.Win.WinnerResolver.ResolveAdditional(GameOverReason.CrewmatesByTask));
        }
        return true;
    }

    public override void OverrideDisplayRoleNameAsSeen(PlayerControl seer, bool isMeeting, ref TownOfHostL.Core.RoleNameView view)
    {
        if (!Seen && !revealed) return;        
        view.Enabled = true;
        view.Replace(Utils.ColorString(Utils.GetRoleColor(CustomRoles.Workaholic), Utils.GetRoleName(CustomRoles.Workaholic)));
    }

}