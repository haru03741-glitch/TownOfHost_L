// Ported from TownOfHost_Zero (GPL-3.0) https://github.com/botsu221211/TownOfHost_Zero
using System.Linq;
using AmongUs.GameOptions;
using UnityEngine;
using TownOfHostL.Core;
using TownOfHostL.Modules;
using TownOfHostL.Roles.Core;
using TownOfHostL.Roles.Core.Interfaces;

namespace TownOfHostL.Roles.Madmate;

public sealed class MadSelfBomber : RoleBase, IUsePetButton
{
    public static readonly SimpleRoleInfo RoleInfo =
        SimpleRoleInfo.Create(
            typeof(MadSelfBomber),
            player => new MadSelfBomber(player),
            CustomRoles.MadSelfBomber,
            () => RoleTypes.Engineer,
            CustomRoleTypes.Madmate,
            (int)Options.offsetId.MadL + 900,
            SetupOptionItem,
            "msb",
            introSound: () => GetIntroSound(RoleTypes.Impostor)
        );

    public MadSelfBomber(PlayerControl player)
    : base(RoleInfo, player)
        => cooldown = new(this);

    private static OptionItem OptionCooldown;
    private static OptionItem OptionRadius;
    private static OptionItem OptionHitImpostor;
    private static OptionItem OptionHitMadmate;
    private enum OptionName
    {
        MadSelfBomberCooldown,
        MadSelfBomberRadius,
        MadSelfBomberHitImpostor,
        MadSelfBomberHitMadmate,
    }

    private static void SetupOptionItem()
    {
        OptionCooldown = FloatOptionItem.Create(RoleInfo, OptionName.MadSelfBomberCooldown, new(0f, 255f, 0.5f), 20f, false)
            .SetValueFormat(OptionFormat.Seconds);
        OptionRadius = FloatOptionItem.Create(RoleInfo, OptionName.MadSelfBomberRadius, new(0.1f, 5f, 0.05f), 1f, false)
            .SetValueFormat(OptionFormat.Multiplier);
        OptionHitImpostor = BooleanOptionItem.Create(RoleInfo, OptionName.MadSelfBomberHitImpostor, true, false);
        OptionHitMadmate = BooleanOptionItem.Create(RoleInfo, OptionName.MadSelfBomberHitMadmate, true, false);
        Options.SetUpAddOnOptions(RoleInfo.RoleName, RoleInfo.Tab);
    }

    private readonly PetKill cooldown;

    public override void Add() => cooldown.Restart(OptionCooldown.GetFloat());
    public override void AfterMeetingTasks() => cooldown.Restart(OptionCooldown.GetFloat());
    public override void OnFixedUpdate(PlayerControl player) => cooldown.Tick();
    public override void ApplyGameOptions(IGameOptions opt) => AURoleOptions.EngineerCooldown = OptionCooldown.GetFloat();

    string IUsePetButton.PetButtonText => Translator.GetString("SelfBomberExplosionButtonText");
    void IUsePetButton.OnPet()
    {
        if (!AmongUsClient.Instance.AmHost || !GameStates.IsInTask || GameStates.CalledMeeting || !Player.IsAlive() || !cooldown.Ready) return;
        cooldown.Restart(OptionCooldown.GetFloat());

        var pos = Player.GetTruePosition();
        var radius = OptionRadius.GetFloat();
        var victims = Main.AllAlivePlayerControls
            .Where(p => Is(p) || (!CustomNetObject.Is(p) && !p.inVent && !TempGhost.IsGhost(p) && Vector2.Distance(pos, p.GetTruePosition()) <= radius && CanHit(p)))
            .OrderBy(Is)
            .ToArray();
        Logger.Info($"{Player.GetNameWithRole()} : 自爆 (範囲 {radius}・巻き込み {victims.Length - 1} 人)", nameof(MadSelfBomber));
        DeathBurst.Blast(pos, radius);
        foreach (var pc in Main.AllAlivePlayerControls.ToArray())
            if (!CustomNetObject.Is(pc) && Vector2.Distance(pos, pc.GetTruePosition()) <= radius + 1f) pc.KillFlash();
        foreach (var pc in victims)
        {
            if (!pc.IsAlive()) continue;
            PlayerState.GetByPlayerId(pc.PlayerId).DeathReason = CustomDeathReason.Bombed;
            pc.SetRealKiller(Player);
            Kill.Suicide(pc);
        }
        if (!Main.AllAlivePlayerControls.Any() && CustomWinnerHolder.WinnerTeam == CustomWinner.Default)
            CustomWinnerHolder.ResetAndSetWinner(CustomWinner.Impostor);
        Utils.NotifyRoles();
    }

    private static bool CanHit(PlayerControl target) => target.GetCustomRole().GetCustomRoleTypes() switch
    {
        CustomRoleTypes.Impostor => OptionHitImpostor.GetBool(),
        CustomRoleTypes.Madmate => OptionHitMadmate.GetBool(),
        _ => true,
    };

    public override string GetProgressText(bool comms = false)
        => !Player.IsAlive() || GameStates.IsMeeting || cooldown.Ready ? "" : cooldown.CooldownText;
}
