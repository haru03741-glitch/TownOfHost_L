using AmongUs.GameOptions;

using TownOfHostL.Roles.Core;
using TownOfHostL.Roles.Core.Interfaces;

namespace TownOfHostL.Roles.Impostor;

public sealed class Notifier : PortedRole, IImpostor
{
    public static readonly SimpleRoleInfo RoleInfo =
        SimpleRoleInfo.Create(
            typeof(Notifier),
            player => new Notifier(player),
            CustomRoles.Notifier,
            () => RoleTypes.Impostor,
            CustomRoleTypes.Impostor,
            (int)Options.offsetId.Hamo + 5900,
            SetupOptionItems,
            "nt"
        );
    public Notifier(PlayerControl player)
    : base(
        RoleInfo,
        player
    )
    {
        KillCooldown = OptionKillCooldown.GetFloat();
        NotifierProbability = OptionNotifierProbability.GetInt();
    }
    private static OptionItem OptionKillCooldown;
    private static OptionItem OptionNotifierProbability;
    enum OptionName
    {
        NotifierProbability,
    }
    private static int NotifierProbability;
    private static float KillCooldown;
    private static void SetupOptionItems()
    {
        OptionKillCooldown = FloatOptionItem.Create(RoleInfo, GeneralOption.KillCooldown, new(0f, 180f, 0.5f), 25f, false)
                .SetValueFormat(OptionFormat.Seconds);
        OptionNotifierProbability = FloatOptionItem.Create(RoleInfo, OptionName.NotifierProbability, new(0, 100, 5), 50, false)
            .SetValueFormat(OptionFormat.Percent);
    }
    public float CalculateKillCooldown() => KillCooldown;
    public void OnMurderPlayerAsKiller(MurderInfo info)
    {
        if (!info.IsSuicide)
        {
            (var killer, var target) = info.AttemptTuple;
            int chance = IRandom.Instance.Next(1, 101);
            if (chance <= NotifierProbability)
            {
                Logger.Info($"{killer?.Data?.PlainName()}: フラ全体通知", "Notifier");
                Utils.AllPlayerKillFlash();
            }
            else
            {
                Logger.Info($"{killer?.Data?.PlainName()}: フラ通知は無し", "Notifier");
            }
        }
    }
}
