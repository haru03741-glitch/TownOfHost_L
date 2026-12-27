using System.Collections.Generic;
using AmongUs.GameOptions;
using TownOfHostL.Attributes;
using TownOfHostL.Roles.Core;
using TownOfHostL.Roles.Core.Interfaces;

namespace TownOfHostL.Roles.Impostor;

public sealed class SpeedStar : PortedRole, IImpostor, IUsePhantomButton
{
    public static readonly SimpleRoleInfo RoleInfo =
        SimpleRoleInfo.Create(
            typeof(SpeedStar),
            player => new SpeedStar(player),
            CustomRoles.SpeedStar,
            () => RoleTypes.Phantom,
            CustomRoleTypes.Impostor,
            (int)Options.offsetId.Hamo + 7200,
            SetUpOptionItem,
            "SS"
        );
    public SpeedStar(PlayerControl player)
    : base(
        RoleInfo,
        player
    )
    {
        allplayerspeed.Clear();
        speed = optSpeed.GetFloat();
        abilitytime = optabilitytime.GetFloat();
        cooldown = optcooldown.GetFloat();
        killcooldown = optkillcooldown.GetFloat();
    }
    static OptionItem optabilitytime;
    static OptionItem optcooldown;
    static OptionItem optkillcooldown;
    static OptionItem optSpeed;
    static float speed;
    static float abilitytime;
    static float cooldown;
    static float killcooldown;
    Dictionary<byte, float> allplayerspeed = new();
    public override void OnIntroEnd()
    {
        foreach (var pc in Main.AllAlivePlayerControls)
        {
            allplayerspeed.TryAdd(pc.PlayerId, TownOfHostL.Modules.PlayerSpeed.Get(pc.PlayerId));
        }
    }
    static void SetUpOptionItem()
    {
        optkillcooldown = FloatOptionItem.Create(RoleInfo, GeneralOption.KillCooldown, OptionBaseCoolTime, 30f, false).SetValueFormat(OptionFormat.Seconds);
        optcooldown = FloatOptionItem.Create(RoleInfo, GeneralOption.Cooldown, OptionBaseCoolTime, 30f, false).SetValueFormat(OptionFormat.Seconds);
        optabilitytime = FloatOptionItem.Create(RoleInfo, "GhostNoiseSenderTime", new(1, 300, 1f), 10f, false).SetValueFormat(OptionFormat.Seconds);
        optSpeed = FloatOptionItem.Create(RoleInfo, "SpeedStarSpeed", new(0, 10, 0.05f), 3f, false).SetValueFormat(OptionFormat.Multiplier);
    }
    public float CalculateKillCooldown() => killcooldown;
    [PluginModuleInitializer]
    public static void Load()
    {
    }
    public override void ApplyGameOptions(IGameOptions opt) => AURoleOptions.PhantomCooldown = cooldown;
    public void OnClick(ref bool AdjustKillCooldown, ref bool? ResetCooldown)
    {
        ResetCooldown = true;
        AdjustKillCooldown = true;
        foreach (var pc in Main.AllAlivePlayerControls)
        {
            Holdings.OverrideSpeed(pc.PlayerId, "SpeedStar", speed);
        }
        Utils.MarkEveryoneDirtySettings();
        After(() =>
        {
            if (GameStates.InGame)
            {
                foreach (var pc in Main.AllPlayerControls)
                {
                    Holdings.RemoveSpeed(pc.PlayerId, "SpeedStar");
                }
                _ = new LateTask(() => Utils.MarkEveryoneDirtySettings(), 0.2f, "", true);
                Player.RpcResetAbilityCooldown();
            }
        }, abilitytime, "");
    }
    public override void OnStartMeeting()
    {
        if (GameStates.InGame)
        {
            foreach (var pc in Main.AllPlayerControls)
            {
                Holdings.RemoveSpeed(pc.PlayerId, "SpeedStar");
            }
            _ = new LateTask(() => Utils.MarkEveryoneDirtySettings(), 0.2f, "", true);
        }
    }
    public override string GetLowerText(PlayerControl seer, PlayerControl seen = null, bool isForMeeting = false, bool isForHud = false)
    {
        seen ??= seer;
        if (seen.PlayerId != seer.PlayerId || isForMeeting || !Player.IsAlive()) return "";

        if (isForHud) return GetString("PhantomButtonLowertext");
        return $"<size=50%>{GetString("PhantomButtonLowertext")}</size>";
    }
    public override string GetAbilityButtonText() => GetString("SpeedStarAbility");
}
