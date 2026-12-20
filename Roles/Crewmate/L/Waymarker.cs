using AmongUs.GameOptions;
using UnityEngine;
using TownOfHostL.Modules;
using TownOfHostL.Roles.Core;
using static TownOfHostL.Translator;

namespace TownOfHostL.Roles.Crewmate;

// 道しるべ: タスクを決めた数だけ終えると力が目覚める。
// 目覚めた後は、会議が明けるたびに、その会議で死体を通報した人の方を指す矢印が、決めた秒数だけ自分の名前の下に出る。
// 設定で、緊急ボタンを押した人も指せる・名前も出せる・使える回数を決められる。
public sealed class Waymarker : RoleBase
{
    public static readonly SimpleRoleInfo RoleInfo =
        SimpleRoleInfo.Create(
            typeof(Waymarker),
            player => new Waymarker(player),
            CustomRoles.Waymarker,
            () => RoleTypes.Crewmate,
            CustomRoleTypes.Crewmate,
            (int)Options.offsetId.CrewL + 1200,
            SetupOptionItem,
            "wm",
            "#e3c565"
        );

    public Waymarker(PlayerControl player)
    : base(RoleInfo, player)
    {
        usesLeft = OptionUses.GetInt();
    }

    private static OptionItem OptionTasks, OptionDuration, OptionIncludeButton, OptionShowName, OptionUses, OptionNotifyAwake;
    private enum OptionName { WaymarkerTasks, WaymarkerDuration, WaymarkerIncludeButton, WaymarkerShowName, WaymarkerUses, WaymarkerNotifyAwake }

    private static void SetupOptionItem()
    {
        OptionTasks = IntegerOptionItem.Create(RoleInfo, OptionName.WaymarkerTasks, new(1, 20, 1), 4, false)
            .SetValueFormat(OptionFormat.Pieces);
        OptionDuration = FloatOptionItem.Create(RoleInfo, OptionName.WaymarkerDuration, new(3f, 30f, 1f), 10f, false)
            .SetValueFormat(OptionFormat.Seconds);
        OptionIncludeButton = BooleanOptionItem.Create(RoleInfo, OptionName.WaymarkerIncludeButton, false, false);
        OptionShowName = BooleanOptionItem.Create(RoleInfo, OptionName.WaymarkerShowName, true, false);
        // 0 = 何回でも
        OptionUses = IntegerOptionItem.Create(RoleInfo, OptionName.WaymarkerUses, new(0, 15, 1), 0, false)
            .SetValueFormat(OptionFormat.Times)
            .SetZeroNotation(OptionZeroNotation.Infinity);
        OptionNotifyAwake = BooleanOptionItem.Create(RoleInfo, OptionName.WaymarkerNotifyAwake, true, false);
    }

    private int usesLeft;
    private bool Unlimited => OptionUses.GetInt() == 0;
    private bool awakeNotified;
    // 今の会議で通報した人と、矢印を出している人・出し終わる時刻
    private byte reporter = byte.MaxValue;
    private byte pointing = byte.MaxValue;
    private float pointUntil;
    private int shownDay = -1;

    private int Need => OptionTasks.GetInt();
    private bool Awake => MyTaskState.CompletedTasksCount >= Need;
    private bool HasUse => Unlimited || usesLeft > 0;

    public override bool OnCompleteTask()
    {
        if (Awake && !awakeNotified)
        {
            awakeNotified = true;
            if (OptionNotifyAwake.GetBool()) RPC.PlaySound(Player.PlayerId, Sounds.TaskComplete);
            Utils.NotifyRoles(SpecifySeer: Player);
        }
        return true;
    }
    public override void OnAddedMidGame() => OnCompleteTask();

    public override void OnReportDeadBody(PlayerControl rep, NetworkedPlayerInfo target)
    {
        StopArrow();
        reporter = byte.MaxValue;
        if (rep == null) return;
        if (target == null && !OptionIncludeButton.GetBool()) return;
        reporter = rep.PlayerId;
    }

    public override void AfterMeetingTasks()
    {
        // 会議明けの処理は 1 回の会議で 2 度来る (会議が閉じた時と、追放の演出が終わってタスクに戻った時)。
        // 矢印は 1 度目で出し、出す時間は 2 度目 (タスクに戻った時) から数え直す
        if (shownDay == MeetingStates.Day)
        {
            if (pointing != byte.MaxValue) StartTimer(pointing);
            return;
        }
        shownDay = MeetingStates.Day;
        var target = reporter;
        reporter = byte.MaxValue;
        if (!Player.IsAlive() || !Awake || !HasUse || target == byte.MaxValue || target == Player.PlayerId) return;
        var pc = Utils.GetPlayerById(target);
        if (pc == null || !pc.IsAlive()) return;
        if (!Unlimited) usesLeft--;
        pointing = target;
        TargetArrow.Add(Player.PlayerId, target);
        Logger.Info($"{Player.GetNameWithRole()}: 通報した {pc.GetNameWithRole()} を {OptionDuration.GetFloat()} 秒指す", nameof(Waymarker));
        Utils.NotifyRoles(SpecifySeer: Player);
        StartTimer(target);
    }

    private void StartTimer(byte target)
    {
        pointUntil = Time.realtimeSinceStartup + OptionDuration.GetFloat();
        float until = pointUntil;
        _ = new LateTask(() => { if (pointing == target && pointUntil == until) StopArrow(); }, OptionDuration.GetFloat(), "Waymarker End");
    }

    public override void OnStartMeeting() => StopArrow();
    public override void OnDestroy() => StopArrow();

    private void StopArrow()
    {
        if (pointing == byte.MaxValue) return;
        TargetArrow.Remove(Player.PlayerId, pointing);
        pointing = byte.MaxValue;
        if (Player != null) Utils.NotifyRoles(SpecifySeer: Player);
    }

    public override string GetSuffix(PlayerControl seer, PlayerControl seen = null, bool isForMeeting = false)
    {
        seen ??= seer;
        if (isForMeeting || !Is(seer) || !Is(seen) || pointing == byte.MaxValue) return "";
        var arrow = TargetArrow.GetArrows(seer, pointing);
        if (OptionShowName.GetBool())
        {
            var pc = Utils.GetPlayerById(pointing);
            if (pc != null) arrow = string.Format(GetString("WaymarkerArrow"), pc.GetRealName(), arrow);
        }
        return Utils.ColorString(RoleInfo.RoleColor, arrow);
    }

    public override string GetProgressText(bool comms = false)
    {
        if (!Awake) return Utils.ColorString(Color.gray, $"[{MyTaskState.CompletedTasksCount}/{Need}]");
        return Utils.ColorString(HasUse ? RoleInfo.RoleColor : Color.gray, Unlimited ? "[✓]" : $"[✓{usesLeft}]");
    }

    public override int? UsesRemaining => Unlimited ? null : usesLeft;
    public override bool StealOneUse()
    {
        if (Unlimited || usesLeft <= 0) return false;
        usesLeft--;
        return true;
    }
}
