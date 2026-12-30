using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using AmongUs.GameOptions;
using Hazel;
using TownOfHostL.Patches;
using TownOfHostL.Roles.Core;
using TownOfHostL.Roles.Core.Interfaces;
using static TownOfHostL.Translator;

namespace TownOfHostL.Roles.Crewmate;

public sealed class Santa : PortedRole, IKiller
{
    bool IKiller.IsKiller => true;
    bool IKiller.CanKill => true;

    public static readonly SimpleRoleInfo RoleInfo =
        SimpleRoleInfo.Create(
            typeof(Santa),
            player => new Santa(player),
            CustomRoles.Santa,
            () => RoleTypes.Crewmate,
            CustomRoleTypes.Crewmate,
            (int)Options.offsetId.Hamo + 34600,
            SetupOptionItem,
            "snt",
            "#f29c9f",
            isDesyncImpostor: true
        );

    public Santa(PlayerControl player)
        : base(RoleInfo, player)
    {
        KillCooldown = OptKillCooldown.GetFloat();
        giftMode = false;
        giftCount = 0;
        tasksCompleted = false;
    }

    static OptionItem OptKillCooldown;
    static float KillCooldown;

    static OptionItem OptBalancerRate;
    static OptionItem OptSheriffRate;
    static OptionItem OptLighterRate;
    static OptionItem OptUltraStarRate;
    static OptionItem OptExpressRate;
    static OptionItem OptNiceGuesserRate;
    static OptionItem OptGiftLimit;
    static OptionItem OptCanGiftLovers;
    static OptionItem OptCanGiftMadmate;
    static OptionItem OptCanTaskCount;

    bool giftMode;
    int giftCount;
    bool tasksCompleted;

    private enum OptionName
    {
        SantaGiftRateBalancer,
        SantaGiftRateSheriff,
        SantaGiftRateLighter,
        SantaGiftRateUltraStar,
        SantaGiftRateExpress,
        SantaGiftRateNiceGuesser,
        SantaGiftLimit,
        SantaCanGiftLovers,
        SantaCanGiftMadmate,
        SantaCanTaskCount,
    }

    private static readonly Dictionary<byte, int> RememberedColorByPlayerId = new();
    [TownOfHostL.Attributes.GameModuleInitializer]
    public static void ResetGame() => RememberedColorByPlayerId.Clear();

    private static void SetupOptionItem()
    {
        OptBalancerRate = IntegerOptionItem.Create(
            RoleInfo, OptionName.SantaGiftRateBalancer,
            new(0, 100, 5), 20, false
        ).SetValueFormat(OptionFormat.Percent);

        OptSheriffRate = IntegerOptionItem.Create(
            RoleInfo, OptionName.SantaGiftRateSheriff,
            new(0, 100, 5), 20, false
        ).SetValueFormat(OptionFormat.Percent);

        OptLighterRate = IntegerOptionItem.Create(
            RoleInfo, OptionName.SantaGiftRateLighter,
            new(0, 100, 5), 20, false
        ).SetValueFormat(OptionFormat.Percent);

        OptUltraStarRate = IntegerOptionItem.Create(
            RoleInfo, OptionName.SantaGiftRateUltraStar,
            new(0, 100, 5), 20, false
        ).SetValueFormat(OptionFormat.Percent);

        OptExpressRate = IntegerOptionItem.Create(
            RoleInfo, OptionName.SantaGiftRateExpress,
            new(0, 100, 5), 20, false
        ).SetValueFormat(OptionFormat.Percent);

        OptNiceGuesserRate = IntegerOptionItem.Create(
            RoleInfo, OptionName.SantaGiftRateNiceGuesser,
            new(0, 100, 5), 20, false
        ).SetValueFormat(OptionFormat.Percent);

        OptKillCooldown = FloatOptionItem.Create(
            RoleInfo, "SantaKillCooldown",
            new(0.5f, 60f, 0.5f), 25f, false
        ).SetValueFormat(OptionFormat.Seconds);

        OptGiftLimit = IntegerOptionItem.Create(
            RoleInfo, OptionName.SantaGiftLimit,
            new(1, 100, 1), 15, false
        ).SetValueFormat(OptionFormat.Times);

        OptCanGiftLovers = BooleanOptionItem.Create(
            RoleInfo, OptionName.SantaCanGiftLovers,
            false, false
        );

        OptCanGiftMadmate = BooleanOptionItem.Create(
            RoleInfo, OptionName.SantaCanGiftMadmate,
            false, false
        );

        Options.OverrideTasksData.Create(RoleInfo);

        OptCanTaskCount = IntegerOptionItem.Create(
            RoleInfo, OptionName.SantaCanTaskCount,
            new(0, 99, 1), 0, false
        );
    }

    public override void Add()
    {
        giftMode = false;
        giftCount = 0;
        tasksCompleted = false;
        KillCooldown = OptKillCooldown.GetFloat();
        SetPetAction(OnPetUsed);
    }

    private void OnPetUsed()
    {
        if (!Player.IsAlive()) return;
        if (tasksCompleted) return;

        giftMode = !giftMode;
        ApplyModeDesync(giftMode);
        Utils.NotifyRoles(SpecifySeer: Player);
    }

    public override bool OnCompleteTask()
    {
        if (!AmongUsClient.Instance.AmHost) return true;
        if (tasksCompleted) return true;

        int need = OptCanTaskCount.GetInt();
        if (need > 0 ? !MyTaskState.HasCompletedEnoughCountOfTasks(need) : !MyTaskState.IsTaskFinished) return true;

        tasksCompleted = true;

        if (!giftMode)
        {
            giftMode = true;
            ApplyModeDesync(true);
        }

        Utils.NotifyRoles(SpecifySeer: Player);
        return true;
    }

    private void ApplyModeDesync(bool toGiftMode)
    {
        if (Is(PlayerControl.LocalPlayer)) return;
        if (!Player.IsAlive()) return;

        var roleType = toGiftMode ? RoleTypes.Impostor : RoleTypes.Crewmate;
        foreach (var pc in Main.AllAlivePlayerControls)
        {
            var role = pc.GetCustomRole();
            if (role.IsImpostor())
                pc.RpcSetRoleDesync(toGiftMode ? RoleTypes.Scientist : role.GetRoleTypes(), Player.GetClientId());
            if (Is(pc))
                pc.RpcSetRoleDesync(roleType, Player.GetClientId());
        }
    }

    public float CalculateKillCooldown() => KillCooldown;

    public bool CanUseKillButton()
    {
        if (!Player.IsAlive() || !giftMode) return false;
        var limit = OptGiftLimit?.GetInt() ?? 3;
        if (limit == 0) return true;
        return giftCount < limit;
    }

    public bool CanUseSabotageButton() => false;
    public bool CanUseImpostorVentButton() => false;

    public override RoleTypes? AfterMeetingRole
        => giftMode ? RoleTypes.Impostor : RoleTypes.Crewmate;

    public override void AfterMeetingTasks()
    {
        if (!Player.IsAlive()) return;
        After(() =>
        {
            ApplyModeDesync(giftMode);
            Player.RpcResetAbilityCooldown();
        }, Main.LagTime, "Reset-Santa");
    }

    public override void ApplyGameOptions(IGameOptions opt)
    {
        opt.SetVision(false);
    }

    public override void OnAddedMidGame()
    {
        base.OnAddedMidGame();
        if (giftMode && Player.IsAlive() && AmongUsClient.Instance.AmHost)
            ApplyModeDesync(true);
    }

    private static int GetGiftRate(CustomRoles role) => role switch
    {
        CustomRoles.Balancer => OptBalancerRate?.GetInt() ?? 0,
        CustomRoles.Sheriff => OptSheriffRate?.GetInt() ?? 0,
        CustomRoles.Lighter => OptLighterRate?.GetInt() ?? 0,
        CustomRoles.UltraStar => OptUltraStarRate?.GetInt() ?? 0,
        CustomRoles.Express => OptExpressRate?.GetInt() ?? 0,
        CustomRoles.NiceGuesser => OptNiceGuesserRate?.GetInt() ?? 0,
        _ => 0
    };

    private static CustomRoles RollGiftRole(CustomRoles[] giftRoles)
    {
        var weightedRoles = giftRoles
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
            return giftRoles[IRandom.Instance.Next(giftRoles.Length)];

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

        var targetRoleType = target.GetCustomRole().GetCustomRoleTypes();
        bool isLovers = target.Is(CustomRoles.Lovers) || target.Is(CustomRoles.MadonnaLovers);
        bool isMadmate = targetRoleType == CustomRoleTypes.Madmate;
        bool isCrew = targetRoleType == CustomRoleTypes.Crewmate;
        bool canGift = isCrew;
        if (!canGift && isLovers && (OptCanGiftLovers?.GetBool() ?? false)) canGift = true;
        if (!canGift && isMadmate && (OptCanGiftMadmate?.GetBool() ?? false)) canGift = true;

        if (!canGift)
        {
            PlayerState.GetByPlayerId(Player.PlayerId).DeathReason = CustomDeathReason.Suicide;
            Kill.Suicide(killer);
            return;
        }

        var limit = OptGiftLimit?.GetInt() ?? 3;
        if (limit > 0 && giftCount >= limit) return;

        CustomRoles[] giftRoles =
        {
            CustomRoles.Balancer,
            CustomRoles.Sheriff,
            CustomRoles.Lighter,
            CustomRoles.UltraStar,
            CustomRoles.Express,
            CustomRoles.NiceGuesser,
        };

        var role = RollGiftRole(giftRoles);
        var beforeRole = target.GetCustomRole();

        if (Walkure.TryRejectRoleChange(Player, target, Walkure.RoleChangeSource.Crewmate)) return;

        if (role == CustomRoles.UltraStar && beforeRole != CustomRoles.UltraStar)
            RememberedColorByPlayerId[target.PlayerId] = target.Data.DefaultOutfit.ColorId;

        bool resetExpressSpeed = beforeRole == CustomRoles.Express && role != CustomRoles.Express;
        if (resetExpressSpeed)
            TownOfHostL.Modules.PlayerSpeed.Remove(target.PlayerId, "Santa");

        SendRoleInfoNextMeeting(target.PlayerId);

        target.RpcChangeRole(role);

        if (beforeRole == CustomRoles.UltraStar &&
            role != CustomRoles.UltraStar &&
            RememberedColorByPlayerId.TryGetValue(target.PlayerId, out var originalColorId))
        {
            target.RpcSetColor((byte)originalColorId);
            RememberedColorByPlayerId.Remove(target.PlayerId);
        }

        if (role == CustomRoles.UltraStar)
        {
            var field = typeof(UltraStar).GetField("CanseeAllplayer", BindingFlags.NonPublic | BindingFlags.Static);
            field?.SetValue(null, true);
        }

        if (resetExpressSpeed)
            Utils.MarkEveryoneDirtySettings();

        giftCount++;

        killer.ResetKillCooldown();
        killer.SetKillCooldown();
        killer.RpcResetAbilityCooldown();

        _ = new LateTask(() => Utils.NotifyRoles(ForceLoop: true), 0.2f, "Santa Gift");
    }

    public override string GetProgressText(bool comms = false)
    {
        if (!giftMode) return "";
        var limit = OptGiftLimit?.GetInt() ?? 3;
        if (tasksCompleted)
            return limit == 0
                ? $"<color={RoleInfo.RoleColorCode}>({giftCount}) ∞</color>"
                : $"<color={RoleInfo.RoleColorCode}>({giftCount}/{limit}) ∞</color>";
        if (limit == 0) return $"<color={RoleInfo.RoleColorCode}>({giftCount})</color>";
        return $"<color={RoleInfo.RoleColorCode}>({giftCount}/{limit})</color>";
    }

    public bool OverrideKillButtonText(out string text)
    {
        text = GetString("Santa.Button");
        return true;
    }

}
