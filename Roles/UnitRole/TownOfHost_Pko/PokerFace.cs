using System.Collections.Generic;
using System.Linq;
using AmongUs.GameOptions;
using TownOfHostL.Roles.Core;
using UnityEngine;

namespace TownOfHostL.Roles.Neutral;

/// <summary>3 人 1 組。最後の 1 人になって生き残ると勝つ</summary>
public sealed class PokerFace : PortedRole
{
    public static readonly SimpleRoleInfo RoleInfo =
        SimpleRoleInfo.Create(
            typeof(PokerFace),
            player => new PokerFace(player),
            CustomRoles.PokerFace,
            () => OptionCanVent.GetBool() ? RoleTypes.Engineer : RoleTypes.Crewmate,
            CustomRoleTypes.Neutral,
            (int)Options.offsetId.Hamo + 994100,
            SetupOptionItem,
            "pf",
            "#72d16b",
            tab: TabGroup.UnitRoles,
            assignInfo: new RoleAssignInfo(CustomRoles.PokerFace, CustomRoleTypes.Neutral)
            {
                AssignCountRule = new(1, 1, 1),
                AssignUnitRoles = new[] { CustomRoles.PokerFace, CustomRoles.PokerFace, CustomRoles.PokerFace }
            }
        );
    public PokerFace(PlayerControl player) : base(RoleInfo, player, () => HasTask.False) { }

    static OptionItem OptionAdditionalWin;
    static OptionItem OptionCanVent;
    enum OptionName { PokerFaceAdditionalWin }

    private static void SetupOptionItem()
    {
        SoloWinOption.Create(RoleInfo, defo: 15);
        OptionAdditionalWin = BooleanOptionItem.Create(RoleInfo, OptionName.PokerFaceAdditionalWin, false, false);
        OptionCanVent = BooleanOptionItem.Create(RoleInfo, GeneralOption.CanVent, false, false);
        RoleAddAddons.Create(RoleInfo);
    }
    public override void ApplyGameOptions(IGameOptions opt)
    {
        AURoleOptions.EngineerCooldown = 0f;
        AURoleOptions.EngineerInVentMaxTime = 0f;
    }
    static IEnumerable<PlayerControl> Faces => Main.AllPlayerControls.Where(pc => pc.Is(CustomRoles.PokerFace));
    int AliveMates => Faces.Count(pc => pc.IsAlive() && pc.PlayerId != Player.PlayerId);

    public override bool KnowsRoleOf(PlayerControl seen, bool isMeeting) => seen.Is(CustomRoles.PokerFace);
    public override string GetMark(PlayerControl seer, PlayerControl seen = null, bool isForMeeting = false)
    {
        seen ??= seer;
        if (!Is(seer) || seen.PlayerId == seer.PlayerId || !seen.Is(CustomRoles.PokerFace)) return "";
        return seen.IsAlive() ? Utils.ColorString(RoleInfo.RoleColor, "♦") : "<color=#888888>×</color>";
    }
    public override void CheckWinner(GameOverReason reason)
    {
        // 3 人そろって始まり、ほかの 2 人が死んでいる時だけ
        if (!Player.IsAlive() || Faces.Count() < 3 || AliveMates > 0) return;
        if (OptionAdditionalWin.GetBool())
        {
            CustomWinnerHolder.WinnerIds.Add(Player.PlayerId);
            CustomWinnerHolder.AdditionalWinnerRoles.Add(CustomRoles.PokerFace);
        }
        else if (CustomWinnerHolder.ResetAndSetAndChWinner(CustomWinner.PokerFace, Player.PlayerId))
            CustomWinnerHolder.NeutralWinnerIds.Add(Player.PlayerId);
    }
    public override string GetProgressText(bool comms = false) => Utils.ColorString(RoleInfo.RoleColor, $"({AliveMates})");
    public override string GetLowerText(PlayerControl seer, PlayerControl seen = null, bool isForMeeting = false, bool isForHud = false)
    {
        seen ??= seer;
        if (!Is(seer) || !Is(seen) || !Player.IsAlive()) return "";
        int mates = AliveMates;
        var text = Utils.ColorString(RoleInfo.RoleColor, mates == 0 ? GetString("PokerFaceAlone") : string.Format(GetString("PokerFaceMates"), mates));
        return isForHud ? text : $"<size=60%>{text}</size>";
    }
}
