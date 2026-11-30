using AmongUs.GameOptions;

using TownOfHostL.Roles.Core;
using TownOfHostL.Roles.Core.Interfaces;
using static TownOfHostL.Translator;

namespace TownOfHostL.Roles.Madmate;

/// <summary>
/// マッドチェンジャー。キルボタンで 1 人を選び、シェイプシフトで選んだ相手と変身先の相手の位置を入れ替える。
/// 選んだ相手がいない・死んでいる・変身先と同じ時は、自分と変身先を入れ替える。自分を変身先にするとアニメーションだけ。
/// </summary>
public sealed class MadChanger : RoleBase, IKiller, IKillFlashSeeable, IDeathReasonSeeable
{
    // 役職の元: TownOfHost_K (TownOfHost-hamo 経由)
    public static readonly SimpleRoleInfo RoleInfo =
        SimpleRoleInfo.Create(
            typeof(MadChanger),
            player => new MadChanger(player),
            CustomRoles.MadChanger,
            () => RoleTypes.Shapeshifter,
            CustomRoleTypes.Madmate,
            (int)Options.offsetId.Hamo + 20300,
            SetupOptionItem,
            "Mc",
            isDesyncImpostor: true,
            introSound: () => GetIntroSound(RoleTypes.Crewmate)
        );
    public MadChanger(PlayerControl player)
    : base(
        RoleInfo,
        player
    )
    {
        KillTarget = null;
    }
    static OptionItem CanUseVent;
    static OptionItem PlayAnimation;
    static OptionItem KillCoolDown;
    static OptionItem AbilityCoolDown;
    enum OptionName
    {
        MadChangerKillTargetCooldown
    }
    PlayerControl KillTarget;
    public bool? CheckKillFlash(MurderInfo info) => Options.MadmateCanSeeKillFlash.GetBool();
    public bool CheckSeeDeathReason(PlayerControl seen) => Options.MadmateCanSeeDeathReason.GetBool();
    public override CustomRoles TellResults(PlayerControl player) => Options.MadTellOpt();
    private static void SetupOptionItem()
    {
        CanUseVent = BooleanOptionItem.Create(RoleInfo, GeneralOption.CanVent, true, false);
        PlayAnimation = BooleanOptionItem.Create(RoleInfo, GeneralOption.PlayShapeAnimate, true, false);
        KillCoolDown = FloatOptionItem.Create(RoleInfo, OptionName.MadChangerKillTargetCooldown, new(0f, 180f, 0.5f), 10f, false).SetValueFormat(OptionFormat.Seconds);
        AbilityCoolDown = FloatOptionItem.Create(RoleInfo, GeneralOption.Cooldown, new(0f, 180f, 0.5f), 15f, false).SetValueFormat(OptionFormat.Seconds);
    }
    // キルボタンは入れ替える相手を選ぶだけ (キルの判定へ進めず、相手の守りも使わせない)
    public bool OnCheckMurderBeforeGuards(MurderInfo info)
    {
        var (killer, target) = info.AttemptTuple;
        if (!Is(killer)) return true;
        KillTarget = target;
        Player.SetKillCooldown();
        Player.RpcResetAbilityCooldown();
        Utils.NotifyRoles(SpecifySeer: Player);
        return false;
    }

    public override bool OnCheckShapeshift(PlayerControl target, ref bool animate)
    {
        if (Player.shapeshifting) return false;
        if (Is(target))
        {
            animate = false;
            return PlayAnimation.GetBool();
        }
        // 死亡・未選択・変身先と同じなら自分が入れ替わる
        var pc = KillTarget;
        if (pc == null || !pc.IsAlive() || pc == target) pc = Player;
        if (!target.IsAlive()) target = Player;

        KillTarget = null;
        Player.SetKillCooldown();
        if (!PlayAnimation.GetBool()) Player.RpcResetAbilityCooldown();

        // ベント・梯子・浮く床の上の人は動かせない
        if (target.inVent || target.MyPhysics.Animations.IsPlayingEnterVentAnimation() || pc.inVent || pc.MyPhysics.Animations.IsPlayingEnterVentAnimation()
            || target.MyPhysics.Animations.IsPlayingAnyLadderAnimation() || pc.MyPhysics.Animations.IsPlayingAnyLadderAnimation()
            || target.inMovingPlat || pc.inMovingPlat)
            return PlayAnimation.GetBool();

        var ptf = pc.GetTruePosition();
        var ttf = target.GetTruePosition();
        // 入れ替えは 2 本で 1 組。片方だけ予算で落ちると 2 人が重なる
        if (pc != target && TownOfHostL.Modules.Net.SnapToBudget.CanSend())
        {
            pc.RpcSnapTo(ttf, force: true);
            target.RpcSnapTo(ptf, force: true);
        }
        Utils.NotifyRoles(SpecifySeer: Player);

        animate = PlayAnimation.GetBool();
        return PlayAnimation.GetBool();
    }
    public bool CanUseImpostorVentButton() => CanUseVent.GetBool();
    public bool CanUseSabotageButton() => false;
    public float CalculateKillCooldown() => KillCoolDown.GetFloat();
    public override void ApplyGameOptions(IGameOptions opt)
    {
        AURoleOptions.ShapeshifterCooldown = AbilityCoolDown.GetFloat();
        AURoleOptions.ShapeshifterDuration = 1f;
    }
    public bool OverrideKillButtonText(out string text)
    {
        text = GetString("MadChanger_Targetset");
        return true;
    }
    public override string GetAbilityButtonText() => GetString("MadChanger_Change");
    public override string GetSuffix(PlayerControl seer, PlayerControl seen = null, bool isForMeeting = false)
    {
        seen ??= seer;
        if (isForMeeting || seer != Player || seen != Player || KillTarget == null) return "";
        return Utils.ColorString(RoleInfo.RoleColor, $"→{KillTarget.GetRealName()}");
    }
}
