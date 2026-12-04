using AmongUs.GameOptions;
using TownOfHostL.Roles.Core;
using static TownOfHostL.Translator;

namespace TownOfHostL.Roles.Crewmate;

/// <summary>
/// プクプク。生きたままタスクを終えると、設定のモードの能力が開く。
/// ガード: キルを決めた回数だけ防ぐ / 反射: キルした人を殺し返す / 道連れ: 殺されたら殺した人を道連れにする。
/// 死後の道連れ (設定): 生きている間に終えられなかった時、死んでから決めた会議の数までにタスクを終えると、殺した人を道連れにする。
/// </summary>
public sealed class Pukupuku : RoleBase
{
    // 役職の元: TownOfHost_Pko (TownOfHost-hamo 経由)
    public static readonly SimpleRoleInfo RoleInfo =
        SimpleRoleInfo.Create(
            typeof(Pukupuku),
            player => new Pukupuku(player),
            CustomRoles.Pukupuku,
            () => RoleTypes.Crewmate,
            CustomRoleTypes.Crewmate,
            (int)Options.offsetId.Hamo + 34200,
            SetupOptionItem,
            "Pukupuku",
            "#55ccff"
        );

    private static OptionItem ModeOption;
    private static OptionItem OptionGuardCount;
    private static OptionItem OptionNotifyOnGuard;
    private static OptionItem OptionPostDeathRevengeEnabled;
    private static OptionItem OptionPostDeathRevengeTurnLimit;

    private enum AbilityMode { Off, Guard, Reflect, Revenge }
    private enum OptionName
    {
        PukupukuGuardCount,
        PukupukuPostDeathTurnLimit,
        PukupukuNotifyOnGuard
    }

    private bool tasksCompleted = false;
    private bool completedWhileAlive = false;
    private bool revengeDone = false;
    private int guardUsedCount = 0;
    private readonly int guardMaxCount;
    private readonly bool notifyOnGuard;
    private readonly bool postDeathRevenge;
    private readonly int postDeathTurnLimit;
    private int meetingCountAfterDeath = 0;
    private bool isDead = false;
    private byte killerId = byte.MaxValue;

    public Pukupuku(PlayerControl player)
        : base(RoleInfo, player)
    {
        guardMaxCount = OptionGuardCount.GetInt();
        notifyOnGuard = OptionNotifyOnGuard.GetBool();
        postDeathRevenge = OptionPostDeathRevengeEnabled.GetBool();
        postDeathTurnLimit = OptionPostDeathRevengeTurnLimit.GetInt();
    }

    private static void SetupOptionItem()
    {
        ModeOption = StringOptionItem.Create(RoleInfo, "PukupukuAliveMode",
            new string[] { "PukupukuModeOff", "PukupukuModeGuard", "PukupukuModeReflect", "PukupukuModeRevenge" }, 1, false);
        OptionGuardCount = IntegerOptionItem.Create(RoleInfo, OptionName.PukupukuGuardCount, new(1, 10, 1), 1, false)
            .SetParent(ModeOption)
            .SetValueFormat(OptionFormat.Times);
        OptionNotifyOnGuard = BooleanOptionItem.Create(RoleInfo, OptionName.PukupukuNotifyOnGuard, true, false)
            .SetParent(ModeOption);
        OptionPostDeathRevengeEnabled = BooleanOptionItem.Create(RoleInfo, "PukupukuPostDeathRevenge", false, false);
        OptionPostDeathRevengeTurnLimit = IntegerOptionItem.Create(RoleInfo, OptionName.PukupukuPostDeathTurnLimit, new(1, 10, 1), 1, false)
            .SetParent(OptionPostDeathRevengeEnabled)
            .SetValueFormat(OptionFormat.day);
        SaruWarningOption.AddTo(RoleInfo);
    }

    private static AbilityMode GetMode() => (AbilityMode)ModeOption.GetValue();
    private PlayerControl Killer => killerId == byte.MaxValue ? null : Utils.GetPlayerById(killerId);

    public override bool OnCompleteTask()
    {
        if (tasksCompleted || !IsTaskFinished) return true;

        if (Player.IsAlive())
        {
            tasksCompleted = true;
            completedWhileAlive = true;
            Utils.SendMessage(Utils.ColorString(RoleInfo.RoleColor, GetString("PukupukuUnlocked")), Player.PlayerId);
            Utils.NotifyRoles(SpecifySeer: Player);
        }
        else if (!completedWhileAlive && postDeathRevenge && Killer != null
            && (postDeathTurnLimit <= 0 || meetingCountAfterDeath <= postDeathTurnLimit))
        {
            tasksCompleted = true;
            TryRevenge();
        }
        return true;
    }

    public override bool OnCheckMurderAsTarget(MurderInfo info)
    {
        if (!tasksCompleted || !completedWhileAlive) return true;
        var killer = info.AttemptKiller;
        if (info.IsSuicide) return true;

        switch (GetMode())
        {
            case AbilityMode.Guard:
                if (guardUsedCount >= guardMaxCount) return true;
                guardUsedCount++;
                // 守りの力を積むと、キルの判定が守られた見せ方をしてキルを止める
                info.GuardPower = 2;
                if (notifyOnGuard)
                    Utils.SendMessage(Utils.ColorString(RoleInfo.RoleColor, string.Format(GetString("PukupukuGuardNotice"), guardMaxCount - guardUsedCount)), Player.PlayerId);
                Logger.Info($"{Player.GetNameWithRole()} ガード ({guardUsedCount}/{guardMaxCount})", "Pukupuku");
                Utils.NotifyRoles(SpecifySeer: Player);
                return true;

            case AbilityMode.Reflect:
                info.DoKill = false;
                Logger.Info($"{Player.GetNameWithRole()} キルを反射 → {killer.GetNameWithRole()}", "Pukupuku");
                // 反射のキルは起きたことの結果なので、役職が外れても走らせる
                var self = Player; // 役職が外れると Player は空になるので控える
                _ = new LateTask(() =>
                {
                    if (killer == null || !killer.IsAlive()) return;
                    PlayerState.GetByPlayerId(killer.PlayerId).DeathReason = CustomDeathReason.Revenge;
                    killer.SetRealKiller(self);
                    if (Kill.Force(self, killer))
                        Utils.AddGameLog("Pukupuku", string.Format(GetString("PukupukuReflectLog"), self.ColoredName(), killer.ColoredName()));
                }, 0.1f, "Pukupuku.Reflect");
                return false;

            case AbilityMode.Revenge:
                killerId = killer.PlayerId;
                return true;

            default:
                return true;
        }
    }

    public override void OnMurderPlayerAsTarget(MurderInfo info)
    {
        isDead = true;
        if (!info.IsSuicide) killerId = info.AttemptKiller.PlayerId;
        if (tasksCompleted && completedWhileAlive && GetMode() == AbilityMode.Revenge)
            TryRevenge();
    }

    public override void OnStartMeeting()
    {
        if (isDead) meetingCountAfterDeath++;
    }

    private void TryRevenge()
    {
        if (revengeDone) return;
        var killer = Killer;
        if (killer == null || !killer.IsAlive() || killer == Player) return;

        revengeDone = true;
        PlayerState.GetByPlayerId(killer.PlayerId).DeathReason = CustomDeathReason.Poisoned;
        killer.SetRealKiller(Player);
        Kill.Suicide(killer);
        Utils.AddGameLog("Pukupuku", string.Format(GetString("PukupukuRevengeLog"), Player.ColoredName(), killer.ColoredName()));
        Logger.Info($"{Player.GetNameWithRole()} 道連れ → {killer.GetNameWithRole()}", "Pukupuku");
    }

    public override string GetLowerText(PlayerControl seer, PlayerControl seen = null, bool isForMeeting = false, bool isForHud = false)
    {
        seen ??= seer;
        if (!Is(seer) || seer.PlayerId != seen.PlayerId || !Player.IsAlive() || isForMeeting) return "";

        string size = isForHud ? "" : "<size=60%>";
        string text;
        if (!tasksCompleted) text = GetString("PukupukuLowerLocked");
        else text = GetMode() switch
        {
            AbilityMode.Guard => string.Format(GetString("PukupukuLowerGuard"), guardUsedCount, guardMaxCount),
            AbilityMode.Reflect => GetString("PukupukuLowerReflect"),
            AbilityMode.Revenge => GetString("PukupukuLowerRevenge"),
            _ => ""
        };
        if (text == "") return "";
        return size + Utils.ColorString(RoleInfo.RoleColor, text);
    }
}
