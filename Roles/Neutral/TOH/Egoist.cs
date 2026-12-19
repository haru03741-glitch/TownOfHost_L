using System.Collections.Generic;
using System.Linq;
using AmongUs.GameOptions;

using TownOfHostL.Core.Win;
using TownOfHostL.Roles.Core;
using TownOfHostL.Roles.Core.Interfaces;

namespace TownOfHostL.Roles.Neutral;
public sealed class Egoist : RoleBase, ISidekickable, IKiller, ISchrodingerCatOwner
{
    public override bool SeesNamesInMushroomMixup => true;
    public static readonly SimpleRoleInfo RoleInfo =
        SimpleRoleInfo.Create(
            typeof(Egoist),
            player => new Egoist(player),
            CustomRoles.Egoist,
            () => RoleTypes.Shapeshifter,
            CustomRoleTypes.Neutral,
            (int)Options.offsetId.NeuTOH + 500,
            SetupOptionItem,
            "エゴイスト",
            "#5600ff",
            canMakeMadmate: () => OptionCanCreateMadmate.GetBool(),
            countType: CountTypes.Impostor,
            assignInfo: new RoleAssignInfo(CustomRoles.Egoist, CustomRoleTypes.Neutral)
            {
                AssignRoleType = CustomRoleTypes.Impostor,
                IsInitiallyAssignableCallBack =
                    // ロビー (開始前の人数の検査) では試合の設定の控えがまだ無いので、部屋の設定から読む
                    () => (TownOfHostL.Roles.RoleAssignManager.ImpostorCountOverride
                        ?? (GameStates.IsLobby || Main.RealOptionsData == null ? Main.NormalOptions.NumImpostors : Main.RealOptionsData.GetInt(Int32OptionNames.NumImpostors))) > 1,
                AssignCountRule = new(1, 1, 1)
            },
            flags: RoleFlags.NeutralKiller | RoleFlags.CountedAsKiller | RoleFlags.ImpostorTeammate,
            introTeam: CustomRoles.Egoist,
            // インポスターの勝ちのうち、インポスターが全滅していてエゴイスト (かエゴイストの猫) が生きている時は、エゴイストの勝ちにする
            winTakeOvers: [new(WinTakeOverStage.BaseTeamWin, 100, (ref GameOverReason _, CustomWinner team) => team == CustomWinner.Impostor && CheckWin())]
        );
    public Egoist(PlayerControl player)
    : base(
        RoleInfo,
        player
    )
    {
        KillCooldown = OptionKillCooldown.GetFloat();
        CanCreateMadmate = OptionCanCreateMadmate.GetBool();
    }

    static OptionItem OptionKillCooldown;
    static OptionItem OptionCanCreateMadmate;

    private static float KillCooldown;
    public static bool CanCreateMadmate;
    private static PlayerControl egoist;

    public SchrodingerCat.TeamType SchrodingerCatChangeTo => SchrodingerCat.TeamType.Egoist;

    private static void SetupOptionItem()
    {
        OptionKillCooldown = FloatOptionItem.Create(RoleInfo, GeneralOption.KillCooldown, new(2.5f, 180f, 2.5f), 20f, false)
            .SetValueFormat(OptionFormat.Seconds);
        OptionCanCreateMadmate = BooleanOptionItem.Create(RoleInfo, GeneralOption.CanCreateMadmate, false, false);
        OptionShowsName = BooleanOptionItem.Create(RoleInfo, OptionName.EgoistNameColor, true, false);
        RoleAddAddons.Create(RoleInfo);
    }
    private static OptionItem OptionShowsName;
    enum OptionName { EgoistNameColor }
    public override void Add()
    {
        foreach (var impostor in Main.AllPlayerControls.Where(pc => pc.Is(CustomRoleTypes.Impostor)))
        {
            Holdings.NameColor(impostor.PlayerId, Player.PlayerId, OptionShowsName.GetBool() ? "" : "#ff1919");
        }
        egoist = Player;
    }
    public override void OnDestroy()
    {
        egoist = null;
    }
    public float CalculateKillCooldown() => KillCooldown;
    public bool CanUseSabotageButton() => true;
    private static bool CheckWin()
    {
        if (Main.AllAlivePlayerControls.All(p => !p.GetCustomRole().IsImpostor()) &&
            (egoist.IsAlive() ||
             Main.AllAlivePlayerControls.Any(p => p.GetRoleClass() is SchrodingerCatKiller cat &&
                                             cat.Team == SchrodingerCat.TeamType.Egoist))) //インポスター全滅でエゴイストが生存
        {
            Win();
            return true;
        }

        return false;
    }
    private static void Win()
    {
        CustomWinnerHolder.ResetAndSetWinner(CustomWinner.Egoist);
        CustomWinnerHolder.WinPriority = System.Math.Max(0, TownOfHostL.WinPriority.Of(CustomWinner.Egoist));
        CustomWinnerHolder.WinnerRoles.Add(CustomRoles.Egoist);
    }
    public bool CanMakeSidekick() => CanCreateMadmate;
    public void ApplySchrodingerCatOptions(IGameOptions option)
    {
        option.SetVision(true);
    }
}