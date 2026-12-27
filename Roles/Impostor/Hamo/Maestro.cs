using AmongUs.GameOptions;

using TownOfHostL.Roles.Core;
using TownOfHostL.Roles.Core.Interfaces;
using static TownOfHostL.Translator;

namespace TownOfHostL.Roles.Impostor;

public sealed class Maestro : RoleBase, IImpostor
{
    // 役職の元: TownOfHost-hamo
    public static readonly SimpleRoleInfo RoleInfo =
        SimpleRoleInfo.Create(
            typeof(Maestro),
            player => new Maestro(player),
            CustomRoles.Maestro,
            () => RoleTypes.Impostor,
            CustomRoleTypes.Impostor,
            (int)Options.offsetId.Hamo + 96400,
            SetupOptionItem,
            "Mae",
            "#FF1919"
        );

    public Maestro(PlayerControl player) : base(RoleInfo, player)
    {
        baseKillCooldown = OptionKillCooldown.GetFloat();
        reductionPerSelfReport = OptionReductionPerSelfReport.GetFloat();
        minKillCooldown = OptionMinKillCooldown.GetFloat();

        currentKillCooldown = baseKillCooldown;
    }

    static OptionItem OptionKillCooldown;
    static OptionItem OptionReductionPerSelfReport;
    static OptionItem OptionMinKillCooldown;

    enum OptionName
    {
        MaestroKillCooldown,
        MaestroReductionPerSelfReport,
        MaestroMinKillCooldown,
    }

    private readonly float baseKillCooldown;
    private readonly float reductionPerSelfReport;
    private readonly float minKillCooldown;

    private float currentKillCooldown;

    static void SetupOptionItem()
    {
        OptionKillCooldown = FloatOptionItem.Create(RoleInfo, OptionName.MaestroKillCooldown,
            new(0.5f, 180f, 0.5f), 30f, false)
            .SetValueFormat(OptionFormat.Seconds);
        OptionReductionPerSelfReport = FloatOptionItem.Create(RoleInfo, OptionName.MaestroReductionPerSelfReport,
            new(0.5f, 180f, 0.5f), 5f, false)
            .SetValueFormat(OptionFormat.Seconds);
        OptionMinKillCooldown = FloatOptionItem.Create(RoleInfo, OptionName.MaestroMinKillCooldown,
            new(0.5f, 180f, 0.5f), 15f, false)
            .SetValueFormat(OptionFormat.Seconds);
    }

    public override void OnReportDeadBody(PlayerControl reporter, NetworkedPlayerInfo target)
    {
        if (!Is(reporter) || target is null) return;

        var realKiller = target.Object?.GetRealKiller();
        if (realKiller == null || realKiller.PlayerId != Player.PlayerId) return;

        if (currentKillCooldown <= minKillCooldown) return;

        currentKillCooldown = System.Math.Max(minKillCooldown, currentKillCooldown - reductionPerSelfReport);
        Player.SetKillCooldown(currentKillCooldown, ForceProtect: true);

        Utils.SendMessage(string.Format(GetString("Maestro.CooldownReduced"), currentKillCooldown), Player.PlayerId);

        Utils.AddGameLog("Maestro",
            string.Format(GetString("MaestroCooldownReducedLog"), Player.ColoredName(), currentKillCooldown));
    }

    public float CalculateKillCooldown() => currentKillCooldown;

    public override void ApplyGameOptions(IGameOptions opt)
    {
        AURoleOptions.KillCooldown = currentKillCooldown;
    }

    public override string GetLowerText(PlayerControl seer, PlayerControl seen = null, bool isForMeeting = false, bool isForHud = false)
    {
        seen ??= seer;
        if (isForMeeting || !Is(seer) || seer.PlayerId != seen.PlayerId || !Player.IsAlive()) return "";

        var prefix = isForHud ? "" : "<size=60%>";
        var c = RoleInfo.RoleColorCode;
        return $"{prefix}<color={c}>{string.Format(GetString("MaestroLowerCooldown"), currentKillCooldown)}</color>";
    }

}
