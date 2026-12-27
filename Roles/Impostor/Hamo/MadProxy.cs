using AmongUs.GameOptions;
using TownOfHostL.Roles.Core;
using TownOfHostL.Roles.Core.Interfaces;

namespace TownOfHostL.Roles.Impostor;

public sealed class MadProxy : RoleBase, IKiller
{
    // 役職の元: TownOfHost-hamo
    public static readonly SimpleRoleInfo RoleInfo =
        SimpleRoleInfo.Create(
            typeof(MadProxy),
            player => new MadProxy(player),
            CustomRoles.MadProxy,
            () => RoleTypes.Impostor,
            CustomRoleTypes.Madmate,
            (int)Options.offsetId.Hamo + 95100,
            null,
            "Mpx",
            flags: RoleFlags.DontShowOption
        );

    public MadProxy(PlayerControl player) : base(RoleInfo, player, () => HasTask.False) { }

    public bool CanUseKillButton() => Player.IsAlive();
    public float CalculateKillCooldown() => Surrogate.MadProxyKillCooldown;
    public bool CanUseSabotageButton() => false;
    public bool CanUseImpostorVentButton() => true;

    public void OnCheckMurderAsKiller(MurderInfo info)
    {
        if (!info.CanKill) return;
        if (SurrogateSystem.TryGetOwner(Player.PlayerId, out var owner) && info.AttemptTarget.PlayerId == owner.PlayerId)
            info.DoKill = false;
    }

    public void OnMurderPlayerAsKiller(MurderInfo info)
    {
        SurrogateSystem.ShareKillCooldownAfterKill(Player);
        SurrogateSystem.TransformProxyAfterKill(Player);
    }
}
