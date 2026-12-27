using System.Collections.Generic;
using AmongUs.GameOptions;

using TownOfHostL.Roles.Core;
using TownOfHostL.Roles.Core.Interfaces;

namespace TownOfHostL.Roles.Impostor;

public sealed class Professional : PortedRole, IImpostor, IKiller, IUsePhantomButton
{
    public static readonly SimpleRoleInfo RoleInfo =
        SimpleRoleInfo.Create(
            typeof(Professional),
            player => new Professional(player),
            CustomRoles.Professional,
            () => RoleTypes.Phantom,
            CustomRoleTypes.Impostor,
            (int)Options.offsetId.Hamo + 77251,
            SetupOptionItem,
            "pf",
            "#FF1919"
        );

    public Professional(PlayerControl player)
    : base(RoleInfo, player)
    {
    }

    private static OptionItem OptionKillCooldown;
    private static OptionItem OptionNormalKillCooldown;
    private static OptionItem OptionAutoReportSeconds;

    private enum OptionName
    {
        ProfessionalNormalKillCooldown,
        ProfessionalAutoReportSeconds
    }

    private static void SetupOptionItem()
    {
        OptionKillCooldown = FloatOptionItem.Create(RoleInfo, GeneralOption.KillCooldown, new(0f, 180f, 0.5f), 30f, false)
            .SetValueFormat(OptionFormat.Seconds);
        OptionNormalKillCooldown = FloatOptionItem.Create(RoleInfo, OptionName.ProfessionalNormalKillCooldown, new(0f, 180f, 0.5f), 30f, false)
            .SetValueFormat(OptionFormat.Seconds);
        OptionAutoReportSeconds = FloatOptionItem.Create(RoleInfo, OptionName.ProfessionalAutoReportSeconds, new(0.5f, 90f, 0.5f), 25f, false)
            .SetValueFormat(OptionFormat.Seconds);
    }

    public override void ApplyGameOptions(IGameOptions opt)
    {
        AURoleOptions.PhantomCooldown = OptionKillCooldown.GetFloat();
        opt.SetFloat(FloatOptionNames.KillCooldown, OptionNormalKillCooldown.GetFloat());
    }

    private readonly HashSet<byte> specialTargets = new();

    public float CalculateKillCooldown() => OptionNormalKillCooldown.GetFloat();
    public bool CanUseSabotageButton() => true;
    public bool CanUseImpostorVentButton() => true;

    public void OnCheckMurderAsKiller(MurderInfo info)
    {
        if (info.AttemptTarget != null && ReportDeadBodyPatch.CannotReportByDeadBodyList != null && !specialTargets.Contains(info.AttemptTarget.PlayerId))
            ReportDeadBodyPatch.CannotReportByDeadBodyList.Remove(info.AttemptTarget.PlayerId);

    }

    void IUsePhantomButton.OnClick(ref bool AdjustKillCooldown, ref bool? ResetCooldown)
    {
        AdjustKillCooldown = true;
        ResetCooldown = false;

        if (!Player.IsAlive()) return;

        var target = Player.GetKillTarget(true);
        if (target == null) return;

        AdjustKillCooldown = false;
        ResetCooldown = true;

        var victimId = target.PlayerId;
        specialTargets.Add(victimId);
        if (ReportDeadBodyPatch.CannotReportByDeadBodyList != null)
            ReportDeadBodyPatch.CannotReportByDeadBodyList.Add(victimId);

        if (!CustomRoleManager.OnCheckMurder(Player, target, target, target, true, false, 1, CustomDeathReason.Kill))
        {
            specialTargets.Remove(victimId);
            if (ReportDeadBodyPatch.CannotReportByDeadBodyList != null)
                ReportDeadBodyPatch.CannotReportByDeadBodyList.Remove(victimId);
            ResetCooldown = false;
            return;
        }
        if (ReportDeadBodyPatch.CannotReportByDeadBodyList != null)
            ReportDeadBodyPatch.CannotReportByDeadBodyList.Add(victimId);

        var reportSeconds = OptionAutoReportSeconds.GetFloat();
        _ = new LateTask(() =>
        {
            specialTargets.Remove(victimId);
            if (ReportDeadBodyPatch.CannotReportByDeadBodyList != null && ReportDeadBodyPatch.CannotReportByDeadBodyList.Contains(victimId))
                ReportDeadBodyPatch.CannotReportByDeadBodyList.Remove(victimId);

            var victim = Utils.GetPlayerById(victimId);
            var victimInfo = Utils.GetPlayerInfoById(victimId);
            if (victim != null && !victim.IsAlive() && victimInfo != null && GameStates.IsInTask)
                victim.ReportDeadBody(victimInfo);
        }, reportSeconds, "Professional.AutoReport", true);

        Player.SetKillCooldown(OptionNormalKillCooldown.GetFloat(), delay: true);
    }

    bool IUsePhantomButton.IsPhantomRole => Player.IsAlive();
    bool IUsePhantomButton.IsresetAfterKill => false;

    public override string GetAbilityButtonText() => GetString("ProfessionalAbilityText");
    public override string GetLowerText(PlayerControl seer, PlayerControl seen = null, bool isForMeeting = false, bool isForHud = false)
    {
        seen ??= seer;
        if (seen.PlayerId != seer.PlayerId || isForMeeting || !Player.IsAlive()) return "";

        if (isForHud) return GetString("ProfessionalLowerText");
        return $"<size=50%>{GetString("ProfessionalLowerText")}</size>";
    }
}
