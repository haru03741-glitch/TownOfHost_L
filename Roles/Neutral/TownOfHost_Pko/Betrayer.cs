using AmongUs.GameOptions;
using TownOfHostL.Roles.Core;
using TownOfHostL.Roles.Core.Interfaces;
using TownOfHostL.Roles.Madmate;
using UnityEngine;

namespace TownOfHostL.Roles.Neutral;

/// <summary>裏切ったドールベトレイヤーが、次の会議の後になる役職</summary>
public sealed class Betrayer : PortedRole, IKiller, ISchrodingerCatOwner
{
    public static readonly SimpleRoleInfo RoleInfo =
        SimpleRoleInfo.Create(
            typeof(Betrayer),
            player => new Betrayer(player),
            CustomRoles.Betrayer,
            () => RoleTypes.Impostor,
            CustomRoleTypes.Neutral,
            (int)Options.offsetId.Hamo + 994200,
            null,
            "Bet",
            "#8b2551",
            true,
            countType: CountTypes.MadBetrayer,
            assignInfo: new RoleAssignInfo(CustomRoles.Betrayer, CustomRoleTypes.Neutral)
            {
                IsInitiallyAssignableCallBack = () => false
            },
            flags: RoleFlags.NeutralKiller
        );
    public Betrayer(PlayerControl player) : base(RoleInfo, player, () => HasTask.False) { }

    public override void ApplyGameOptions(IGameOptions opt) => opt.SetVision(MadBetrayer.OptionHasImpostorVision.GetBool());
    public SchrodingerCat.TeamType SchrodingerCatChangeTo => SchrodingerCat.TeamType.Betrayer;
    public float CalculateKillCooldown() => MadBetrayer.OptionKillCoolDown.GetFloat();
    public bool CanUseSabotageButton() => MadBetrayer.OptionCanUseSabotage.GetBool();
    public bool CanUseImpostorVentButton() => MadBetrayer.OptionCanVent.GetBool();

    // キルできるようになったマッド・ドールベトレイヤーが分かる
    protected override void RoleNameAsSeer(PlayerControl seen, ref bool enabled, ref Color roleColor, ref string roleText, ref bool addon)
    {
        if (!DollBetrayer.OptionCanSeeOther.GetBool()) return;
        if (seen.GetRoleClass() is not (MadBetrayer { IsTaskFinished: true } or DollBetrayer { IsTaskFinished: true })) return;
        var role = seen.GetCustomRole();
        enabled = true;
        addon = false;
        roleText = GetString(role.ToString());
        roleColor = Utils.GetRoleColor(role);
    }
}
