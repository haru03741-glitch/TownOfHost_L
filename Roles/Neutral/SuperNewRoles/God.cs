using System.Linq;
using UnityEngine;
using AmongUs.GameOptions;

using TownOfHostL.Core.Win;
using TownOfHostL.Roles.Core;
using TownOfHostL.Roles.Core.Interfaces;
namespace TownOfHostL.Roles.Neutral;

public sealed class God : RoleBase, ISystemTypeUpdateHook, ISoloWinner, IDeathReasonSeeable
{
    public static readonly SimpleRoleInfo RoleInfo =
        SimpleRoleInfo.Create(
            typeof(God),
            player => new God(player),
            CustomRoles.God,
            () => RoleTypes.Crewmate,
            CustomRoleTypes.Neutral,
            (int)Options.offsetId.NeuY + 800,
            SetupOptionItem,
            "神",
            "#ffff00"
        );
    public God(PlayerControl player)
    : base(
        RoleInfo,
        player,
        () => HasTask.ForRecompute
    )
    {
        taskCompleteToWin = OptionTaskCompleteToWin.GetBool();
        viewVoteFor = OptionViewVoteFor.GetBool();

        if (Player != null)
        {
            foreach (var pc in Main.AllPlayerControls)
            {
                NameColorManager.Add(Player.PlayerId, pc.PlayerId);
            }
        }
    }
    private static OptionItem OptionTaskCompleteToWin;
    private static OptionItem OptionViewVoteFor;
    private static OptionItem OptionSeesDeathReason, OptionTaskCount, OptionCantFixReactor, OptionCantFixLights, OptionCantFixHeli, OptionCantFixComms;
    public bool CheckSeeDeathReason(PlayerControl seen) => OptionSeesDeathReason.GetBool();
    private static Options.OverrideTasksData Tasks;
    enum OptionName
    {
        GodTaskCompleteToWin,
        GodViewVoteFor,
        GodTaskCount,
        GodCanSeeDeathReason,
        GodCantFixReactor,
        GodCantFixLightsOut,
        GodCantFixHeli,
        GodCantFixComms,
    }
    private static bool taskCompleteToWin;
    private static bool viewVoteFor;
    public static void SetupOptionItem()
    {
        OptionTaskCompleteToWin = BooleanOptionItem.Create(RoleInfo, OptionName.GodTaskCompleteToWin, true, false);
        OptionTaskCount = IntegerOptionItem.Create(RoleInfo, OptionName.GodTaskCount, new(0, 999, 1), 0, false)
            .SetZeroNotation(OptionZeroNotation.Hyphen).SetValueFormat(OptionFormat.Pieces); // 0 は全部
        OptionSeesDeathReason = BooleanOptionItem.Create(RoleInfo, OptionName.GodCanSeeDeathReason, false, false);
        OptionCantFixReactor = BooleanOptionItem.Create(RoleInfo, OptionName.GodCantFixReactor, true, false);
        OptionCantFixLights = BooleanOptionItem.Create(RoleInfo, OptionName.GodCantFixLightsOut, true, false);
        OptionCantFixHeli = BooleanOptionItem.Create(RoleInfo, OptionName.GodCantFixHeli, true, false);
        OptionCantFixComms = BooleanOptionItem.Create(RoleInfo, OptionName.GodCantFixComms, true, false);
        OptionViewVoteFor = BooleanOptionItem.Create(RoleInfo, OptionName.GodViewVoteFor, false, false);
        Tasks = Options.OverrideTasksData.Create(RoleInfo);
    }
    public override bool NeedsSeenNames => true;

    public override void ApplyGameOptions(IGameOptions opt)
    {
        if (viewVoteFor)
        {
            opt.SetBool(BoolOptionNames.AnonymousVotes, false);
        }
    }
    public override bool KnowsRoleOf(PlayerControl seen, bool isMeeting) => true;
    public SoloWinTier SoloWinTier => SoloWinTier.Survival;
    /// <summary>勝てる神が 1 人でも生きていれば、生きている神が全員勝つ</summary>
    public bool CheckSoloWin(WinnerResolver.Context ctx, out CustomWinner winner)
    {
        winner = CustomWinner.God;
        return Player.IsAlive() && AnyGodCanWin();
    }
    private static bool AnyGodCanWin()
    {
        return Main.AllAlivePlayerControls.ToArray()
                .Any(p => p.Is(CustomRoles.God) &&
                          (!taskCompleteToWin || (OptionTaskCount.GetInt() > 0 ? p.GetPlayerTaskState().HasCompletedEnoughCountOfTasks(OptionTaskCount.GetInt()) : p.GetPlayerTaskState().IsTaskFinished)));
    }

    // コミュ
    bool ISystemTypeUpdateHook.UpdateHudOverrideSystem(HudOverrideSystemType switchSystem, byte amount)
    {
        if ((amount & HudOverrideSystemType.DamageBit) <= 0) return !OptionCantFixComms.GetBool();
        return true;
    }
    bool ISystemTypeUpdateHook.UpdateHqHudSystem(HqHudSystemType hqHudSystemType, byte amount)
    {
        var tags = (HqHudSystemType.Tags)(amount & HqHudSystemType.TagMask);
        if (tags == HqHudSystemType.Tags.FixBit) return !OptionCantFixComms.GetBool();
        return true;
    }
    // 停電
    bool ISystemTypeUpdateHook.UpdateSwitchSystem(SwitchSystem switchSystem, byte amount)
    {
        return !OptionCantFixLights.GetBool();
    }
    // O2
    bool ISystemTypeUpdateHook.UpdateLifeSuppSystem(LifeSuppSystemType switchSystem, byte amount)
    {
        return !OptionCantFixReactor.GetBool();
    }
    // リアクター
    bool ISystemTypeUpdateHook.UpdateReactorSystem(ReactorSystemType switchSystem, byte amount)
    {
        return !OptionCantFixReactor.GetBool();
    }
    bool ISystemTypeUpdateHook.UpdateHeliSabotageSystem(HeliSabotageSystem switchSystem, byte amount)
    {
        return !OptionCantFixHeli.GetBool();
    }
}
