using AmongUs.GameOptions;

using TownOfHostL.Roles.Core;
using TownOfHostL.Roles.Core.Interfaces;
using TownOfHostL.Modules;

namespace TownOfHostL.Roles.Impostor;

// ===== インフェクト (Infect) =====
// 判定：ファントム / 陣営：インポスター / カウント：インポスター
// イントロ：君は既に感染している
//
// 自身の死体を通報したプレイヤーの役職をインフェクデッドに変化させる。
// この役職の死体を通報したプレイヤーは、設定ターン数が経つとターン開始時に
// インフェクデッドへ役職が上書きされる(通報したプレイヤー自身はそのことに気づかない)。
// 変化する前に死亡した場合は役職の変化はない。
// ワンクリックの「自殺」ボタンを持ち、自殺時の死体通報でも感染は発動する。
public sealed class Infect : PortedRole, IKiller
{
    public static readonly SimpleRoleInfo RoleInfo =
        SimpleRoleInfo.Create(
            typeof(Infect),
            player => new Infect(player),
            CustomRoles.Infect,
            () => RoleTypes.Phantom,
            CustomRoleTypes.Impostor,
            (int)Options.offsetId.Hamo + 96690,
            SetupOptionItem,
            "Inf",
            "#8B0000",
            isDesyncImpostor: true
        );

    public Infect(PlayerControl player) : base(RoleInfo, player)
    {
        killCooldown = OptionKillCooldown.GetFloat();
        phantomCooldown = OptionPhantomCooldown.GetFloat();
        turnsToTransform = OptionTurnsToTransform.GetInt();
        includeImpostor = OptionIncludeImpostor.GetBool();

        // ゲーム開始時、前回のゲームの感染記録が残らないようにする。
        InfectedTracker.Reset();
    }

    static OptionItem OptionKillCooldown;
    static OptionItem OptionPhantomCooldown;
    static OptionItem OptionTurnsToTransform;
    static OptionItem OptionIncludeImpostor;

    enum OptionName
    {
        InfectTurnsToTransform,
        InfectIncludeImpostor,
    }

    private readonly float killCooldown;
    private readonly float phantomCooldown;
    private readonly int turnsToTransform;
    private readonly bool includeImpostor;

    static void SetupOptionItem()
    {
        OptionKillCooldown = FloatOptionItem.Create(RoleInfo, GeneralOption.KillCooldown,
            new(0f, 180f, 1f), 35f, false)
            .SetValueFormat(OptionFormat.Seconds);
        OptionPhantomCooldown = FloatOptionItem.Create(RoleInfo, GeneralOption.Cooldown,
            new(0f, 255f, 1f), 40f, false)
            .SetValueFormat(OptionFormat.Seconds);
        OptionTurnsToTransform = IntegerOptionItem.Create(RoleInfo, OptionName.InfectTurnsToTransform,
            new(0, 99, 1), 1, false)
            .SetValueFormat(OptionFormat.Times);
        OptionIncludeImpostor = BooleanOptionItem.Create(RoleInfo, OptionName.InfectIncludeImpostor, true, false);
    }

    public override void ApplyGameOptions(IGameOptions opt)
    {
        AURoleOptions.PhantomCooldown = phantomCooldown;
    }

    public bool CanUseKillButton() => true;

    // 【重要・バグ修正】インフェクトは isDesyncImpostor(Phantomベース)のため、
    // 通常のファントム系ロジックを流用した結果、本来同じインポスター陣営を
    // キルできないはずなのに、インポスターも普通にキルできてしまっていた。
    // 明示的にインポスター陣営はキル対象から除外する。
    public void OnCheckMurderAsKiller(MurderInfo info)
    {
        if (info.AttemptTarget != null && info.AttemptTarget.GetCustomRole().GetCustomRoleTypes() == CustomRoleTypes.Impostor)
        {
            info.CanKill = false;
        }
    }
    public float CalculateKillCooldown() => killCooldown;
    // インポスター陣営の通常役職として、サボタージュボタンは通常通り使用できる。
    public bool CanUseSabotageButton() => true;

    /// <summary>能力ボタンは消えるのではなく自殺に使う</summary>
    public override bool OnCheckVanish(ref float killCooldown, ref bool canResetAbilityCooldown)
    {
        SuicideByButton();
        return false;
    }
    private void SuicideByButton()
    {
        if (!AmongUsClient.Instance.AmHost || !Player.IsAlive()) return;
        MyState.DeathReason = CustomDeathReason.Suicide;
        Player.SetRealKiller(Player);
        Kill.Suicide(Player);

        Utils.AddGameLog("Infect",
            string.Format(GetString("Infect.LogSuicide"), Player.ColoredName()));
    }

    public override void OnReportDeadBody(PlayerControl reporter, NetworkedPlayerInfo target)
    {
        if (target?.Object == null || !Is(target.Object)) return;
        if (reporter == null || reporter.PlayerId == Player.PlayerId) return;
        if (!includeImpostor && reporter.GetCustomRole().IsImpostor()) return;

        InfectedTracker.Infect(reporter.PlayerId, turnsToTransform);

        Utils.AddGameLog("Infect",
            string.Format(GetString("Infect.LogInfected"), reporter.ColoredName(), Player.ColoredName()));
    }

}
