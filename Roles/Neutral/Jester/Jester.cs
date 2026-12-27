using AmongUs.GameOptions;

using TownOfHostL.Roles.Core;

namespace TownOfHostL.Roles.Neutral;
public sealed class Jester : RoleBase
{
    public static readonly SimpleRoleInfo RoleInfo =
        SimpleRoleInfo.Create(
            typeof(Jester),
            player => new Jester(player),
            CustomRoles.Jester,
            () => OptionCanVent.GetBool() ? RoleTypes.Engineer : RoleTypes.Crewmate,
            CustomRoleTypes.Neutral,
            (int)Options.offsetId.NeuTOH + 0,
            SetupOptionItem,
            "ジェスター",
            "#ec62a5",
            flags: RoleFlags.FakeTasksLabel
        );
    public Jester(PlayerControl player)
    : base(
        RoleInfo,
        player
    )
    {
    }
    private static OptionItem OptionCanVent, OptionRequireTask;
    private static bool RequiresTasks => OptionRequireTask?.GetBool() ?? false;
    enum OptionName { JesterRequireTask }
    public static bool CanVent => OptionCanVent?.GetBool() ?? false;
    private static void SetupOptionItem()
    {
        OptionCanVent = BooleanOptionItem.Create(RoleInfo, GeneralOption.CanVent, false, false);
        OptionRequireTask = BooleanOptionItem.Create(RoleInfo, OptionName.JesterRequireTask, false, false);
        Options.OverrideTasksData.Create(RoleInfo, OptionRequireTask);
    }
    public static bool TasksAreFake => !RequiresTasks;
    public override void ApplyGameOptions(AmongUs.GameOptions.IGameOptions opt)
    {
        AURoleOptions.EngineerCooldown = 0f;
        AURoleOptions.EngineerInVentMaxTime = 0f;
    }
    public override void OnExileWrapUp(NetworkedPlayerInfo exiled, ref bool DecidedWinner)
    {
        if (!AmongUsClient.Instance.AmHost || Player.PlayerId != exiled.PlayerId) return;
        if (RequiresTasks && !IsTaskFinished) return;

        if (CustomWinnerHolder.ResetAndSetAndChWinner(CustomWinner.Jester, exiled.PlayerId)) DecidedWinner = true;
    }
}