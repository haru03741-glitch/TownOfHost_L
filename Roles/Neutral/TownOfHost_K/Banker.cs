using AmongUs.GameOptions;
using Hazel;
using TownOfHostL.Roles.Core;
using TownOfHostL.Roles.Core.Interfaces;

namespace TownOfHostL.Roles.Neutral;

public sealed class Banker : PortedRole, IKiller, IAdditionalWinner
{
    //Memo
    //バランスがいまいちわからないので要調整
    public static readonly SimpleRoleInfo RoleInfo =
        SimpleRoleInfo.Create(
            typeof(Banker),
            player => new Banker(player),
            CustomRoles.Banker,
            () => RoleTypes.Engineer,
            CustomRoleTypes.Neutral,
            (int)Options.offsetId.Hamo + 50300,
            SetUpOptionItem,
            "bu",
            "#489972",
            true,
            introSound: () => GetIntroSound(RoleTypes.Tracker),
            flags: RoleFlags.NeutralKiller
        );
    public Banker(PlayerControl player)
    : base(
        RoleInfo,
        player,
        () => HasTask.ForRecompute
    )
    {
        TaskMode = true;
        HaveCoin = FarstCoin.GetInt();
        IsDead = false;
        ac_coins = (0, 0);
    }
    static OptionItem FarstCoin;
    static OptionItem KillCoolDown;
    static OptionItem KillAddCoin;
    static OptionItem TaskAddCoin;
    static OptionItem AddWinCoin;
    static OptionItem ChengeCoin;
    static OptionItem TurnRemoveCoin;
    static OptionItem DieCanWin;
    static OptionItem DieRemoveCoin;
    static OptionItem DieRemoveTurn;
    enum Option
    {
        BankerFarstCoin,
        BankerTaskAddCoin,
        BankerKillAddCoin,
        BankerChengeCoin,
        BankerTranRemoveCoin,
        BankerDieCanWin,
        BankerDieRemoveCoin,
        BankerDieRemoveTurn,
        BankerWincoin,
    }
    bool TaskMode;
    int HaveCoin;
    (int addcoin, int removecoin) ac_coins;
    bool IsDead;
    static void SetUpOptionItem()
    {
        FarstCoin = IntegerOptionItem.Create(RoleInfo, Option.BankerFarstCoin, new(1, 100, 1), 5, false);
        TaskAddCoin = IntegerOptionItem.Create(RoleInfo, Option.BankerTaskAddCoin, new(1, 100, 1), 5, false);
        KillAddCoin = IntegerOptionItem.Create(RoleInfo, Option.BankerKillAddCoin, new(1, 100, 1), 15, false);
        ChengeCoin = IntegerOptionItem.Create(RoleInfo, Option.BankerChengeCoin, new(0, 100, 1), 5, false);
        TurnRemoveCoin = IntegerOptionItem.Create(RoleInfo, Option.BankerTranRemoveCoin, new(0, 100, 1), 3, false);
        AddWinCoin = IntegerOptionItem.Create(RoleInfo, Option.BankerWincoin, new(1, 100, 1), 60, false);
        DieCanWin = BooleanOptionItem.Create(RoleInfo, Option.BankerDieCanWin, true, false);
        DieRemoveCoin = IntegerOptionItem.Create(RoleInfo, Option.BankerDieRemoveCoin, new(1, 100, 1), 30, false, DieCanWin);
        DieRemoveTurn = IntegerOptionItem.Create(RoleInfo, Option.BankerDieRemoveTurn, new(1, 100, 1), 10, false, DieCanWin);
        KillCoolDown = FloatOptionItem.Create(RoleInfo, GeneralOption.KillCooldown, new(0f, 180f, 0.5f), 15f, false).SetValueFormat(OptionFormat.Seconds);
        Options.OverrideTasksData.Create(RoleInfo);
        RoleAddAddons.Create(RoleInfo);
    }
    public bool CanUseSabotageButton() => false;
    public bool CanUseKillButton() => !TaskMode;
    public float CalculateKillCooldown() => KillCoolDown.GetFloat();
    public override bool CanVentMoving(PlayerPhysics physics, int ventId) => false;
    public override bool CanUseAbilityButton() => Player != PlayerControl.LocalPlayer;
    public override bool OnCompleteTask()
    {
        if (!Player.IsAlive()) return true;

        HaveCoin += TaskAddCoin.GetInt();
        ac_coins.addcoin += TaskAddCoin.GetInt();
        return true;
    }
    public override string GetProgressText(bool comms = false)
    => Player.IsAlive() || DieCanWin.GetBool() ? (false ? "" : (TaskMode ? "[Task]" : "[Kill]") + Utils.ColorString(Utils.GetRoleColor(CustomRoles.Banker), $"({HaveCoin})")) : "";
    public override string GetMark(PlayerControl seer, PlayerControl seen = null, bool isForMeeting = false)
    {
        seen ??= seer;
        if (Player.IsAlive() || DieCanWin.GetBool())
            if (seen == seer && Is(seen))
            {
                if (AddWinCoin.GetInt() <= HaveCoin) return DieCanWin.GetBool() ? Utils.AdditionalWinnerMark : Utils.AdditionalAliveWinnerMark;
            }
        return "";
    }
    public override void ApplyGameOptions(IGameOptions opt)
    {
        opt.SetVision(false);
        AURoleOptions.EngineerCooldown = 0;
        AURoleOptions.EngineerInVentMaxTime = 0.5f;
    }
    public void OnMurderPlayerAsKiller(MurderInfo info)
    {
        var (killer, target) = info.AppearanceTuple;
        if (Is(killer))
        {
            HaveCoin += KillAddCoin.GetInt();
            ac_coins.addcoin += KillAddCoin.GetInt();
        }
    }
    public override void OnFixedUpdate(PlayerControl player)
    {
        if (!IsDead && !player.IsAlive())
        {
            IsDead = true;
            HaveCoin -= DieRemoveCoin.GetInt();
            ac_coins.removecoin += DieRemoveCoin.GetInt();
            After(() => Utils.NotifyRoles(SpecifySeer: Player), Main.LagTime, "Bankerdie");
        }
    }
    public override RoleTypes? AfterMeetingRole => TaskMode ? RoleTypes.Engineer : RoleTypes.Impostor;
    public override void AfterMeetingTasks()
    {
        if (CustomWinnerHolder.WinnerTeam is not CustomWinner.Default) return;
        HaveCoin -= Player.IsAlive() ? TurnRemoveCoin.GetInt() : DieRemoveTurn.GetInt();
        ac_coins.removecoin += Player.IsAlive() ? TurnRemoveCoin.GetInt() : DieRemoveTurn.GetInt();

        Utils.NotifyRoles(SpecifySeer: Player);
    }
    public override bool OnEnterVent(PlayerPhysics physics, int ventId)
    {
        if (ChengeCoin.GetInt() <= HaveCoin)
        {
            if (TaskMode && Utils.IsActive(SystemTypes.Comms)) return false;//Hostはタスクモード(エンジ)での切り替えできるからさせないようにする

            if (AmongUsClient.Instance.AmHost)
            {
                if (Player.IsAlive() is false) return false;
                foreach (var pc in Main.AllPlayerControls)
                {
                    Player.RpcSetRoleDesync(pc == Player && TaskMode ? RoleTypes.Impostor : RoleTypes.Engineer, pc.GetClientId());
                }
                TaskMode = !TaskMode;
            }
            HaveCoin -= ChengeCoin.GetInt();
            ac_coins.removecoin += ChengeCoin.GetInt();
            After(() =>
            {
                Player.SetKillCooldown();
                Utils.NotifyRoles(SpecifySeer: Player);
            }, Main.LagTime, "Bankerchenge");
        }
        return false;
    }
    public override bool CanTask()
    {
        if (!Player.IsAlive()) return false;
        return TaskMode;
    }

    public bool CheckWin(ref CustomRoles winnerRole)
        => AddWinCoin.GetInt() <= HaveCoin && (Player.IsAlive() || DieCanWin.GetBool());

    public override void CheckWinner(GameOverReason reason)
    {
    }
}
