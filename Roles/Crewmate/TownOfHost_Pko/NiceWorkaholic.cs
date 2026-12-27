using AmongUs.GameOptions;
using System.Linq;
using TownOfHostL.Roles.Core;

namespace TownOfHostL.Roles.Crewmate;

public sealed class NiceWorkaholic : RoleBase
{
    // 役職の元: TownOfHost_Pko (TownOfHost-hamo 経由)
    public static readonly SimpleRoleInfo RoleInfo =
        SimpleRoleInfo.Create(
            typeof(NiceWorkaholic),
            player => new NiceWorkaholic(player),
            CustomRoles.NiceWorkaholic,
            () => OptionCanVent.GetBool() ? RoleTypes.Engineer : RoleTypes.Crewmate,
            CustomRoleTypes.Crewmate,
            (int)Options.offsetId.Hamo + 33700,
            SetupOptionItem,
            "nwh",
            "#008b8b",
            introSound: () => ShipStatus.Instance?.CommonTasks
                .FirstOrDefault(t => t.TaskType == TaskTypes.FixWiring)
                ?.MinigamePrefab.OpenSound,
            flags: RoleFlags.KeepsTasksWhenDead
        );

    public NiceWorkaholic(PlayerControl player)
    : base(RoleInfo, player, () => HasTask.ForRecompute)
    {
        ventCooldown = OptionVentCooldown.GetFloat();
        CanWinAtDeath = OptionWinAtDeath.GetBool();
    }

    private static OptionItem OptionCanVent;
    private static OptionItem OptionVentCooldown;
    private static OptionItem OptionWinAtDeath;

    enum OptionName { NiceWorkaholicCanWinAtDeath }

    private static bool CanWinAtDeath;
    private static float ventCooldown;

    private static void SetupOptionItem()
    {
        OptionCanVent = BooleanOptionItem.Create(RoleInfo, GeneralOption.CanVent, false, false);
        OptionVentCooldown = FloatOptionItem.Create(RoleInfo, GeneralOption.Cooldown,
            new(0f, 180f, 2.5f), 0f, false, OptionCanVent)
            .SetValueFormat(OptionFormat.Seconds);
        OptionWinAtDeath = BooleanOptionItem.Create(RoleInfo, OptionName.NiceWorkaholicCanWinAtDeath, false, false);
        Options.OverrideTasksData.Create(RoleInfo);
    }

    public override void ApplyGameOptions(IGameOptions opt)
    {
        AURoleOptions.EngineerCooldown = ventCooldown;
        AURoleOptions.EngineerInVentMaxTime = 0;
    }

    public override bool OnCompleteTask()
    {
        if (!AmongUsClient.Instance.AmHost) return true;
        if (!IsTaskFinished) return true;
        if (!CanWinAtDeath && !Player.IsAlive()) return true;

        if (GameEndChecker.EndingStarted) return true;
        if (Options.NoGameEndByRole.GetBool()) return true;
        CustomWinnerHolder.ResetAndSetWinner(CustomWinner.Crewmate);
        foreach (var pc in Main.AllPlayerControls)
        {
            if (pc.PlayerId == Player.PlayerId || (pc.Is(CustomRoleTypes.Crewmate) && TownOfHostL.Core.PlayerTraits.WinsWithBaseTeam(pc)))
                CustomWinnerHolder.WinnerIds.Add(pc.PlayerId);
        }

        Utils.AddGameLog("NiceWorkaholic",
            $"{Player.ColoredName()} が全タスク完了！クルー陣営勝利！");

        GameManager.Instance.enabled = false;
        GameEndChecker.StartEndGame(TownOfHostL.Core.Win.WinnerResolver.ResolveAdditional(GameOverReason.CrewmatesByTask));

        return true;
    }

    public override void OverrideProgressTextAsSeen(PlayerControl seer, ref bool enabled, ref string text)
    {
        seer ??= Player;
        if (!Player.IsAlive() && !CanWinAtDeath)
        {
            text = "";
            return;
        }
        if (Is(seer) || seer.Is(CustomRoles.GM)) return;
        text = $"(?/{MyTaskState.AllTasksCount})";
    }
}