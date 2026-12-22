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
        // 部屋のクルーの視界より小さい時は、タスクを進めて狭くならないよう始めの視界に合わせる
        MaxVision = System.Math.Max(OptionMaxVision.GetFloat(), StartVision);
        TaskCompletedDisableLightOut = OptionTaskCompletedDisableLightOut.GetBool();
        TaskTrigger = OptionLighterTaskTrigger.GetInt();
        CurrentVision = StartVision;
        LighterTriggerType = (TriggerType)OptionLighterTriggerType.GetValue();
    }
    /// <summary>最大視野</summary>
    private static OptionItem OptionMaxVision;
    private static OptionItem OptionStartVision;
    private static float StartVision => OptionStartVision.GetFloat() > 0f ? OptionStartVision.GetFloat() : Main.DefaultCrewmateVision;
    /// <summary>タスク完了時に停電の影響を受けなくする</summary>
    private static OptionItem OptionTaskCompletedDisableLightOut;
    /// <summary>効果発揮のタイプを変更する [タスク進捗率,一定数のタスク達成]</summary>
    private static OptionItem OptionLighterTriggerType;
    /// <summary>能力発動タスク数  TriggerType[一定数のタスク達成]選択時のみ有効</summary>
    private static OptionItem OptionLighterTaskTrigger;
    enum OptionName
    {
        LighterStartVision,
        LighterMaxVision,
        LighterTaskCompletedDisableLightOut,
        LighterTriggerType,
        LighterTaskTrigger
    }
    /// <summary>効果を発揮するタイプ</summary>
    public enum TriggerType
    {
        TaskProgressRate,//タスク進捗率
        TaskCount//一定数のタスク達成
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
        OptionMaxVision = FloatOptionItem.Create(RoleInfo, OptionName.LighterMaxVision, new(0.0f, 3.0f, 0.1f), 1.0f, false)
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
        //タスクトリガーの場合 トリガータスク数を下回っている or タスク完了していない
        if (LighterTriggerType == TriggerType.TaskCount && !MyTaskState.HasCompletedEnoughCountOfTasks(TaskTrigger)) return;
        Logger.Info("ApplyGameOptions Trigger", "Lighter");
        var crewLightMod = FloatOptionNames.CrewLightMod;
        opt.SetFloat(crewLightMod, CurrentVision);
        if (TaskCompletedDisableLightOut && Utils.IsActive(SystemTypes.Electrical) && MyTaskState.IsTaskFinished)
        {
            opt.SetFloat(crewLightMod, CurrentVision * 5);
        }
    }
    // 試合の途中で就いた時も、もう条件を満たしていれば次のタスクを待たずに効かせる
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
        if (!Player.IsAlive() || MyTaskState.CompletedTasksCount == 0) return true;//死んでる or タスク数0
        // 決めたタスク数が持っているタスクより多い時は、全部終えた時に発動する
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
            //進捗率(%) = 完了タスク数 / 全タスク数   例:1/4 = 0.25=> 0.25*100 =>25%
            int progressRate = MyTaskState.CompletedTasksCount * 100 / MyTaskState.AllTasksCount;
            //視野差 = 最大視野 - デフォルト視野     例:(1.25 - 0.25)/100=> 1.00
            float viewBetween = MaxVision - StartVision;
            //例:1.00 * 25 / 100 => 0.25(上昇値)
            // 進捗率はそれまでの分を含むので、足さずに既定の視野からの値にする (足すと最大視野を超える)
            CurrentVision = System.Math.Min(MaxVision, StartVision + viewBetween * progressRate / 100);
            Logger.Info("viewBetween :" + viewBetween.ToString() + "*" + " progressRate:" + progressRate.ToString() + "%", "Lighter");
            Logger.Info("タスク進捗率で視野変更 タスク:" + MyTaskState.CompletedTasksCount + "/" + MyTaskState.AllTasksCount + " セットする視野:" + CurrentVision.ToString(), "Lighter");
        }
        Player.MarkDirtySettings();
        return true;
    }

    ///Lighter以外から視野を変更する場合は以下メソッドを使用すること
    public void AddCurrentVision(float addVision)
    {
        CurrentVision += addVision;
    }
}