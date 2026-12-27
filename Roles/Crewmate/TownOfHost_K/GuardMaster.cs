using AmongUs.GameOptions;
using Hazel;
using TownOfHostL.Roles.Core;
using UnityEngine;

namespace TownOfHostL.Roles.Crewmate;

public sealed class GuardMaster : PortedRole
{
    public static readonly SimpleRoleInfo RoleInfo =
        SimpleRoleInfo.Create(
            typeof(GuardMaster),
            player => new GuardMaster(player),
            CustomRoles.GuardMaster,
            () => RoleTypes.Crewmate,
            CustomRoleTypes.Crewmate,
            (int)Options.offsetId.Hamo + 31800,
            SetupOptionItem,
            "gms",
            "#8FBC8B"
        );
    public GuardMaster(PlayerControl player)
    : base(
        RoleInfo,
        player
    )
    {
        CanSeeProtect = OptionCanSeeProtect.GetBool();
        AddGuardCount = OptionAddGuardCount.GetInt();
        Guard = 0;
        Awakened = !OptAwakening.GetBool() || OptAwakeningTaskcount.GetInt() < 1;
        timer = 0;
    }
    private static OptionItem OptionAddGuardCount;
    private static OptionItem OptionCanSeeProtect;
    private static int AddGuardCount;
    private static bool CanSeeProtect;
    static OptionItem OptAwakening;
    static OptionItem OptAwakeningTaskcount;
    bool Awakened;
    float timer = 0;
    int Guard = 0;
    enum OptionName
    {
        AddGuardCount,
        MadGuardianCanSeeWhoTriedToKill,
        GuardMasterGuessShield
    }
    static OptionItem OptionGuessShield;

    // タスクを全部終えたガードマスターは、ゲッサーに当てられても設定で守れる
    public static GuessShield.Mode GuessShieldFor(PlayerControl target)
        => OptionGuessShield != null && target?.GetRoleClass() is GuardMaster gm && gm.IsTaskFinished
            ? (GuessShield.Mode)OptionGuessShield.GetValue() : GuessShield.Mode.None;
    private static void SetupOptionItem()
    {
        OptionCanSeeProtect = BooleanOptionItem.Create(RoleInfo, OptionName.MadGuardianCanSeeWhoTriedToKill, true, false);
        OptionAddGuardCount = IntegerOptionItem.Create(RoleInfo, OptionName.AddGuardCount, new(1, 99, 1), 1, false)
            .SetValueFormat(OptionFormat.Times);
        OptAwakening = BooleanOptionItem.Create(RoleInfo, GeneralOption.TaskAwakening, false, false);
        OptAwakeningTaskcount = IntegerOptionItem.Create(RoleInfo, GeneralOption.AwakeningTaskcount, new(1, 255, 1), 5, false, OptAwakening);
        OptionGuessShield = StringOptionItem.Create(RoleInfo, OptionName.GuardMasterGuessShield, GuessShield.Selections, 0, false);
        Options.OverrideTasksData.Create(RoleInfo);
    }
    public override bool OnCheckMurderAsTarget(MurderInfo info)
    {
        (var killer, var target) = info.AttemptTuple;
        // 直接キル出来る役職チェック
        if (Guard <= 0) return true; // ガードなしで普通にキル

        if (!NameColorManager.TryGetData(killer, target, out var value) || value != RoleInfo.RoleColorCode)
        {
            NameColorManager.Add(killer.PlayerId, target.PlayerId);
            if (CanSeeProtect)
                NameColorManager.Add(target.PlayerId, killer.PlayerId, RoleInfo.RoleColorCode);
        }
        killer.RpcProtectedMurderPlayer(target);
        if (CanSeeProtect && Awakened) target.RpcProtectedMurderPlayer(target);
        info.GuardPower = 1;
        Guard--;
        Utils.AddGameLog($"GuardMaster", Player.ColoredName() + ":  " + string.Format(GetString("GuardMaster.Guard"), killer.ColoredName()));
        Logger.Info($"{target.GetNameWithRole().RemoveHtmlTags()} : ガード残り{Guard}回", "GuardMaster");
        Utils.NotifyRoles();
        if (timer < 5)
        {
            _ = new LateTask(() =>
            {
            }, 0.1f, "checkalive", true);
        }
        return true;
    }
    public override bool OnCompleteTask()
    {
        if (MyTaskState.HasCompletedEnoughCountOfTasks(OptAwakeningTaskcount.GetInt()))
        {
            if (Awakened == false)
                SendRoleInfoNextMeeting(Player.PlayerId);
            Awakened = true;
            timer = 0;
        }
        if (IsTaskFinished && Player.IsAlive())
            Guard += AddGuardCount;
        return true;
    }
    public override string GetProgressText(bool comms = false) => CanSeeProtect ? Utils.ColorString(Guard == 0 ? UnityEngine.Color.gray : RoleInfo.RoleColor, $"({Guard})") : "";
    public override CustomRoles Misidentify() => Awakened ? CustomRoles.NotAssigned : CustomRoles.Crewmate;
    public override void OnFixedUpdate(PlayerControl player) => timer += Time.fixedDeltaTime;

    public override void CheckWinner(GameOverReason reason)
    {
        if (Guard < (OptionAddGuardCount.GetInt() - 3) && Player.IsAlive())
        {
        }
    }

}
