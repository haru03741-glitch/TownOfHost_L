using AmongUs.GameOptions;
using UnityEngine;
using TownOfHostL.Modules;
using TownOfHostL.Roles.Core;
using TownOfHostL.Roles.Core.Interfaces;
using static TownOfHostL.Translator;

namespace TownOfHostL.Roles.Impostor;

public sealed class Kamikakushi : RoleBase, IImpostor
{
    public static readonly SimpleRoleInfo RoleInfo =
        SimpleRoleInfo.Create(
            typeof(Kamikakushi),
            player => new Kamikakushi(player),
            CustomRoles.Kamikakushi,
            () => RoleTypes.Shapeshifter,
            CustomRoleTypes.Impostor,
            (int)Options.offsetId.ImpL + 200,
            SetupOptionItem,
            "kmk"
        );

    public Kamikakushi(PlayerControl player)
    : base(RoleInfo, player)
    {
        cooldown = OptionCooldown.GetFloat();
        duration = OptionDuration.GetFloat();
    }

    private static OptionItem OptionCooldown;
    private static OptionItem OptionDuration;
    private static float cooldown;
    private static float duration;

    private enum OptionName
    {
        KamikakushiDuration,
    }

    private float failNoticeUntil;

    private static void SetupOptionItem()
    {
        OptionCooldown = FloatOptionItem.Create(RoleInfo, GeneralOption.Cooldown, new(5f, 180f, 2.5f), 30f, false)
            .SetValueFormat(OptionFormat.Seconds);
        OptionDuration = FloatOptionItem.Create(RoleInfo, OptionName.KamikakushiDuration, new(2f, 30f, 1f), 8f, false)
            .SetValueFormat(OptionFormat.Seconds);
    }

    public override void ApplyGameOptions(IGameOptions opt)
    {
        AURoleOptions.ShapeshifterCooldown = cooldown;
        AURoleOptions.ShapeshifterDuration = 1f;
    }

    public override string GetAbilityButtonText() => GetString("KamikakushiButtonText");

    public override bool OnCheckShapeshift(PlayerControl target, ref bool animate)
    {
        animate = false;
        if (!Player.IsAlive() || Is(target) || !target.IsAlive()) return false;

        if (!VentCage.Trap(target, duration))
        {
            var showing = failNoticeUntil > 0f;
            failNoticeUntil = Time.time + 3f;
            if (!showing) Utils.NotifyRoles(SpecifySeer: Player);
            return false;
        }
        Logger.Info($"{Player.GetNameWithRole()} → {target.GetNameWithRole()}: {duration} 秒ベントに閉じ込める", nameof(Kamikakushi));
        Player.RpcResetAbilityCooldown();
        return false;
    }

    public override void OnFixedUpdate(PlayerControl player)
    {
        if (!AmongUsClient.Instance.AmHost || failNoticeUntil <= 0f || Time.time < failNoticeUntil) return;
        failNoticeUntil = 0f;
        Utils.NotifyRoles(SpecifySeer: Player);
    }

    public override void OnStartMeeting() => failNoticeUntil = 0f;

    public override string GetLowerText(PlayerControl seer, PlayerControl seen = null, bool isForMeeting = false, bool isForHud = false)
    {
        seen ??= seer;
        if (isForMeeting || seer != Player || seen != Player || failNoticeUntil <= 0f) return "";
        return Utils.ColorString(RoleInfo.RoleColor, GetString("KamikakushiFailed"));
    }
}
