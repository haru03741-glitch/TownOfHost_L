using AmongUs.GameOptions;

using TownOfHostL.Roles.Core;
using TownOfHostL.Roles.Core.Interfaces;

namespace TownOfHostL.Roles.Impostor;
public sealed class Mafia : RoleBase, IImpostor
{
    public static readonly SimpleRoleInfo RoleInfo =
        SimpleRoleInfo.Create(
            typeof(Mafia),
            player => new Mafia(player),
            CustomRoles.Mafia,
            () => RoleTypes.Impostor,
            CustomRoleTypes.Impostor,
            (int)Options.offsetId.ImpTOH + 700,
            SetUpOptionItem,
            "マフィア"
        );
    public override string GetRoleKey(bool infoLong)
        => infoLong ? null : (CanUseKillButton() ? "AfterMafia" : "BeforeMafia");
    public Mafia(PlayerControl player)
    : base(
        RoleInfo,
        player
    )
    {
        KillCooldown = OptionKillCooldown.GetFloat();
        CanKillImpostorCount = OptionCanKillImpostorCount.GetInt();
    }
    private static OptionItem OptionKillCooldown;
    private static OptionItem OptionCanKillImpostorCount;
    private static OptionItem OptionCanKillDay;
    enum OptionName
    {
        MafiaCanKillImpostorCount,
        MafiaCanKillDay
    }
    private static float KillCooldown;
    int CanKillImpostorCount;
    private static void SetUpOptionItem()
    {
        OptionKillCooldown = FloatOptionItem.Create(RoleInfo, GeneralOption.KillCooldown, new(2.5f, 180f, 2.5f), 30f, false)
            .SetValueFormat(OptionFormat.Seconds);
        OptionCanKillImpostorCount = IntegerOptionItem.Create(RoleInfo, OptionName.MafiaCanKillImpostorCount, new(1, 2, 1), 1, false)
            .SetValueFormat(OptionFormat.Players);
        OptionCanKillDay = IntegerOptionItem.Create(RoleInfo, OptionName.MafiaCanKillDay, new(0, 30, 1), 0, false)
            .SetZeroNotation(OptionZeroNotation.Off).SetValueFormat(OptionFormat.day);
    }

    public float CalculateKillCooldown() => KillCooldown;
    public bool CanUseKillButton()
    {
        if (PlayerState.AllPlayerStates == null) return false;
        // 決めた日数が過ぎたら、インポスターの数に関わらずキルできる
        if (OptionCanKillDay.GetInt() > 0 && MeetingStates.Day >= OptionCanKillDay.GetInt()) return true;
        //マフィアを除いた生きているインポスターの人数  Number of Living Impostors excluding mafia
        int livingImpostorsNum = 0;
        foreach (var pc in Main.AllAlivePlayerControls)
        {
            var role = pc.GetCustomRole();
            if (role != CustomRoles.Mafia && role.IsImpostor()) livingImpostorsNum++;
        }

        return livingImpostorsNum < CanKillImpostorCount;
    }
}