using AmongUs.GameOptions;

using TownOfHostL.Roles.Core;

namespace TownOfHostL.Roles.Madmate;

// From: TownOfHost_hamo
public sealed class BlackMadMate : PortedRole
{
    public static readonly SimpleRoleInfo RoleInfo =
        SimpleRoleInfo.Create(
            typeof(BlackMadMate),
            player => new BlackMadMate(player),
            CustomRoles.BlackMadMate,
            () => Impostor.BlackVisioner.OptionMadmateCanUseVent != null && Impostor.BlackVisioner.OptionMadmateCanUseVent.GetBool()
                ? RoleTypes.Engineer
                : RoleTypes.Crewmate,
            CustomRoleTypes.Madmate,
            (int)Options.offsetId.Hamo + 23000,
            SetupOptionItem,
            "bm",
            "#ff1919",
            introSound: () => GetIntroSound(RoleTypes.Impostor)
        );

    public BlackMadMate(PlayerControl player)
    : base(
        RoleInfo,
        player
    )
    { }

    private static void SetupOptionItem()
    {
        if (Options.CustomRoleSpawnChances != null && Options.CustomRoleSpawnChances.TryGetValue(CustomRoles.BlackMadMate, out var spawn))
        {
            spawn.SetValue(0, true, false);
            spawn.SetHidden(true);
        }
        if (Options.CustomRoleCounts != null && Options.CustomRoleCounts.TryGetValue(CustomRoles.BlackMadMate, out var count))
        {
            count.SetValue(0, true, false);
            count.SetHidden(true);
        }
    }

    public override void ApplyGameOptions(IGameOptions opt) { }

    public override void OnAddedMidGame()
    {
        if (!AmongUsClient.Instance.AmHost) return;

        var visioner = Impostor.BlackVisioner.VisionerPlayer?.GetRoleClass() as Impostor.BlackVisioner;
        visioner?.RegisterPartner(Player.PlayerId);

        ChangeColor();
    }

    public override void ChangeColor()
    {
        if (!Player.IsAlive()) return;
        var visionerPlayer = Impostor.BlackVisioner.VisionerPlayer;

        var looks = new System.Collections.Generic.List<(PlayerControl, byte)>();
        foreach (var pc in Main.AllPlayerControls)
        {
            if (pc == null || pc == Player) continue;
            if (visionerPlayer != null && pc.PlayerId == visionerPlayer.PlayerId) continue;

            looks.Add((pc, 15));
        }
        PortedHelpers.ShowPlainTo(Player, looks);
    }
}
