using AmongUs.GameOptions;

using TownOfHostL.Roles.Core;
using TownOfHostL.Roles.Core.Interfaces;

namespace TownOfHostL.Roles.Crewmate;
public sealed class Doctor : RoleBase, IDeathReasonSeeable
{
    public static readonly SimpleRoleInfo RoleInfo =
        SimpleRoleInfo.Create(
            typeof(Doctor),
            player => new Doctor(player),
            CustomRoles.Doctor,
            () => OptionHasVital.GetBool() ? RoleTypes.Scientist : RoleTypes.Crewmate,
            CustomRoleTypes.Crewmate,
            (int)Options.offsetId.CrewTOH + 700,
            SetupOptionItem,
            "ドクター",
            "#80ffdd"
        );
    public Doctor(PlayerControl player)
    : base(
        RoleInfo,
        player
    )
    {
        TaskCompletedBatteryCharge = OptionTaskCompletedBatteryCharge.GetFloat();
        HasVital = OptionHasVital.GetBool();
    }
    private static OptionItem OptionHasVital;
    private static OptionItem OptionTaskCompletedBatteryCharge;
    private static OptionItem OptionActiveComms;
    enum OptionName
    {
        DoctorTaskCompletedBatteryCharge,
        DoctorHasVital
    }
    private static float TaskCompletedBatteryCharge;
    private static bool HasVital;

    private static void SetupOptionItem()
    {
        OptionHasVital = BooleanOptionItem.Create(RoleInfo, OptionName.DoctorHasVital, true, false);
        OptionTaskCompletedBatteryCharge = FloatOptionItem.Create(RoleInfo, OptionName.DoctorTaskCompletedBatteryCharge, new(0f, 10f, 1f), 5f, false, OptionHasVital)
            .SetValueFormat(OptionFormat.Seconds);
        OptionActiveComms = BooleanOptionItem.Create(RoleInfo, GeneralOption.CanUseActiveComms, true, false);
    }
    public bool CheckSeeDeathReason(PlayerControl seen) => OptionActiveComms.GetBool() || !Utils.IsActive(SystemTypes.Comms);
    public override bool NeedsSeenNames => true;

    public override void ApplyGameOptions(IGameOptions opt)
    {
        AURoleOptions.ScientistCooldown = 0f;
        AURoleOptions.ScientistBatteryCharge = TaskCompletedBatteryCharge;
    }
}