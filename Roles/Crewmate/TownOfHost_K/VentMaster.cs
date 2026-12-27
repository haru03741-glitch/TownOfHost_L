using AmongUs.GameOptions;

using TownOfHostL.Roles.Core;

namespace TownOfHostL.Roles.Crewmate;

public sealed class VentMaster : PortedRole
{
    public static readonly SimpleRoleInfo RoleInfo =
        SimpleRoleInfo.Create(
            typeof(VentMaster),
            player => new VentMaster(player),
            CustomRoles.VentMaster,
            () => CanUseVent.GetBool() ? RoleTypes.Engineer : RoleTypes.Crewmate,
            CustomRoleTypes.Crewmate,
            (int)Options.offsetId.Hamo + 36500,
            SetUpOptionItem,
            "vm",
            "#ff6666",
            introSound: () => GetIntroSound(RoleTypes.Noisemaker)
        );
    public VentMaster(PlayerControl player)
    : base(
        RoleInfo,
        player
    )
    {
        Holdings.SubscribeShared(CustomRoleManager.OnEnterVentOthers, OnEnterVentOthers);
        callcount = 0;
    }
    int callcount;
    static OptionItem CanUseVent;
    static void SetUpOptionItem()
    {
        CanUseVent = BooleanOptionItem.Create(RoleInfo, GeneralOption.CanVent, true, false);
    }
    public override void ApplyGameOptions(IGameOptions opt)
    {
        AURoleOptions.EngineerCooldown = 0;
        AURoleOptions.EngineerInVentMaxTime = 0;
    }
    public static bool OnEnterVentOthers(PlayerPhysics physics, int ventId)
    {
        var user = physics.myPlayer;
        if (!user.Is(CustomRoles.VentMaster))
        {
            foreach (var seer in Main.AllPlayerControls)
            {
                if (seer.Is(CustomRoles.VentMaster) && seer.PlayerId != user.PlayerId)
                {
                    if (seer.IsAlive() && GameStates.IsInTask)
                        seer.KillFlash();
                    if (MagicalGirl.TryGetEffectiveRole<VentMaster>(seer, out var ventMaster)) ventMaster.callcount++;
                }
            }
        }
        return true;
    }
    public override void CheckWinner(GameOverReason reason)
    {
    }
}
