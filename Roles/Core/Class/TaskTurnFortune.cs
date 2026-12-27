using System;
using System.Collections.Generic;
using AmongUs.GameOptions;
using UnityEngine;

using TownOfHostL.Modules;

namespace TownOfHostL.Roles.Core;

/// <summary>
/// 占い師系の「タスクターンで占う」。ペットでタスクモードと占いモードを切り替え、占いモードではキルボタンで相手を選び、
/// 決めた時間だけ近くにいると役職が分かる。この設定が ON の間、その役職は本人の画面だけインポスターになれる役職になる
/// </summary>
public sealed class TaskTurnFortune
{
    public sealed class Settings
    {
        public SimpleRoleInfo Info;
        public OptionItem Enable, NoMeeting, Time, Distance, Cooldown;
        public bool On => Enable?.GetBool() == true;
        public bool BlocksMeeting => On && NoMeeting.GetBool();
    }

    private static readonly List<Settings> allSettings = new();
    private static readonly Dictionary<byte, TaskTurnFortune> active = new();

    public static Settings CreateOptions(SimpleRoleInfo info)
    {
        var s = new Settings { Info = info };
        s.Enable = BooleanOptionItem.Create(info, "TaskTurnFortune", false, false);
        s.NoMeeting = BooleanOptionItem.Create(info, "TaskTurnFortuneNoMeeting", false, false, s.Enable);
        s.Time = FloatOptionItem.Create(info, "TaskTurnFortuneTime", new(0.5f, 30f, 0.5f), 5f, false, s.Enable).SetValueFormat(OptionFormat.Seconds);
        s.Distance = FloatOptionItem.Create(info, "TaskTurnFortuneDistance", new(1f, 30f, 0.25f), 1.75f, false, s.Enable);
        s.Cooldown = FloatOptionItem.Create(info, "TaskTurnFortuneCooldown", new(0f, 180f, 2.5f), 20f, false, s.Enable).SetValueFormat(OptionFormat.Seconds);
        allSettings.Add(s);
        return s;
    }

    /// <summary>役職を配る前に、設定の値を役職の種類へ写す</summary>
    [Attributes.GameModuleInitializer]
    public static void ApplyAll()
    {
        active.Clear();
        foreach (var s in allSettings) s.Info.IsDesyncImpostor = s.On;
    }

    /// <summary>キルの判定より前に呼ぶ。占いモードでキルボタンを押した時は、キルにせず占いを始めて true を返す</summary>
    public static bool TryHandleKill(PlayerControl killer, PlayerControl target)
    {
        if (killer == null || !active.TryGetValue(killer.PlayerId, out var f) || f.role.IsGone || !f.On || f.TaskMode) return false;
        f.StartDivination(target);
        return true;
    }

    private readonly RoleBase role;
    private readonly Settings settings;
    private readonly Func<bool> canUse;
    private readonly Action<byte> onDivine;
    private readonly RoleView.KillerMask mask = new();
    private byte targetId = byte.MaxValue;
    private float timer;

    public bool TaskMode { get; private set; } = true;
    public bool On => settings.On;
    public bool BlocksMeeting => settings.BlocksMeeting;
    public float Cooldown => settings.Cooldown.GetFloat();
    private PlayerControl Player => role.Player;
    /// <summary>本人の画面の役職 (役職の CurrentSelfRole から返す)</summary>
    public RoleTypes? SelfRole => On ? TaskMode ? RoleTypes.Crewmate : RoleTypes.Impostor : null;

    public TaskTurnFortune(RoleBase role, Settings settings, Func<bool> canUse, Action<byte> onDivine)
    {
        this.role = role;
        this.settings = settings;
        this.canUse = canUse;
        this.onDivine = onDivine;
    }

    public void Add()
    {
        TaskMode = true;
        targetId = byte.MaxValue;
        mask.Clear();
        if (On) active[Player.PlayerId] = this;
    }
    public void OnDestroy()
    {
        if (Player != null && active.TryGetValue(Player.PlayerId, out var f) && f == this) active.Remove(Player.PlayerId);
        mask.Clear();
    }
    /// <summary>ペットで、タスクモードと占いモードを切り替える</summary>
    public void Toggle()
    {
        if (!AmongUsClient.Instance.AmHost || !On || !Player.IsAlive() || GameStates.IsMeeting || !mask.TryToggle()) return;
        TaskMode = !TaskMode;
        targetId = byte.MaxValue;
        if (!TaskMode) mask.Hide(Player, includeHost: true);
        RoleView.SendIfChanged(Player, Player, TaskMode ? RoleTypes.Crewmate : RoleTypes.Impostor);
        if (TaskMode) mask.Restore(Player);
        else
            _ = new LateTask(() => { if (!TaskMode && Player != null && Player.IsAlive()) Player.SetKillCooldown(Cooldown, delay: true); }, 0.15f, "TaskTurnFortune.Cooldown");
        Utils.NotifyRoles(SpecifySeer: Player);
    }

    public bool CanUseKillButton() => On && !TaskMode && Player != null && Player.IsAlive() && targetId == byte.MaxValue && canUse();

    private void StartDivination(PlayerControl target)
    {
        if (target == null || !target.IsAlive() || target == Player) return;
        if (targetId != byte.MaxValue || !canUse()) return;
        targetId = target.PlayerId;
        timer = 0f;
        Utils.NotifyRoles(SpecifySeer: Player);
    }
    public void Cancel()
    {
        if (targetId == byte.MaxValue) return;
        targetId = byte.MaxValue;
        timer = 0f;
        if (Player != null) Utils.NotifyRoles(SpecifySeer: Player);
    }
    public void OnFixedUpdate()
    {
        if (!AmongUsClient.Instance.AmHost || !On || targetId == byte.MaxValue || !GameStates.IsInTask) return;
        var target = Utils.GetPlayerById(targetId);
        if (!Player.IsAlive() || target == null || !target.IsAlive())
        {
            Cancel();
            return;
        }
        // 離れたら失敗 (イビルテラーと同じ)
        if (Vector2.Distance(Player.GetTruePosition(), target.GetTruePosition()) > settings.Distance.GetFloat())
        {
            Cancel();
            Player.SetKillCooldown(Cooldown, delay: true);
            return;
        }
        timer += Time.fixedDeltaTime;
        if (timer < settings.Time.GetFloat()) return;
        var id = targetId;
        targetId = byte.MaxValue;
        timer = 0f;
        onDivine?.Invoke(id);
        Player.SetKillCooldown(Cooldown, delay: true);
        Utils.NotifyRoles(SpecifySeer: Player);
    }
    public void OnReportDeadBody()
    {
        Cancel();
        // 会議の後はタスクモードから (会議で本編の役職に戻る)
        TaskMode = true;
        mask.Clear();
    }
    public void AfterMeetingTasks() => targetId = byte.MaxValue;

    public string GetMark(PlayerControl seer, PlayerControl seen, bool isForMeeting)
        => !isForMeeting && seer == Player && seen != null && seen.PlayerId == targetId ? "<color=#ff1919>◆</color>" : "";
    public string ModeText()
        => !On || GameStates.CalledMeeting ? "" : Utils.ColorString(Color.yellow, " " + Translator.GetString(TaskMode ? "SheriffTaskModeMark" : "TaskTurnFortuneMode"));
}
