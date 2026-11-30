using System.Collections.Generic;
using System.Linq;
using AmongUs.GameOptions;

using TownOfHostL.Modules;
using TownOfHostL.Roles.Core;
using TownOfHostL.Roles.Core.Interfaces;

namespace TownOfHostL.Roles.Impostor;

// ===== イビルコマンダー (Evil Commander) =====
// イントロ：仲間の背中を後押ししよう
// 陣営：インポスター / 置き換え：ファントム
//
// ワンクリックボタンを使用すると、全てのインポスター(設定次第でマッドメイト系も)の
// キルクールを一括で「上書き後のキルクール」秒に上書きする。
// キルクールが0秒のクイックキラーに対して使っても、その場で設定秒数へ上書きされる。
public sealed class EvilCommander : RoleBase, IImpostor, IUsePhantomButton
{
    // 役職の元: TownOfHost-hamo
    public static readonly SimpleRoleInfo RoleInfo =
        SimpleRoleInfo.Create(
            typeof(EvilCommander),
            player => new EvilCommander(player),
            CustomRoles.EvilCommander,
            () => RoleTypes.Phantom,
            CustomRoleTypes.Impostor,
            (int)Options.offsetId.Hamo + 84100,
            SetupOptionItem,
            "evc",
            "#FF0000",
            introSound: () => GetIntroSound(RoleTypes.Phantom)
        );

    public EvilCommander(PlayerControl player) : base(RoleInfo, player)
    {
        AbilityCooldown = OptionAbilityCooldown.GetFloat();
        remainingUses = OptionAbilityUseLimit.GetInt();
    }

    static OptionItem OptionAbilityCooldown;
    static OptionItem OptionAbilityUseLimit;
    static OptionItem OptionOverrideKillCooldown;
    static OptionItem OptionApplyToMadmate;

    static float AbilityCooldown;
    public override void ApplyGameOptions(IGameOptions opt) => AURoleOptions.PhantomCooldown = AbilityCooldown;
    int remainingUses;

    /// <summary>上書きしたキルクール (人ごと)。キルのたびに役職の既定へ計算し直す処理 (ResetKillCooldown) で上書きが消えないよう、ここに持つ</summary>
    static readonly Dictionary<byte, float> KillCooldownOverrides = new();
    [TownOfHostL.Attributes.GameModuleInitializer]
    public static void Init() => KillCooldownOverrides.Clear();
    public static bool TryGetKillCooldownOverride(byte playerId, out float seconds) => KillCooldownOverrides.TryGetValue(playerId, out seconds);

    enum OptionName
    {
        EvilCommanderAbilityCooldown,
        EvilCommanderAbilityUseLimit,
        EvilCommanderOverrideKillCooldown,
        EvilCommanderApplyToMadmate,
    }

    static void SetupOptionItem()
    {
        OptionAbilityCooldown = FloatOptionItem.Create(RoleInfo, OptionName.EvilCommanderAbilityCooldown,
            new(0.5f, 180f, 0.5f), 29.5f, false)
            .SetValueFormat(OptionFormat.Seconds);
        OptionAbilityUseLimit = IntegerOptionItem.Create(RoleInfo, OptionName.EvilCommanderAbilityUseLimit,
            new(1, 99, 1), 1, false)
            .SetValueFormat(OptionFormat.Times);
        OptionOverrideKillCooldown = FloatOptionItem.Create(RoleInfo, OptionName.EvilCommanderOverrideKillCooldown,
            new(0.5f, 180f, 0.5f), 15f, false)
            .SetValueFormat(OptionFormat.Seconds);
        OptionApplyToMadmate = BooleanOptionItem.Create(RoleInfo, OptionName.EvilCommanderApplyToMadmate, false, false);
    }

    public override void OnSpawn(bool initialState = false)
    {
        // 回数は試合の始めだけ入れる (会議明けにも呼ばれるので、毎回入れると回数が戻る)
        if (initialState) remainingUses = OptionAbilityUseLimit.GetInt();
        Player.RpcResetAbilityCooldown(sync: true);
    }

    public float CalculateKillCooldown() => Main.NormalOptions.KillCooldown;
    public bool CanUseSabotageButton() => true;
    public bool CanUseImpostorVentButton() => true;

    public override string GetAbilityButtonText() => Translator.GetString("EvilCommanderAbilityText");
    bool IUsePhantomButton.IsPhantomRole => true;
    bool IUsePhantomButton.IsresetAfterKill => false;
    bool IUsePhantomButton.UseOneclickButton => true;

    public void OnClick(ref bool AdjustKillCooldown, ref bool? ResetCooldown)
    {
        // 能力を使用しても、自分自身の進行中のキルクールは変化させない。
        AdjustKillCooldown = true;
        ResetCooldown = false;

        if (!Player.IsAlive()) return;
        if (remainingUses <= 0) return;

        remainingUses--;
        var overrideSeconds = OptionOverrideKillCooldown.GetFloat();
        var applyToMadmate = OptionApplyToMadmate.GetBool();

        foreach (var pc in GetTargets(applyToMadmate))
        {
            // player.SetKillCooldown(..., ForceProtect: true) は内部で RpcProtectedMurderPlayer
            // (キル処理相当のRPC)も呼んでしまうため、キルクールの値だけを
            // 変更したい今回の用途には使わない。
            // 代わりに Main.AllPlayerKillCooldown を直接書き換えて SyncSettings で同期する。
            // (キルクールが0秒のクイックキラーに対しても同じ経路でそのまま上書きできる)
            KillCooldownOverrides[pc.PlayerId] = overrideSeconds;
            Main.AllPlayerKillCooldown[pc.PlayerId] = overrideSeconds;
            pc.SyncSettings();
        }

        ResetCooldown = true;
        Utils.AddGameLog("EvilCommander",
            $"{Player.ColoredName()} が仲間のキルクールを{overrideSeconds:0.0}秒に上書きした" +
            (applyToMadmate ? "(マッドメイト系にも適用)" : ""));
        Utils.NotifyRoles(ForceLoop: true);
    }

    private static IEnumerable<PlayerControl> GetTargets(bool applyToMadmate)
    {
        foreach (var pc in Main.AllAlivePlayerControls)
        {
            if (pc == null || !pc.IsAlive()) continue;
            var isTarget = pc.Is(CustomRoleTypes.Impostor)
                || (applyToMadmate && pc.Is(CustomRoleTypes.Madmate));
            if (isTarget) yield return pc;
        }
    }
}
