using System.Collections.Generic;
using System.Linq;
using AmongUs.GameOptions;

using TownOfHostL.Modules;
using TownOfHostL.Roles.Core;
using TownOfHostL.Roles.Core.Interfaces;

namespace TownOfHostL.Roles.Impostor;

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
        AdjustKillCooldown = true;
        ResetCooldown = false;

        if (!Player.IsAlive()) return;
        if (remainingUses <= 0) return;

        remainingUses--;
        var overrideSeconds = OptionOverrideKillCooldown.GetFloat();
        var applyToMadmate = OptionApplyToMadmate.GetBool();

        foreach (var pc in GetTargets(applyToMadmate))
        {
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
