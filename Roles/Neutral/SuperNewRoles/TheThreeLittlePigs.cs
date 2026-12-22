using System;
using System.Collections.Generic;
using System.Linq;
using AmongUs.GameOptions;
using UnityEngine;
using TownOfHostL.Core.Win;
using TownOfHostL.Roles.Core;
using static TownOfHostL.Translator;

namespace TownOfHostL.Roles.Neutral;

// 役職の元: SuperNewRoles (TownOfHost-hamo 経由)

/// <summary>
/// 三匹の子豚。キルのできない 3 人 1 組の第三陣営 (一番目・二番目・三番目の子豚)。同じ組の子豚は互いに役職が見える。
/// 勝ち方: 3 人とも生きて試合が終わると、その勝ちを横取りする (単独勝利の役職の勝ちは除く)。
/// 2 人か 1 人しか生きていない時は、キルのできる人外が全員死ぬと単独で勝つ。
/// 一番目: タスクを決めた割合終えると、キルクールごとに画面が光る。二番目: 決めた回数キルを防ぐ。三番目: 決めた回数キルを防ぎ、キルした人を殺し返す。
/// 子豚のタスクはクルーのタスクに含まれない。
/// </summary>
public static class LittlePigs
{
    public static OptionItem OptionFirstClearTaskPercent;
    public static OptionItem OptionFirstUseCustomTimer;
    public static OptionItem OptionFirstFlashTimer;
    public static OptionItem OptionSecondClearTaskPercent;
    public static OptionItem OptionSecondMaxGuardCount;
    public static OptionItem OptionThirdClearTaskPercent;
    public static OptionItem OptionThirdMaxCounterCount;

    // 組 (PlayerId 3 つ)
    static readonly List<byte[]> Teams = new();
    [Attributes.GameModuleInitializer]
    public static void Init() => Teams.Clear();

    public static bool IsLittlePig(PlayerControl pc)
        => pc != null && pc.GetCustomRole() is CustomRoles.TheFirstLittlePig or CustomRoles.TheSecondLittlePig or CustomRoles.TheThirdLittlePig;

    /// <summary>配られた子豚を、一番目・二番目・三番目の 1 人ずつで組にする (1 回だけ)</summary>
    public static void BuildTeams()
    {
        if (Teams.Count > 0) return;
        var firsts = Main.AllPlayerControls.Where(p => p.Is(CustomRoles.TheFirstLittlePig)).Select(p => p.PlayerId).OrderBy(x => x).ToList();
        var seconds = Main.AllPlayerControls.Where(p => p.Is(CustomRoles.TheSecondLittlePig)).Select(p => p.PlayerId).OrderBy(x => x).ToList();
        var thirds = Main.AllPlayerControls.Where(p => p.Is(CustomRoles.TheThirdLittlePig)).Select(p => p.PlayerId).OrderBy(x => x).ToList();
        int n = Math.Max(firsts.Count, Math.Max(seconds.Count, thirds.Count));
        for (int i = 0; i < n; i++)
        {
            var team = new List<byte>();
            if (i < firsts.Count) team.Add(firsts[i]);
            if (i < seconds.Count) team.Add(seconds[i]);
            if (i < thirds.Count) team.Add(thirds[i]);
            Teams.Add(team.ToArray());
        }
        Logger.Info($"子豚の組: {string.Join(" / ", Teams.Select(t => string.Join(",", t)))}", "LittlePigs");
    }
    public static byte[] TeamOf(byte id)
    {
        BuildTeams();
        return Teams.FirstOrDefault(t => t.Contains(id));
    }
    public static bool IsInSameTeam(byte a, byte b)
    {
        var team = TeamOf(a);
        return team != null && team.Contains(b);
    }

    /// <summary>決めた割合のタスクの数 (切り上げ)</summary>
    public static int NeedTasks(PlayerControl pc, OptionItem percent)
    {
        var all = PlayerState.GetByPlayerId(pc.PlayerId)?.taskState?.AllTasksCount ?? 0;
        return Mathf.CeilToInt(all * (percent.GetInt() / 100f));
    }

    /// <summary>
    /// 試合の終わりの勝ちの横取り。3 人とも生きている組は横取りする。
    /// 1〜2 人の組は、キルのできる人外が全員死んでいれば (クルーの勝ちになる所を) 単独で勝つ。
    /// </summary>
    public static bool CheckWin(ref GameOverReason reason)
    {
        BuildTeams();
        bool killersAlive = Main.AllAlivePlayerControls.Any(p => !IsLittlePig(p) && GameEndCounts.IsKillerSide(p.GetCountTypes()));
        foreach (var team in Teams)
        {
            var alive = team.Select(Utils.GetPlayerById).Where(p => p != null && p.IsAlive()).ToList();
            if (alive.Count == 0) continue;
            bool allAlive = alive.Count == team.Length && team.Length == 3;
            if (!allAlive && killersAlive) continue;
            if (!CustomWinnerHolder.ResetAndSetAndChWinner((CustomWinner)CustomRoles.TheFirstLittlePig, alive[0].PlayerId)) continue;
            foreach (var id in team)
            {
                CustomWinnerHolder.WinnerIds.Add(id);
                CustomWinnerHolder.NeutralWinnerIds.Add(id);
                CustomWinnerHolder.CantWinPlayerIds.Remove(id);
            }
            reason = GameOverReason.ImpostorsByKill;
            return true;
        }
        return false;
    }
}

/// <summary>子豚の 3 役職に共通の所 (組の人が見える・タスクの条件)</summary>
public abstract class LittlePigBase : RoleBase
{
    protected LittlePigBase(SimpleRoleInfo info, PlayerControl player) : base(info, player, () => HasTask.ForRecompute) { }
    protected abstract OptionItem ClearTaskPercent { get; }
    protected bool IsTaskConditionMet() => MyTaskState.HasCompletedEnoughCountOfTasks(LittlePigs.NeedTasks(Player, ClearTaskPercent));
    public override bool KnowsRoleOf(PlayerControl seen, bool isMeeting) => seen != null && LittlePigs.IsInSameTeam(Player.PlayerId, seen.PlayerId);
    public override void Add()
    {
        _ = new LateTask(LittlePigs.BuildTeams, 2f, "LittlePigs.Teams");
    }
}

public sealed class TheFirstLittlePig : LittlePigBase
{
    // 役職の元: SuperNewRoles
    public static readonly SimpleRoleInfo RoleInfo =
        SimpleRoleInfo.Create(
            typeof(TheFirstLittlePig),
            player => new TheFirstLittlePig(player),
            CustomRoles.TheFirstLittlePig,
            () => RoleTypes.Crewmate,
            CustomRoleTypes.Neutral,
            (int)Options.offsetId.Hamo + 191500,
            SetupOptionItem,
            "tlp",
            "#ff637b",
            countType: CountTypes.None,
            assignInfo: new RoleAssignInfo(CustomRoles.TheFirstLittlePig, CustomRoleTypes.Neutral)
            {
                AssignUnitRoles = [CustomRoles.TheFirstLittlePig, CustomRoles.TheSecondLittlePig, CustomRoles.TheThirdLittlePig]
            },
            winTakeOvers: [new(WinTakeOverStage.AfterSoloWins, 210, (ref GameOverReason reason, CustomWinner _) => LittlePigs.CheckWin(ref reason))]
        );
    public TheFirstLittlePig(PlayerControl player) : base(RoleInfo, player) { timer = 0f; }

    enum OptionName
    {
        TheFirstLittlePigClearTaskPercent,
        TheFirstLittlePigUseCustomTimer,
        TheFirstLittlePigFlashTimer,
        TheSecondLittlePigClearTaskPercent,
        TheSecondLittlePigMaxGuardCount,
        TheThirdLittlePigClearTaskPercent,
        TheThirdLittlePigMaxCounterCount,
    }
    static void SetupOptionItem()
    {
        SoloWinOption.Create(RoleInfo, defo: 21);
        LittlePigs.OptionFirstClearTaskPercent = IntegerOptionItem.Create(RoleInfo, OptionName.TheFirstLittlePigClearTaskPercent, new(0, 100, 5), 30, false)
            .SetValueFormat(OptionFormat.Percent);
        LittlePigs.OptionFirstUseCustomTimer = BooleanOptionItem.Create(RoleInfo, OptionName.TheFirstLittlePigUseCustomTimer, false, false);
        LittlePigs.OptionFirstFlashTimer = FloatOptionItem.Create(RoleInfo, OptionName.TheFirstLittlePigFlashTimer, new(5f, 60f, 2.5f), 30f, false, LittlePigs.OptionFirstUseCustomTimer)
            .SetValueFormat(OptionFormat.Seconds);
        LittlePigs.OptionSecondClearTaskPercent = IntegerOptionItem.Create(RoleInfo, OptionName.TheSecondLittlePigClearTaskPercent, new(0, 100, 5), 60, false)
            .SetValueFormat(OptionFormat.Percent);
        LittlePigs.OptionSecondMaxGuardCount = IntegerOptionItem.Create(RoleInfo, OptionName.TheSecondLittlePigMaxGuardCount, new(1, 15, 1), 1, false)
            .SetValueFormat(OptionFormat.Times);
        LittlePigs.OptionThirdClearTaskPercent = IntegerOptionItem.Create(RoleInfo, OptionName.TheThirdLittlePigClearTaskPercent, new(0, 100, 5), 100, false)
            .SetValueFormat(OptionFormat.Percent);
        LittlePigs.OptionThirdMaxCounterCount = IntegerOptionItem.Create(RoleInfo, OptionName.TheThirdLittlePigMaxCounterCount, new(1, 15, 1), 1, false)
            .SetValueFormat(OptionFormat.Times);
        // 子豚のタスク (3 匹それぞれ)
        Options.OverrideTasksData.Create(RoleInfo, CustomRoles.TheFirstLittlePig).doOverride.SetKeyName("doOverride.TheFirstLittlePig");
        Options.OverrideTasksData.Create(RoleInfo, CustomRoles.TheSecondLittlePig).doOverride.SetKeyName("doOverride.TheSecondLittlePig");
        Options.OverrideTasksData.Create(RoleInfo, CustomRoles.TheThirdLittlePig).doOverride.SetKeyName("doOverride.TheThirdLittlePig");
    }
    protected override OptionItem ClearTaskPercent => LittlePigs.OptionFirstClearTaskPercent;

    float timer;
    // タスクを終えたら、キルクールごとに本人の画面だけ光らせる
    public override void OnFixedUpdate(PlayerControl player)
    {
        if (!AmongUsClient.Instance.AmHost || !Player.IsAlive()) return;
        if (GameStates.Intro || !GameStates.IsInTask || MeetingHud.Instance != null || ExileController.Instance != null) return;
        timer -= Time.fixedDeltaTime;
        if (timer > 0f) return;
        timer = LittlePigs.OptionFirstUseCustomTimer.GetBool()
            ? Math.Max(5f, LittlePigs.OptionFirstFlashTimer.GetFloat()) // 0 を選んでも、毎フレーム光らせて送信をあふれさせない
            : Math.Max(5f, Main.NormalOptions.KillCooldown);
        if (IsTaskConditionMet()) Player.KillFlash();
    }
}

public sealed class TheSecondLittlePig : LittlePigBase
{
    // 役職の元: SuperNewRoles
    public static readonly SimpleRoleInfo RoleInfo =
        SimpleRoleInfo.Create(
            typeof(TheSecondLittlePig),
            player => new TheSecondLittlePig(player),
            CustomRoles.TheSecondLittlePig,
            () => RoleTypes.Crewmate,
            CustomRoleTypes.Neutral,
            (int)Options.offsetId.Hamo + 191510, // 並び順だけに使う (メニューには出さない)
            null,
            "tlp2",
            "#ff637b",
            countType: CountTypes.None,
            flags: RoleFlags.DontShowOption
        );
    public TheSecondLittlePig(PlayerControl player) : base(RoleInfo, player)
    {
        count = LittlePigs.OptionSecondMaxGuardCount.GetInt();
    }
    protected override OptionItem ClearTaskPercent => LittlePigs.OptionSecondClearTaskPercent;
    int count;
    public override bool OnCheckMurderAsTarget(MurderInfo info)
    {
        if (info.IsSuicide || count <= 0 || !IsTaskConditionMet()) return true;
        count--;
        info.GuardPower = 2;
        Logger.Info($"{Player.GetNameWithRole()} がキルを防いだ (残り {count})", "LittlePigs");
        return true;
    }
    public override string GetProgressText(bool comms = false) => Utils.ColorString(count > 0 ? Color.cyan : Color.gray, $"[{count}]");
}

public sealed class TheThirdLittlePig : LittlePigBase
{
    // 役職の元: SuperNewRoles
    public static readonly SimpleRoleInfo RoleInfo =
        SimpleRoleInfo.Create(
            typeof(TheThirdLittlePig),
            player => new TheThirdLittlePig(player),
            CustomRoles.TheThirdLittlePig,
            () => RoleTypes.Crewmate,
            CustomRoleTypes.Neutral,
            (int)Options.offsetId.Hamo + 191520, // 並び順だけに使う (メニューには出さない)
            null,
            "tlp3",
            "#ff637b",
            countType: CountTypes.None,
            flags: RoleFlags.DontShowOption
        );
    public TheThirdLittlePig(PlayerControl player) : base(RoleInfo, player)
    {
        count = LittlePigs.OptionThirdMaxCounterCount.GetInt();
    }
    protected override OptionItem ClearTaskPercent => LittlePigs.OptionThirdClearTaskPercent;
    int count;
    public override bool OnCheckMurderAsTarget(MurderInfo info)
    {
        if (info.IsSuicide || count <= 0 || !IsTaskConditionMet()) return true;
        count--;
        info.GuardPower = 2;
        var killer = info.AttemptKiller;
        Logger.Info($"{Player.GetNameWithRole()} がキルを防いで {killer.GetNameWithRole()} へカウンター (残り {count})", "LittlePigs");
        // カウンターのキルは起きたことの結果なので、役職が外れても走らせる
        var self = Player; // 役職が外れると Player は空になるので控える
        _ = new LateTask(() =>
        {
            if (killer == null || !killer.IsAlive()) return;
            PlayerState.GetByPlayerId(killer.PlayerId).DeathReason = CustomDeathReason.Counter;
            killer.SetRealKiller(self);
            Kill.Suicide(killer);
            Utils.AddGameLog("LittlePigs", string.Format(GetString("TheThirdLittlePigCounterLog"), self.ColoredName(), killer.ColoredName()));
        }, 0.2f, "LittlePigs.Counter");
        return true;
    }
    public override string GetProgressText(bool comms = false) => Utils.ColorString(count > 0 ? Color.cyan : Color.gray, $"[{count}]");
}
