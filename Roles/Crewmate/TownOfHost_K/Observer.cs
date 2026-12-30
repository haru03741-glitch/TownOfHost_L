using System;
using AmongUs.GameOptions;
using Hazel;
using TownOfHostL.Roles.Core;
using TownOfHostL.Roles.Core.Interfaces;

namespace TownOfHostL.Roles.Crewmate;

public sealed class Observer : PortedRole, IGavelUser
{
    public static readonly SimpleRoleInfo RoleInfo =
        SimpleRoleInfo.Create(
            typeof(Observer),
            player => new Observer(player),
            CustomRoles.Observer,
            () => RoleTypes.Crewmate,
            CustomRoleTypes.Crewmate,
            (int)Options.offsetId.Hamo + 33900,
            SetupOptionItem,
            "Observer",
            "#8a99b7",
            false
        );
    public Observer(PlayerControl player)
    : base(
        RoleInfo,
        player
    )
    {
        ObserverTarget = byte.MaxValue;
        RemainingMonitoring = OptionMaxMonitoring.GetInt();
        Awakened = !OptAwakening.GetBool() || OptAwakeningTaskCount.GetInt() < 1;
    }

    private byte ObserverTarget;
    bool Awakened;
    static OptionItem OptAwakening;
    static OptionItem OptAwakeningTaskCount;

    public int RemainingMonitoring { get; private set; }

    public static OptionItem OptionMaxMonitoring;

    private static void SetupOptionItem()
    {
        OptionMaxMonitoring = IntegerOptionItem.Create(RoleInfo, Option.maxMonitoringCount, new(0, 99, 1), 10, false)
            .SetValueFormat(OptionFormat.Times);
        OptAwakening = BooleanOptionItem.Create(RoleInfo, GeneralOption.TaskAwakening, false, false);
        OptAwakeningTaskCount = FloatOptionItem.Create(RoleInfo, GeneralOption.AwakeningTaskcount, new(0f, 255f, 1f), 5f, false, OptAwakening);
    }

    enum Option
    {
        maxMonitoringCount,
    }

    GavelState IGavelUser.Gavel => new(RemainingMonitoring >= 1 && Awakened, Left: RemainingMonitoring);
    bool IGavelUser.OnGavel(PlayerControl target)
    {
        ObserverTarget = target.PlayerId;
        Utils.SendMessage(string.Format(GetString("ObserverPicked"), target.ColoredName()), Player.PlayerId);
        return false;
    }
    public override bool CheckAnyVote(byte votedForId, PlayerControl voter)
    {
        if (Is(voter) && RemainingMonitoring >= 1 && Awakened)
        {
            ObserverTarget = votedForId;
        }

        return true;
    }

    public override void OnFixedUpdate(PlayerControl player)
    {
        if (RemainingMonitoring <= 0) return;
        if (ObserverTarget == byte.MaxValue) return;
        if (Player.IsAlive() is false) return;

        var target = Utils.GetPlayerById(ObserverTarget);
        if (target == null) return;

        if (!target.IsAlive())
        {
            Utils.AllPlayerKillFlash();
            Utils.SendMessage(string.Format(GetString("Observer.Died"), target.ColoredName()), Player.PlayerId);

            ObserverTarget = byte.MaxValue;
            RemainingMonitoring = Math.Max(0, RemainingMonitoring - 1);
        }
    }
    public override bool OnCompleteTask()
    {
        if (!Awakened && MyTaskState.HasCompletedEnoughCountOfTasks(OptAwakeningTaskCount.GetInt()))
        {
            Awakened = true;

            SendRoleInfoNextMeeting(Player.PlayerId);
        }

        return true;
    }

    public override CustomRoles Misidentify() => Awakened ? CustomRoles.NotAssigned : CustomRoles.Crewmate;
    public override string GetProgressText(bool comms = false) => $"<{RoleInfo.RoleColorCode}>({RemainingMonitoring})</color>";
}
