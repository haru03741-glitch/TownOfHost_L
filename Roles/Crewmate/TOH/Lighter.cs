using AmongUs.GameOptions;
using TownOfHostL.Roles.Core;

namespace TownOfHostL.Roles.Crewmate;
public sealed class Lighter : RoleBase
{
    public static readonly SimpleRoleInfo RoleInfo =
        SimpleRoleInfo.Create(
            typeof(Lighter),
            player => new Lighter(player),
            CustomRoles.Lighter,
            () => RoleTypes.Crewmate,
            CustomRoleTypes.Crewmate,
            (int)Options.offsetId.CrewTOH + 200,
            SetupOptionItem,
            "ライター",
            "#eee5be"
        );
    public Lighter(PlayerControl player)
    : base(
        RoleInfo,
        player
    )
    {
        MaxVision = System.Math.Max(OptionMaxVision.GetFloat(), StartVision);
        TaskCompletedDisableLightOut = OptionTaskCompletedDisableLightOut.GetBool();
        TaskTrigger = OptionLighterTaskTrigger.GetInt();
        CurrentVision = StartVision;
        LighterTriggerType = (TriggerType)OptionLighterTriggerType.GetValue();
    }
    private static OptionItem OptionMaxVision;
    private static OptionItem OptionStartVision;
    private static float StartVision => OptionStartVision.GetFloat() > 0f ? OptionStartVision.GetFloat() : Main.DefaultCrewmateVision;
    private static OptionItem OptionTaskCompletedDisableLightOut;
    private static OptionItem OptionLighterTriggerType;
    private static OptionItem OptionLighterTaskTrigger;
    enum OptionName
    {
        LighterStartVision,
        LighterMaxVision,
        LighterTaskCompletedDisableLightOut,
        LighterTriggerType,
        LighterTaskTrigger
    }
    public enum TriggerType
    {
        TaskProgressRate,
        TaskCount
    }

    public static TriggerType LighterTriggerType;

    private static float MaxVision;
    private static bool TaskCompletedDisableLightOut;
    private static int TaskTrigger;
    private float CurrentVision;

    private static void SetupOptionItem()
    {
        OptionStartVision = FloatOptionItem.Create(RoleInfo, OptionName.LighterStartVision, new(0f, 3f, 0.05f), 0f, false)
            .SetZeroNotation(OptionZeroNotation.Off).SetValueFormat(OptionFormat.Multiplier);
        OptionMaxVision = FloatOptionItem.Create(RoleInfo, OptionName.LighterMaxVision, new(0.0f, 3.0f, 0.1f), 1.5f, false)
            .SetValueFormat(OptionFormat.Multiplier);
        OptionTaskCompletedDisableLightOut = BooleanOptionItem.Create(RoleInfo, OptionName.LighterTaskCompletedDisableLightOut, true, false);
        OptionLighterTriggerType = StringOptionItem.Create(RoleInfo, OptionName.LighterTriggerType, EnumHelper.GetAllNames<TriggerType>(), 0, false);
        OptionLighterTaskTrigger = IntegerOptionItem.Create(RoleInfo, OptionName.LighterTaskTrigger, new(1, 99, 1), 5, false, OptionLighterTriggerType)
            .SetValueFormat(OptionFormat.Pieces);
        Options.OverrideTasksData.Create(RoleInfo);
    }

    public override void ApplyGameOptions(IGameOptions opt)
    {
        if (!Player.IsAlive()) return;
        if (MyTaskState.CompletedTasksCount == 0)
        {
            if (OptionStartVision.GetFloat() > 0f) opt.SetFloat(FloatOptionNames.CrewLightMod, StartVision);
            return;
        }
        if (LighterTriggerType == TriggerType.TaskCount && !MyTaskState.HasCompletedEnoughCountOfTasks(TaskTrigger)) return;
        Logger.Info("ApplyGameOptions Trigger", "Lighter");
        var crewLightMod = FloatOptionNames.CrewLightMod;
        opt.SetFloat(crewLightMod, CurrentVision);
        if (TaskCompletedDisableLightOut && Utils.IsActive(SystemTypes.Electrical) && MyTaskState.IsTaskFinished)
        {
            opt.SetFloat(crewLightMod, CurrentVision * 5);
        }
    }
    public override void OnAddedMidGame()
    {
        if (!Player.IsAlive() || MyTaskState.CompletedTasksCount == 0) return;
        if (LighterTriggerType == TriggerType.TaskCount && (MyTaskState.HasCompletedEnoughCountOfTasks(TaskTrigger) || MyTaskState.IsTaskFinished))
        {
            CurrentVision = MaxVision;
            Player.MarkDirtySettings();
        }
        else if (LighterTriggerType == TriggerType.TaskProgressRate) OnCompleteTask();
    }
    public override bool OnCompleteTask()
    {
        if (!Player.IsAlive() || MyTaskState.CompletedTasksCount == 0) return true;
        bool reachedTaskTrigger = MyTaskState.CompletedTasksCount == TaskTrigger
            || (MyTaskState.IsTaskFinished && MyTaskState.CompletedTasksCount < TaskTrigger);
        if (LighterTriggerType == TriggerType.TaskCount && !reachedTaskTrigger) return true;
        Logger.Info("Ability activation condition", "Lighter");
        if (LighterTriggerType == TriggerType.TaskCount && reachedTaskTrigger)
        {
            CurrentVision = MaxVision;
        }
        if (LighterTriggerType == TriggerType.TaskProgressRate)
        {
            int progressRate = MyTaskState.CompletedTasksCount * 100 / MyTaskState.AllTasksCount;
            float viewBetween = MaxVision - StartVision;
            CurrentVision = System.Math.Min(MaxVision, StartVision + viewBetween * progressRate / 100);
            Logger.Info("viewBetween :" + viewBetween.ToString() + "*" + " progressRate:" + progressRate.ToString() + "%", "Lighter");
            Logger.Info("タスク進捗率で視野変更 タスク:" + MyTaskState.CompletedTasksCount + "/" + MyTaskState.AllTasksCount + " セットする視野:" + CurrentVision.ToString(), "Lighter");
        }
        Player.MarkDirtySettings();
        return true;
    }

}