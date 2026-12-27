using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using AmongUs.GameOptions;

using TownOfHostL.Roles.Core;

namespace TownOfHostL.Roles.Crewmate;
public class Snitch : RoleBase
{
    public static readonly SimpleRoleInfo RoleInfo =
        SimpleRoleInfo.Create(
            typeof(Snitch),
            pc => new Snitch(pc),
            CustomRoles.Snitch,
            () => RoleTypes.Crewmate,
            CustomRoleTypes.Crewmate,
            (int)Options.offsetId.CrewTOH + 500,
            SetupOptionItem,
            "スニッチ",
            "#b8fb4f"
        );
    public Snitch(PlayerControl player)
    : base(
        RoleInfo,
        player
    )
    {
        EnableTargetArrow = OptionEnableTargetArrow.GetBool();
        CanGetColoredArrow = OptionCanGetColoredArrow.GetBool();
        CanFindNeutralKiller = OptionCanFindNeutralKiller.GetBool();
        RemainingTasksToBeFound = OptionRemainingTasks.GetInt();
        CannotConfirmKillRoles = OptionCannotConfirmKillRoles.GetBool();

        Holdings.Subscribe(CustomRoleManager.MarkOthers, GetMarkOthers);
    }
    [TownOfHostL.Attributes.GameModuleInitializer]
    public static void Init()
    {
        TargetList.Clear();
        TargetColorlist.Clear();
        ExposedList.Clear();
    }
    public override void OnDestroy()
    {
        ExposedList.Remove(Player.PlayerId);
    }

    private static OptionItem OptionEnableTargetArrow;
    private static OptionItem OptionCanGetColoredArrow;
    private static OptionItem OptionCanFindNeutralKiller;
    private static OptionItem OptionRemainingTasks;
    private static OptionItem OptionCannotConfirmKillRoles;

    enum OptionName
    {
        SnitchEnableTargetArrow,
        SnitchCanGetArrowColor,
        SnitchCanFindNeutralKiller,
        SnitchRemainingTaskFound,
        SnitchCannotConfirmKillRoles
    }

    private static bool EnableTargetArrow;
    private static bool CanGetColoredArrow;
    private static bool CanFindNeutralKiller;
    private static int RemainingTasksToBeFound;
    public static bool CannotConfirmKillRoles;

    private bool IsExposed = false;
    private bool IsComplete = false;

    private static HashSet<byte> TargetList = new();
    private static Dictionary<byte, Color> TargetColorlist = new();
    private static HashSet<byte> ExposedList = new();

    private static void SetupOptionItem()
    {
        OptionEnableTargetArrow = BooleanOptionItem.Create(RoleInfo, OptionName.SnitchEnableTargetArrow, false, false);
        OptionCanGetColoredArrow = BooleanOptionItem.Create(RoleInfo, OptionName.SnitchCanGetArrowColor, false, false);
        OptionCanFindNeutralKiller = BooleanOptionItem.Create(RoleInfo, OptionName.SnitchCanFindNeutralKiller, false, false);
        OptionCannotConfirmKillRoles = BooleanOptionItem.Create(RoleInfo, OptionName.SnitchCannotConfirmKillRoles, false, false);
        OptionRemainingTasks = IntegerOptionItem.Create(RoleInfo, OptionName.SnitchRemainingTaskFound, new(0, 10, 1), 1, false)
            .SetValueFormat(OptionFormat.Pieces);
        Options.OverrideTasksData.Create(RoleInfo);
    }
    private static bool IsSnitchTarget(PlayerControl target)
    {
        return target.Is(CustomRoleTypes.Impostor)
            || (CanFindNeutralKiller && target.IsCountedNeutralKiller());
    }
    public override bool HidesNameColorInMeeting(PlayerControl target)
        => CannotConfirmKillRoles && (target.Is(CustomRoleTypes.Impostor) || target.IsCountedNeutralKiller());

    public static string GetMarkOthers(PlayerControl seer, PlayerControl seen, bool isForMeeting = false)
    {
        seen ??= seer;

        if (!IsSnitchTarget(seer)) return "";
        if (ExposedList.Count == 0) return "";

        if (seer.PlayerId == seen.PlayerId)
        {
            var mark = "★";
            if (!isForMeeting && EnableTargetArrow)
            {
                mark += TargetArrow.GetArrows(seer, ExposedList.ToArray());
            }
            return Utils.ColorString(RoleInfo.RoleColor, mark);
        }
        else if (seen.GetRoleClass() is Snitch snitch && snitch.IsExposed)
        {
            return Utils.ColorString(RoleInfo.RoleColor, "★");

        }
        return "";
    }

    public override string GetSuffix(PlayerControl seer, PlayerControl seen = null, bool isForMeeting = false)
    {
        if (!EnableTargetArrow || isForMeeting) return "";

        seen ??= seer;

        if (!Is(seer) || !Is(seen)) return "";
        if (!IsComplete) return "";

        var arrows = "";
        foreach (var targetId in TargetList)
        {
            var arrow = TargetArrow.GetArrows(seer, targetId);
            arrows += CanGetColoredArrow ? Utils.ColorString(TargetColorlist[targetId], arrow) : arrow;
        }
        return arrows;
    }
    public override void OnAddedMidGame() => OnCompleteTask();
    public override bool OnCompleteTask()
    {
        var update = false;
        if (TargetList.Count == 0)
        {
            foreach (var target in Main.AllAlivePlayerControls)
            {
                if (!IsSnitchTarget(target)) continue;

                var targetId = target.PlayerId;
                TargetList.Add(targetId);
                TargetColorlist.Add(targetId, target.GetRoleColor());
            }
        }
        if (!IsExposed && MyTaskState.RemainingTasksCount <= RemainingTasksToBeFound)
        {
            IsExposed = true;
            ExposedList.Add(Player.PlayerId);
            if (EnableTargetArrow)
            {
                foreach (var targetId in TargetList)
                {
                    TargetArrow.Add(targetId, Player.PlayerId);
                }
            }
            update = true;
        }

        if (!IsComplete && IsTaskFinished)
        {
            IsComplete = true;
            foreach (var targetId in TargetList)
            {
                NameColorManager.Add(Player.PlayerId, targetId);

                if (EnableTargetArrow)
                    TargetArrow.Add(Player.PlayerId, targetId);
            }
            update = true;
        }
        if (update) Utils.NotifyRoles();
        return true;
    }
}
