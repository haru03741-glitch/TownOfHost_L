using TownOfHostL.Roles.Core;
using AmongUs.GameOptions;
using System.Collections.Generic;

namespace TownOfHostL.Roles.Crewmate;

public sealed class Gasp : PortedRole
{
    public static readonly SimpleRoleInfo RoleInfo =
        SimpleRoleInfo.Create(
            typeof(Gasp),
            player => new Gasp(player),
            CustomRoles.Gasp,
            () => RoleTypes.Crewmate,
            CustomRoleTypes.Crewmate,
            (int)Options.offsetId.Hamo + 31700,
            SetupOptionItem,
            "gp",
            "#ab9d44"
        );
    public Gasp(PlayerControl player)
    : base(
        RoleInfo,
        player
    )
    {
        TaskTrigger = OptionTaskTrigger.GetInt();
        CanSeeMark = false;
        Holdings.SubscribeShared(CustomRoleManager.MarkOthers, GetMarkOthers);
    }
    private static OptionItem OptionTaskTrigger;
    private static int TaskTrigger;
    private bool CanSeeMark;
    private bool AfterAbility;
    private static HashSet<Gasp> Gasps = new();

    private static void SetupOptionItem()
    {
        OptionTaskTrigger = IntegerOptionItem.Create(RoleInfo, GeneralOption.TaskTrigger, new(0, 99, 1), 7, false).SetValueFormat(OptionFormat.Pieces);
        Options.OverrideTasksData.Create(RoleInfo);
    }
    public override void Add() => Gasps.Add(this);
    public override void OnDestroy() => Gasps.Remove(this);

    public override void OnFixedUpdate(PlayerControl player)
    {
        if (player.IsAlive() || AfterAbility || CanSeeMark) return;

        if (!player.IsAlive())
        {
            if (MyTaskState.HasCompletedEnoughCountOfTasks(TaskTrigger) && !GameStates.CalledMeeting)
            {
                CanSeeMark = true;
                Utils.NotifyRoles(ForceLoop: true);
            }
            else
            {
                AfterAbility = true;
            }
        }
    }
    public override void OnStartMeeting()
    {
        if (CanSeeMark)
        {
            CanSeeMark = false;
            AfterAbility = true;
        }
    }

    public static string GetMarkOthers(PlayerControl seer, PlayerControl seen = null, bool isForMeeting = false)
    {
        seen ??= seer;
        if (isForMeeting) return "";

        foreach (var gasp in Gasps)
        {
            if (gasp.CanSeeMark)
            {
                var killer = gasp.Player.GetRealKiller();
                if (killer != null && killer.PlayerId == seen.PlayerId)
                {
                    return "<color=#ab9d44>★</color>";
                }
            }
        }
        return "";
    }
}
