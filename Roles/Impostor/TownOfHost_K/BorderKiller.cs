using System.Linq;
using AmongUs.GameOptions;

using TownOfHostL.Roles.Core;
using TownOfHostL.Roles.Core.Interfaces;

namespace TownOfHostL.Roles.Impostor;

public sealed class BorderKiller : PortedRole, IImpostor
{
    public static readonly SimpleRoleInfo RoleInfo =
        SimpleRoleInfo.Create(
            typeof(BorderKiller),
            player => new BorderKiller(player),
            CustomRoles.BorderKiller,
            () => RoleTypes.Impostor,
            CustomRoleTypes.Impostor,
            (int)Options.offsetId.Hamo + 2700,
            SetupOptionItem,
            "Br"
        );
    public BorderKiller(PlayerControl player)
    : base(
        RoleInfo,
        player
    )
    {
    }
    static OptionItem OptionKillCoolDown;
    static OptionItem OptionMissionKillcount;
    enum OptionName
    {
        BorderKillerMissionKillcount
    }

    private static void SetupOptionItem()
    {
        OptionKillCoolDown = FloatOptionItem.Create(RoleInfo, GeneralOption.KillCooldown, OptionBaseCoolTime, 30f, false)
                .SetValueFormat(OptionFormat.Seconds);
        OptionMissionKillcount = IntegerOptionItem.Create(RoleInfo, OptionName.BorderKillerMissionKillcount, new(1, 14, 1), 3, false).SetValueFormat(OptionFormat.Players);
    }
    public float CalculateKillCooldown() => OptionKillCoolDown.GetFloat();
    public override string GetProgressText(bool comms = false) => $"({MyState.GetKillCount(false)}/{OptionMissionKillcount.GetInt()})";

    public override void CheckWinner(GameOverReason reason)
    {
        bool IsJacw = Player.Is(CustomRoles.JackalWolf);
        //目標キルカウント ＞ 現在のキルカウント
        if (OptionMissionKillcount.GetInt() > MyState.GetKillCount(false) && Player.IsWinner(IsJacw ? CustomWinner.Jackal : CustomWinner.Impostor))
        {
            CustomWinnerHolder.CantWinPlayerIds.Add(Player.PlayerId);
            CustomWinnerHolder.WinnerIds.Remove(Player.PlayerId);
        }
        else if (OptionMissionKillcount.GetInt() <= MyState.GetKillCount(false))
        {
        }
    }
}
