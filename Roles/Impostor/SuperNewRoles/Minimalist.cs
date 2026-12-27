using AmongUs.GameOptions;
using TownOfHostL.Roles.Core;
using TownOfHostL.Roles.Core.Interfaces;

namespace TownOfHostL.Roles.Impostor;

public sealed class Minimalist : PortedRole, IImpostor
{
    public static readonly SimpleRoleInfo RoleInfo =
        SimpleRoleInfo.Create(
            typeof(Minimalist),
            player => new Minimalist(player),
            CustomRoles.Minimalist,
            () => RoleTypes.Impostor,
            CustomRoleTypes.Impostor,
            (int)Options.offsetId.Hamo + 5600,
            SetupOptionItem,
            "mml"
        );

    public Minimalist(PlayerControl player) : base(RoleInfo, player)
    {
        KillCooldown = OptionKillCooldown.GetFloat();
        CanVent = OptionCanVent.GetBool();
        CanSabotage = OptionCanSabotage.GetBool();
    }

    static OptionItem OptionKillCooldown;
    static OptionItem OptionCanVent;
    static OptionItem OptionCanSabotage;

    static float KillCooldown;
    static bool CanVent;
    static bool CanSabotage;

    enum OptionName
    {
        MinimalistCanVent,
        MinimalistCanSabotage,
    }

    static void SetupOptionItem()
    {
        OptionKillCooldown = FloatOptionItem.Create(RoleInfo, GeneralOption.KillCooldown,
            new(0f, 60f, 0.5f), 10f, false).SetValueFormat(OptionFormat.Seconds);
        OptionCanVent = BooleanOptionItem.Create(RoleInfo, OptionName.MinimalistCanVent, false, false);
        OptionCanSabotage = BooleanOptionItem.Create(RoleInfo, OptionName.MinimalistCanSabotage, false, false);
    }

    public float CalculateKillCooldown() => KillCooldown;
    public bool CanUseSabotageButton() => CanSabotage;
    public bool CanUseImpostorVentButton() => CanVent;

    public override bool CanClickUseVentButton => CanVent;
    public override bool OnEnterVent(PlayerPhysics physics, int ventId) => CanVent;
}
