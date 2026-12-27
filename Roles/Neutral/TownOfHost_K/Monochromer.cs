using TownOfHostL.Core.Win;
using AmongUs.GameOptions;

using TownOfHostL.Roles.Core;

namespace TownOfHostL.Roles.Neutral;

public sealed class Monochromer : PortedRole
{
    public static readonly SimpleRoleInfo RoleInfo =
        SimpleRoleInfo.Create(
            typeof(Monochromer),
            player => new Monochromer(player),
            CustomRoles.Monochromer,
            () => RoleTypes.Crewmate,
            CustomRoleTypes.Neutral,
            (int)Options.offsetId.Hamo + 15100,
            SetupOptionItem,
            "Mc",
            "#808080",
            assignInfo: new RoleAssignInfo(CustomRoles.Monochromer, CustomRoleTypes.Neutral)
            {
                AssignCountRule = new(0, 15, 1)
            },
            winTakeOvers: [new(WinTakeOverStage.BaseTeamWin, 80, (ref GameOverReason reason, CustomWinner team) => team == CustomWinner.Crewmate && CheckWin(reason))]
        );
    public Monochromer(PlayerControl player)
    : base(
        RoleInfo,
        player
    )
    {
        CanseeKiller = OpCanseeKiller.GetBool();
        MarkColor = OpCanseeRoleColor.GetBool();
    }
    private static OptionItem Kurosiro;
    private static OptionItem HasImpostorVision;
    private static OptionItem OpCanseeKiller;
    private static OptionItem OpCanseeRoleColor;
    bool CanseeKiller;
    bool MarkColor;
    enum Option
    {
        MonochromerMonochro,
        MonochromerCanseeKiller,
        MonochromerMarkColor
    }
    private static void SetupOptionItem()
    {
        SoloWinOption.Create(RoleInfo, defo: 1);
        Kurosiro = BooleanOptionItem.Create(RoleInfo, Option.MonochromerMonochro, false, false);
        HasImpostorVision = BooleanOptionItem.Create(RoleInfo, GeneralOption.ImpostorVision, false, false);
        OpCanseeKiller = BooleanOptionItem.Create(RoleInfo, Option.MonochromerCanseeKiller, true, false);
        OpCanseeRoleColor = BooleanOptionItem.Create(RoleInfo, Option.MonochromerMarkColor, false, false, OpCanseeKiller);
    }
    public override bool NeedsSeenNames => true;
    public override void ApplyGameOptions(IGameOptions opt) => opt.SetVision(HasImpostorVision.GetBool());
    public override bool GetTemporaryName(ref string name, ref bool NoMarker, bool isForMeeting, PlayerControl seer, PlayerControl seen = null)
    {
        seen ??= seer;
        if (isForMeeting) return false;
        if (seer == seen) return false;
        if (!Is(seer)) return false;
        if (!Player.IsAlive()) return false;
        name = "<size=0></size>";
        NoMarker = false;
        return true;
    }
    public override string GetMark(PlayerControl seer, PlayerControl seen, bool isForMeeting = false)
    {
        //seenが省略の場合seer
        seen ??= seer;
        if (Options.firstturnmeeting && MeetingStates.FirstMeeting) return "";
        if (!CanseeKiller || GameStates.CalledMeeting) return "";
        if (seer.Is(CustomRoles.Monochromer) &&
        (seen.GetCustomRole().IsImpostor() || seen.IsNeutralKiller() || seen.Is(CustomRoles.WolfBoy) || seen.Is(CustomRoles.Sheriff) || seen.Is(CustomRoles.GrimReaper)))
        {
            var rolecolor = seen.GetRoleColor();
            if (seen.Is(CustomRoles.WolfBoy))
            {
                rolecolor = Utils.GetRoleColor(CustomRoles.Impostor);
            }
            return Utils.ColorString(MarkColor ? rolecolor : Palette.DisabledGrey, "★");
        }
        else return "";
    }
    public override void ChangeColor()
    {
        if (!Player.IsAlive()) return;
        foreach (var pc in Main.AllAlivePlayerControls)
        {
            if (pc == Player) continue;
            if (pc == null) continue;
            if (pc.Is(CustomRoles.UltraStar)) continue;
            var id = Camouflage.PlayerSkins[pc.PlayerId].ColorId;
            if (Kurosiro.GetBool())
            {
                if (id is 0 or 1 or 2 or 6 or 8 or 9 or 12 or 15 or 16)
                {
                    pc.ShowColorTo(Player, 6);
                    pc.HideCosmeticsFrom(Player);
                }
                else
                {
                    pc.ShowColorTo(Player, 7);
                    pc.HideCosmeticsFrom(Player);
                }
            }
            else
            {
                pc.ShowColorTo(Player, 6);
                pc.HideCosmeticsFrom(Player);
            }
        }
        Utils.NotifyRoles(SpecifySeer: Player);
    }
    public static bool CheckWin(GameOverReason reason)
    {
        foreach (var pc in Main.AllAlivePlayerControls)
        {
            if (pc.Is(CustomRoles.Monochromer))
            {
                if (pc.IsAlive())
                {
                    return Win(pc, reason);
                }
            }
        }
        return false;
    }
    private static bool Win(PlayerControl pc, GameOverReason reason)
    {
        if (reason == GameOverReason.CrewmatesByTask)
        {
            CustomWinnerHolder.WinnerIds.Add(pc.PlayerId);
            CustomWinnerHolder.AdditionalWinnerRoles.Add(CustomRoles.Monochromer);
            return false;
        }
        if (CustomWinnerHolder.ResetAndSetAndChWinner(CustomWinner.Monochromer, pc.PlayerId, true))
        {
            CustomWinnerHolder.NeutralWinnerIds.Add(pc.PlayerId);
        }
        return true;
    }

    public override void OnAddedMidGame() => ChangeColor();
}
