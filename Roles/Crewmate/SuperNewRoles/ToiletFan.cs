using AmongUs.GameOptions;

using TownOfHostL.Roles.Core;

namespace TownOfHostL.Roles.Crewmate;

public sealed class ToiletFan : PortedRole
{
    public static readonly SimpleRoleInfo RoleInfo =
        SimpleRoleInfo.Create(
            typeof(ToiletFan),
            player => new ToiletFan(player),
            CustomRoles.ToiletFan,
            () => RoleTypes.Engineer,
            CustomRoleTypes.Crewmate,
            (int)Options.offsetId.Hamo + 36100,
            SetupOptionItem,
            "to",
            "#5f5573",
            introSound: () => GetIntroSound(RoleTypes.Crewmate),
            assignInfo: new RoleAssignInfo(CustomRoles.ToiletFan, CustomRoleTypes.Crewmate)
            {
                // トイレファンをエアシップ限定にするオプションがONのときのみエアシップで初期配役可能にする
                IsInitiallyAssignableCallBack = () => (OptionOnlyAirship?.GetBool() ?? false) ? Main.NormalOptions.MapId is 4 : true
            }
        );
    public ToiletFan(PlayerControl player)
    : base(
        RoleInfo,
        player
    )
    {
        Cooldown = OptionCooldown.GetFloat();
        flug = 0;
    }
    public override void ApplyGameOptions(IGameOptions opt)
    {
        AURoleOptions.EngineerCooldown = Cooldown;
        AURoleOptions.EngineerInVentMaxTime = 1;
    }
    private static OptionItem OptionCooldown;
    private static OptionItem OptionOnlyAirship;
    enum OptionName
    {
        Cooldown,
        OnlyAirship
    }
    private static float Cooldown;
    int flug;
    private static void SetupOptionItem()
    {
        OptionCooldown = FloatOptionItem.Create(RoleInfo, OptionName.Cooldown, new(1f, 30f, 1f), 5f, false)
            .SetValueFormat(OptionFormat.Seconds);
        OptionOnlyAirship = BooleanOptionItem.Create(RoleInfo, OptionName.OnlyAirship, false, false);
    }
    public override bool OnEnterVent(PlayerPhysics physics, int ventId)
    {
        flug = Main.NormalOptions.MapId is 4 ? 1 : 2;
        // 79〜82 はエアシップのトイレの扉。ほかのマップには無く、送るとエラーになる
        if (flug != 1) return false;
        ShipStatus.Instance.RpcUpdateSystem(SystemTypes.Doors, 79);
        ShipStatus.Instance.RpcUpdateSystem(SystemTypes.Doors, 80);
        ShipStatus.Instance.RpcUpdateSystem(SystemTypes.Doors, 81);
        ShipStatus.Instance.RpcUpdateSystem(SystemTypes.Doors, 82);
        return false;
    }
    public override string GetAbilityButtonText() => GetString("ToiletFanAbility");
    public override void CheckWinner(GameOverReason reason)
    {
        switch (flug)
        {
            case 1:
                break;
            case 2:
                break;
            default: break;
        }
    }
}
