using AmongUs.GameOptions;
using TownOfHostL.Roles.Core;
using TownOfHostL.Roles.Core.Interfaces;
using UnityEngine;

namespace TownOfHostL.Roles.Neutral;

public sealed class Emptiness : PortedRole
{
    public static readonly SimpleRoleInfo RoleInfo =
        SimpleRoleInfo.Create(
            typeof(Emptiness),
            player => new Emptiness(player),
            CustomRoles.Emptiness,
            () => RoleTypes.Crewmate,
            CustomRoleTypes.Neutral,
            (int)Options.offsetId.Hamo + 552800,
            null,
            "emp",
            "#221d26",
            countType: CountTypes.None
        );

    public Emptiness(PlayerControl player)
        : base(RoleInfo, player)
    {
    }
}
