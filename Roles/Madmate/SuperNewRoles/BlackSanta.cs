using System.Collections.Generic;
using System.Linq;
using AmongUs.GameOptions;
using Hazel;
using TownOfHostL.Patches;
using TownOfHostL.Roles.Core;
using TownOfHostL.Roles.Core.Interfaces;
using TownOfHostL.Roles.Crewmate;
using static TownOfHostL.Translator;

namespace TownOfHostL.Roles.Madmate;

public sealed class BlackSanta : PortedRole, IKiller, IKillFlashSeeable, IDeathReasonSeeable
{
    bool IKiller.IsKiller => true;
    bool IKiller.CanKill => true;

    public static readonly SimpleRoleInfo RoleInfo =
        SimpleRoleInfo.Create(
            typeof(BlackSanta),
            player => new BlackSanta(player),
            CustomRoles.BlackSanta,
            () => OptCanUseVent.GetBool() ? RoleTypes.Engineer : RoleTypes.Crewmate,
            CustomRoleTypes.Madmate,
            (int)Options.offsetId.Hamo + 22600,
            SetupOptionItem,
            "bst",
            isDesyncImpostor: true
        );

    public BlackSanta(PlayerControl player)
    : base(
        RoleInfo,
        player,
        () => HasTask.ForRecompute)
    {
        Cooldown = OptCooldown.GetFloat();
        giftCount = 0;
        giftMode = false;
        tasksCompleted = false;
        MyTaskState.NeedTaskCount = OptNeedsTaskForKnowImpostors.GetBool() ? OptNeededTaskCountForKnowImpostors.GetInt() : 0;
    }

    static OptionItem OptCooldown;
    static OptionItem OptGiftLimit;
    static OptionItem OptTryLoverToDeath;

    static OptionItem OptEvilGuesserRate;
    static OptionItem OptSelfBomberRate;
    static OptionItem OptPenguinRate;
    static OptionItem OptHadouHoRate;
    static OptionItem OptTimeSleeperRate;
    static OptionItem OptReloaderRate;
    static OptionItem OptEvilMakerRate;
    static OptionItem OptBorderKillerRate;

    static OptionItem OptCanUseVent;
    static OptionItem OptHasImpostorVision;
    static OptionItem OptCanKnowImpostors;
    static OptionItem OptNeedsTaskForKnowImpostors;
    static OptionItem OptNeededTaskCountForKnowImpostors;

    static float Cooldown;
    int giftCount;
    bool giftMode;
    bool tasksCompleted;
    private static RoleTypes TaskModeRoleType => (OptCanUseVent?.GetBool() ?? true) ? RoleTypes.Engineer : RoleTypes.Crewmate;
    private enum OptionName
    {
        SantaAbilityCooldown,
        SantaCanUseAbilityCount,
        SantaTryLoverToDeath,
        BlackSantaEvilGuesserPercentage,
        BlackSantaSelfBomberPercentage,
        BlackSantaPenguinPercentage,
        BlackSantaWaveCannonPercentage,
        BlackSantaTimeSleeperPercentage,
        BlackSantaReloaderPercentage,
        BlackSantaEvilMakerPercentage,
        BlackSantaBorderKillerPercentage,
        BlackSantaCanKnowImpostors,
        BlackSantaNeedsTaskForKnowImpostors,
        BlackSantaNeededTaskCountForKnowImpostors,
    }

    private static void SetupOptionItem()
    {
        // サンタ機能
        OptCooldown = FloatOptionItem.Create(
            RoleInfo, OptionName.SantaAbilityCooldown,
            new(0f, 180f, 2.5f), 25f, false
        ).SetValueFormat(OptionFormat.Seconds);

        OptGiftLimit = IntegerOptionItem.Create(
            RoleInfo, OptionName.SantaCanUseAbilityCount,
            new(1, 100, 1), 15, false
        ).SetValueFormat(OptionFormat.Times);

        OptTryLoverToDeath = BooleanOptionItem.Create(
            RoleInfo, OptionName.SantaTryLoverToDeath,
            false, false
        );

        // 役職配布設定
        OptEvilGuesserRate = IntegerOptionItem.Create(
            RoleInfo, OptionName.BlackSantaEvilGuesserPercentage,
            new(0, 100, 5), 0, false
        ).SetValueFormat(OptionFormat.Percent);

        OptSelfBomberRate = IntegerOptionItem.Create(
            RoleInfo, OptionName.BlackSantaSelfBomberPercentage,
            new(0, 100, 5), 0, false
        ).SetValueFormat(OptionFormat.Percent);

        OptPenguinRate = IntegerOptionItem.Create(
            RoleInfo, OptionName.BlackSantaPenguinPercentage,
            new(0, 100, 5), 0, false
        ).SetValueFormat(OptionFormat.Percent);

        OptHadouHoRate = IntegerOptionItem.Create(
            RoleInfo, OptionName.BlackSantaWaveCannonPercentage,
            new(0, 100, 5), 0, false
        ).SetValueFormat(OptionFormat.Percent);

        OptTimeSleeperRate = IntegerOptionItem.Create(
            RoleInfo, OptionName.BlackSantaTimeSleeperPercentage,
            new(0, 100, 5), 0, false
        ).SetValueFormat(OptionFormat.Percent);


        OptReloaderRate = IntegerOptionItem.Create(
            RoleInfo, OptionName.BlackSantaReloaderPercentage,
            new(0, 100, 5), 0, false
        ).SetValueFormat(OptionFormat.Percent);

        OptEvilMakerRate = IntegerOptionItem.Create(
            RoleInfo, OptionName.BlackSantaEvilMakerPercentage,
            new(0, 100, 5), 0, false
        ).SetValueFormat(OptionFormat.Percent);

        OptBorderKillerRate = IntegerOptionItem.Create(
            RoleInfo, OptionName.BlackSantaBorderKillerPercentage,
            new(0, 100, 5), 0, false
        ).SetValueFormat(OptionFormat.Percent);

        // マッドメイト機能
        OptCanUseVent = BooleanOptionItem.Create(
            RoleInfo, GeneralOption.CanVent, true, false
        );

        OptHasImpostorVision = BooleanOptionItem.Create(
            RoleInfo, GeneralOption.ImpostorVision, true, false
        );

        OptCanKnowImpostors = BooleanOptionItem.Create(
            RoleInfo, OptionName.BlackSantaCanKnowImpostors, true, false
        );

        OptNeedsTaskForKnowImpostors = BooleanOptionItem.Create(
            RoleInfo, OptionName.BlackSantaNeedsTaskForKnowImpostors, false, false, OptCanKnowImpostors
        );

        OptNeededTaskCountForKnowImpostors = IntegerOptionItem.Create(
            RoleInfo, OptionName.BlackSantaNeededTaskCountForKnowImpostors,
            new(1, 100, 1), 3, false, OptNeedsTaskForKnowImpostors
        ).SetValueFormat(OptionFormat.Pieces);

        Options.OverrideTasksData.Create(RoleInfo);
    }

    public override void Add()
    {
        giftCount = 0;
        giftMode = false;
        tasksCompleted = false;
        Cooldown = OptCooldown.GetFloat();
        SetPetAction(OnPetUsed);
        CheckAndAddNameColorToImpostors();

        if (KnowsImpostors())
        {
            giftMode = true;
            ApplyModeDesync(true);
        }
    }

    private void OnPetUsed()
    {
        if (!Player.IsAlive()) return;
        if (tasksCompleted || KnowsImpostors()) return;

        giftMode = !giftMode;
        ApplyModeDesync(giftMode);
        Utils.NotifyRoles(SpecifySeer: Player);
    }

    private void ApplyModeDesync(bool toGiftMode)
    {
        if (Is(PlayerControl.LocalPlayer)) return;
        if (!Player.IsAlive()) return;

        var roleType = toGiftMode ? RoleTypes.Impostor : TaskModeRoleType;
        foreach (var pc in Main.AllAlivePlayerControls)
        {
            var role = pc.GetCustomRole();
            if (role.IsImpostor())
                pc.RpcSetRoleDesync(toGiftMode ? RoleTypes.Scientist : role.GetRoleTypes(), Player.GetClientId());
            if (Is(pc))
                pc.RpcSetRoleDesync(roleType, Player.GetClientId());
        }
    }

    public override bool OnCompleteTask()
    {
        CheckAndAddNameColorToImpostors();

        if (!AmongUsClient.Instance.AmHost) return true;

        bool becameLockedIn = false;

        if (!tasksCompleted && !giftMode && KnowsImpostors())
        {
            giftMode = true;
            becameLockedIn = true;
        }

        if (!tasksCompleted && MyTaskState.IsTaskFinished)
        {
            tasksCompleted = true;
            if (!giftMode)
            {
                giftMode = true;
                becameLockedIn = true;
            }
        }

        if (becameLockedIn) ApplyModeDesync(true);
        Utils.NotifyRoles(SpecifySeer: Player);
        return true;
    }

    private bool KnowsImpostors()
    {
        if (!OptCanKnowImpostors.GetBool()) return false;
        if (!OptNeedsTaskForKnowImpostors.GetBool()) return true;
        return MyTaskState.HasCompletedEnoughCountOfTasks(OptNeededTaskCountForKnowImpostors.GetInt());
    }

    private void CheckAndAddNameColorToImpostors()
    {
        if (!KnowsImpostors()) return;

        foreach (var impostor in Main.AllPlayerControls.Where(pc => pc.Is(CustomRoleTypes.Impostor)))
        {
            NameColorManager.Add(Player.PlayerId, impostor.PlayerId, Player.GetRoleColorCode());
        }
    }

    public float CalculateKillCooldown() => Cooldown;

    public bool CanUseKillButton()
    {
        if (!Player.IsAlive() || !giftMode) return false;
        var limit = OptGiftLimit?.GetInt() ?? 1;
        if (limit == 0) return true;
        return giftCount < limit;
    }

    public bool CanUseSabotageButton() => false;
    public bool CanUseImpostorVentButton() => OptCanUseVent?.GetBool() ?? true;

    public bool? CheckKillFlash(MurderInfo info) => Options.MadmateCanSeeKillFlash.GetBool();
    public bool? CheckSeeDeathReason(PlayerControl seen) => Options.MadmateCanSeeDeathReason.GetBool();

    public override void ApplyGameOptions(IGameOptions opt)
    {
        opt.SetVision(OptHasImpostorVision?.GetBool() ?? true);
    }

    public override RoleTypes? AfterMeetingRole
        => giftMode ? RoleTypes.Impostor : TaskModeRoleType;

    public override void AfterMeetingTasks()
    {
        if (!Player.IsAlive()) return;
        After(() =>
        {
            ApplyModeDesync(giftMode);
            Player.RpcResetAbilityCooldown();
        }, Main.LagTime, "Reset-BlackSanta");
    }

    public override void OnAddedMidGame()
    {
        base.OnAddedMidGame();
        if (giftMode && Player.IsAlive() && AmongUsClient.Instance.AmHost)
            ApplyModeDesync(true);
    }

    private static int GetGiftRate(CustomRoles role) => role switch
    {
        CustomRoles.EvilGuesser => OptEvilGuesserRate?.GetInt() ?? 0,
        CustomRoles.SelfBomber => OptSelfBomberRate?.GetInt() ?? 0,
        CustomRoles.Penguin => OptPenguinRate?.GetInt() ?? 0,
        CustomRoles.HadouHo => OptHadouHoRate?.GetInt() ?? 0,
        CustomRoles.TimeSleeper => OptTimeSleeperRate?.GetInt() ?? 0,
        CustomRoles.Reloader => OptReloaderRate?.GetInt() ?? 0,
        CustomRoles.EvilMaker => OptEvilMakerRate?.GetInt() ?? 0,
        CustomRoles.BorderKiller => OptBorderKillerRate?.GetInt() ?? 0,
        _ => 0
    };

    private static readonly CustomRoles[] GiftRoles =
    {
        CustomRoles.EvilGuesser,
        CustomRoles.SelfBomber,
        CustomRoles.Penguin,
        CustomRoles.HadouHo,
        CustomRoles.TimeSleeper,
        CustomRoles.Reloader,
        CustomRoles.EvilMaker,
        CustomRoles.BorderKiller,
    };

    private static CustomRoles RollGiftRole()
    {
        var weightedRoles = GiftRoles
            .Select(role =>
            {
                var weight = GetGiftRate(role);
                if (weight < 0) weight = 0;
                if (weight > 100) weight = 100;
                return (Role: role, Weight: weight);
            })
            .Where(x => x.Weight > 0)
            .ToArray();

        if (weightedRoles.Length == 0)
            return GiftRoles[IRandom.Instance.Next(GiftRoles.Length)];

        var totalWeight = weightedRoles.Sum(x => x.Weight);
        var roll = IRandom.Instance.Next(totalWeight);
        var acc = 0;
        foreach (var entry in weightedRoles)
        {
            acc += entry.Weight;
            if (roll < acc) return entry.Role;
        }
        return weightedRoles[weightedRoles.Length - 1].Role;
    }

    public void OnCheckMurderAsKiller(MurderInfo info)
    {
        var (killer, target) = info.AttemptTuple;
        info.DoKill = false;

        if (target.PlayerId == killer.PlayerId) return;

        bool tryLoverToDeath = OptTryLoverToDeath?.GetBool() ?? false;
        bool isLovers = target.Is(CustomRoles.Lovers) || target.Is(CustomRoles.MadonnaLovers);

        if (isLovers && !tryLoverToDeath)
        {
            SantaSuicide();
            return;
        }

        if (target.GetCustomRole().GetCustomRoleTypes() != CustomRoleTypes.Impostor)
        {
            SantaSuicide();
            return;
        }

        var limit = OptGiftLimit?.GetInt() ?? 1;
        if (limit > 0 && giftCount >= limit) return;

        var role = RollGiftRole();
        var beforeRole = target.GetCustomRole();

        if (beforeRole == role)
        {
            killer.ResetKillCooldown();
            killer.SetKillCooldown();
            killer.RpcResetAbilityCooldown();
            return;
        }

        if (Walkure.TryRejectRoleChange(Player, target, Walkure.RoleChangeSource.Impostor)) return;

        SendRoleInfoNextMeeting(target.PlayerId);

        target.RpcChangeRole(role);

        giftCount++;

        killer.ResetKillCooldown();
        killer.SetKillCooldown();
        killer.RpcResetAbilityCooldown();

        After(() =>
        {
            if (!Player.IsAlive()) return;
            ApplyModeDesync(giftMode);
            if (target != null && target.IsAlive())
                target.RpcResetAbilityCooldown();
        }, 0.3f, "BlackSanta_PostGiftFix");
        Logger.Info($"{Player.Data?.PlainName()} が {target.Data?.PlainName()} に {role} をプレゼント", "BlackSanta");
        _ = new LateTask(() => Utils.NotifyRoles(ForceLoop: true), 0.2f, "BlackSanta Gift");
    }

    private void SantaSuicide()
    {
        PlayerState.GetByPlayerId(Player.PlayerId).DeathReason = CustomDeathReason.Suicide;
        Kill.Suicide(Player);
    }

    public override string GetProgressText(bool comms = false)
    {
        if (!giftMode) return "";
        var limit = OptGiftLimit?.GetInt() ?? 1;
        if (tasksCompleted)
            return limit == 0
                ? $"<color={RoleInfo.RoleColorCode}>({giftCount}) ∞</color>"
                : $"<color={RoleInfo.RoleColorCode}>({giftCount}/{limit}) ∞</color>";
        if (limit == 0) return $"<color={RoleInfo.RoleColorCode}>({giftCount})</color>";
        return $"<color={RoleInfo.RoleColorCode}>({giftCount}/{limit})</color>";
    }

    public bool OverrideKillButtonText(out string text)
    {
        text = GetString("SantaButtonText");
        return true;
    }

}
