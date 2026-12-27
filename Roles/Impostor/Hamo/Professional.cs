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
        // ===== 追加 =====
        // 特殊キル(ワンクリックボタン、通報不可)とは別に、普通のキルボタンを
        // 実装する。こちらは通常通り死体を通報できる。
        OptionNormalKillCooldown = FloatOptionItem.Create(RoleInfo, OptionName.ProfessionalNormalKillCooldown, new(0f, 180f, 0.5f), 30f, false)
            .SetValueFormat(OptionFormat.Seconds);
        OptionAutoReportSeconds = FloatOptionItem.Create(RoleInfo, OptionName.ProfessionalAutoReportSeconds, new(0.5f, 90f, 0.5f), 25f, false)
            .SetValueFormat(OptionFormat.Seconds);
    }

    public override void ApplyGameOptions(IGameOptions opt)
    {
        // ワンクリック特殊キルはファントム能力のクールダウンを使う。
        AURoleOptions.PhantomCooldown = OptionKillCooldown.GetFloat();
        // 通常キルはIKiller.CalculateKillCooldownだけに依存せず、各プレイヤーへ送る
        // 個別ゲーム設定にも明示して、ロビー設定値で上書きされないようにする。
        opt.SetFloat(FloatOptionNames.KillCooldown, OptionNormalKillCooldown.GetFloat());
    }

    private readonly HashSet<byte> specialTargets = new();

    public float CalculateKillCooldown() => OptionNormalKillCooldown.GetFloat();
    public bool CanUseSabotageButton() => true;
    public bool CanUseImpostorVentButton() => true;

    /// <summary>
    /// 普通のキルボタン: 通常通りキルする(死体は通報可能)。
    /// </summary>
    public void OnCheckMurderAsKiller(MurderInfo info)
    {
        // 通常キルの死体は必ず通報可能にする。ゲーム開始時の初期値や過去の特殊キルで
        // 通報禁止フラグが残っていても、通常キル対象についてはここで解除する。
        // ただし、特殊キルの相手(通報できない時間の途中)は解除しない
        if (info.AttemptTarget != null && ReportDeadBodyPatch.CannotReportByDeadBodyList != null && !specialTargets.Contains(info.AttemptTarget.PlayerId))
            ReportDeadBodyPatch.CannotReportByDeadBodyList.Remove(info.AttemptTarget.PlayerId);

        // DoKill はデフォルトのまま true とし、通常のキル処理を通す。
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
        // 特殊キルの死体は、設定の秒数がたつまで誰も通報できない。
        // 前はキルの 0.15 秒後に、相手がもう死んでいる時だけ通報禁止をかけ直していたので、
        // キルが少し遅れると通報禁止がかからず、すぐ通報できていた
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

            // 設定秒数後、被害者自身が死体を通報したことにする(証拠が残る)。
            var victim = Utils.GetPlayerById(victimId);
            var victimInfo = Utils.GetPlayerInfoById(victimId);
            if (victim != null && !victim.IsAlive() && victimInfo != null && GameStates.IsInTask)
                victim.ReportDeadBody(victimInfo);
        }, reportSeconds, "Professional.AutoReport", true);

        // 特殊キル後も通常キルボタン側は「通常キルのクールダウン」設定で同期する。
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
