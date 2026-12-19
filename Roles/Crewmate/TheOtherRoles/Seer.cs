using AmongUs.GameOptions;
using UnityEngine;

using TownOfHostL.Roles.Core;
using TownOfHostL.Roles.Core.Interfaces;

namespace TownOfHostL.Roles.Crewmate;
public sealed class Seer : RoleBase, IKillFlashSeeable
{
    public static readonly SimpleRoleInfo RoleInfo =
        SimpleRoleInfo.Create(
            typeof(Seer),
            player => new Seer(player),
            CustomRoles.Seer,
            () => RoleTypes.Crewmate,
            CustomRoleTypes.Crewmate,
            (int)Options.offsetId.CrewTOH + 1000,
            SetupOptionItem,
            "シーア",
            "#61b26c"
        );
    public Seer(PlayerControl player)
    : base(
        RoleInfo,
        player
    )
    { }

    private static OptionItem OptionActiveComms, OptionTaskCount, OptionDelay, OptionFirstMin, OptionFirstMax, OptionLastMin, OptionLastMax;
    enum OptionName
    {
        SeerDelayMode,
        SeerFirstMindelay,
        SeerFirstMaxdelay,
        SeerLastMindelay,
        SeerLastMaxdelay,
    }
    private static void SetupOptionItem()
    {
        OptionActiveComms = BooleanOptionItem.Create(RoleInfo, GeneralOption.CanUseActiveComms, true, false);
        OptionTaskCount = IntegerOptionItem.Create(RoleInfo, GeneralOption.cantaskcount, new(0, 255, 1), 0, false).SetValueFormat(OptionFormat.Pieces);
        OptionDelay = BooleanOptionItem.Create(RoleInfo, OptionName.SeerDelayMode, false, false);
        OptionFirstMin = FloatOptionItem.Create(RoleInfo, OptionName.SeerFirstMindelay, new(0f, 60f, 0.5f), 5f, false, OptionDelay).SetValueFormat(OptionFormat.Seconds);
        OptionFirstMax = FloatOptionItem.Create(RoleInfo, OptionName.SeerFirstMaxdelay, new(0f, 60f, 0.5f), 7f, false, OptionDelay).SetValueFormat(OptionFormat.Seconds);
        OptionLastMin = FloatOptionItem.Create(RoleInfo, OptionName.SeerLastMindelay, new(0f, 60f, 0.5f), 0f, false, OptionDelay).SetValueFormat(OptionFormat.Seconds);
        OptionLastMax = FloatOptionItem.Create(RoleInfo, OptionName.SeerLastMaxdelay, new(0f, 60f, 0.5f), 5f, false, OptionDelay).SetValueFormat(OptionFormat.Seconds);
        SaruWarningOption.AddTo(RoleInfo);
    }

    private static bool WorksNow => OptionActiveComms.GetBool() || !Utils.IsActive(SystemTypes.Comms);

    public bool CheckKillFlash(MurderInfo info)
    {
        int need = OptionTaskCount.GetInt();
        if (!WorksNow || (need > 0 && !MyTaskState.HasCompletedEnoughCountOfTasks(need))) return false;
        if (!OptionDelay.GetBool()) return true;
        // タスクを進めるほど、ゲーム開始時の遅延からタスク完了時の遅延へ近づく
        int all = MyTaskState.AllTasksCount - need, done = MyTaskState.CompletedTasksCount - need;
        float rate = MyTaskState.IsTaskFinished || all <= 0 ? 1f : Mathf.Clamp01((float)done / all);
        float least = Mathf.Lerp(OptionFirstMin.GetFloat(), OptionLastMin.GetFloat(), rate);
        float extra = Mathf.Lerp(OptionFirstMax.GetFloat(), OptionLastMax.GetFloat(), rate) * IRandom.Instance.Next(0, 101) / 100f;
        _ = After(() =>
        {
            if (WorksNow && GameStates.IsInTask) Utils.ShowKillFlash(Player);
        }, least + extra, "SeerDelayKillFlash", LateTaskUntil.Death | LateTaskUntil.Meeting);
        return false;
    }
}