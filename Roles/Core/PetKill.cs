using TownOfHostL.Modules;
using AmongUs.GameOptions;
using System;
using UnityEngine;

namespace TownOfHostL.Roles.Core;

public sealed class PetKill
{
    readonly RoleBase role;
    float remaining;
    int shown = -1;

    public PetKill(RoleBase role) => this.role = role;

    PlayerControl Player => role.Player;
    public bool Ready => remaining <= 0f;
    public int Seconds => (int)Math.Ceiling(remaining);

    public void Restart(float cooldown)
    {
        remaining = Mathf.Max(0f, cooldown);
        shown = Seconds;
    }

    public void Tick()
    {
        if (!AmongUsClient.Instance.AmHost || remaining <= 0f) return;
        if (!Player.IsAlive() || !GameStates.IsInTask || GameStates.IsMeeting || GameStates.Intro) return;
        remaining = Mathf.Max(0f, remaining - Time.fixedDeltaTime);
        int now = Seconds;
        if (now == shown) return;
        shown = now;
        if (!Player.AmOwner) Utils.NotifyRoles(SpecifySeer: Player);
    }

    public bool TryShoot(float cooldown)
    {
        if (!AmongUsClient.Instance.AmHost || !Ready || !Player.IsAlive()) return false;
        var target = FindTarget(Player);
        if (target == null) return false;
        Logger.Info($"{Player.GetNameWithRole()} : ペットで {target.GetNameWithRole()} を撃つ", "PetKill");
        Restart(cooldown);
        CustomRoleManager.OnCheckMurder(Player, target);
        return true;
    }

    public static PlayerControl FindTarget(PlayerControl shooter)
    {
        if (!GameManager.Instance || shooter == null || shooter.Data == null || shooter.Data.IsDead || shooter.inVent) return null;
        if (MeetingHud.Instance != null || MeetingStates.MeetingCalled || ExileController.Instance != null || AntiBlackout.IsCached) return null;
        float range = NormalGameOptionsV12.KillDistances[Mathf.Clamp(GameManager.Instance.LogicOptions.currentGameOptions.GetInt(AmongUs.GameOptions.Int32OptionNames.KillDistance), 0, 2)];
        Vector2 from = shooter.GetTruePosition();
        PlayerControl best = null;
        foreach (var target in Main.AllAlivePlayerControls)
        {
            if (target == null || target.PlayerId == shooter.PlayerId || TownOfHostL.Core.CustomNetObject.Is(target)) continue;
            if (target.inVent || target.walkingToVent || target.onLadder || target.inMovingPlat || TempGhost.IsGhost(target)) continue;
            var to = target.GetTruePosition() - from;
            float dist = to.magnitude;
            if (dist > range || PhysicsHelpers.AnyNonTriggersBetween(from, to.normalized, dist, Constants.ShipAndObjectsMask)) continue;
            range = dist;
            best = target;
        }
        return best;
    }

    public string CooldownText => $"<color=#ffffff>({Seconds})</color>";
}
