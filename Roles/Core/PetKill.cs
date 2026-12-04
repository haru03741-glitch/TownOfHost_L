using TownOfHostL.Modules;
using AmongUs.GameOptions;
using System;
using UnityEngine;

namespace TownOfHostL.Roles.Core;

/// <summary>
/// キルボタンの代わりにペットで撃つ役職の部品 (ホストのみ)。
/// 本人の画面でクルーのままにしておくと、MOD なしのクライアントにはキルボタンが無いので、
/// ペットを撫でた時にキルの距離の中で一番近い人を選び、キルボタンと同じ判定 (<see cref="CustomRoleManager.OnCheckMurder(PlayerControl, PlayerControl, bool)"/>) へ回す。
/// キルのクールもホストで数え、名前の横に残りの秒を出す。
/// </summary>
public sealed class PetKill
{
    readonly RoleBase role;
    float remaining;
    int shown = -1;

    public PetKill(RoleBase role) => this.role = role;

    PlayerControl Player => role.Player;
    public bool Ready => remaining <= 0f;
    public int Seconds => (int)Math.Ceiling(remaining);

    /// <summary>クールを始め直す (試合の始め・会議の後・撃った後)</summary>
    public void Restart(float cooldown)
    {
        remaining = Mathf.Max(0f, cooldown);
        shown = Seconds;
    }

    /// <summary>役職の OnFixedUpdate から呼ぶ。秒が変わったら本人の名前を出し直す</summary>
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

    /// <summary>撫でた時。クールが明けていて的がいれば撃ち、クールを始め直す。撃った時は true</summary>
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

    /// <summary>
    /// キルの距離の中で一番近い、今殺せる人 (壁越しは除く)。
    /// キルの判定が止める状態 (ベント・はしご・動く足場の途中、一時的な幽霊) の人は選ばない。選ぶとクールだけ使って撃てない
    /// </summary>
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

    /// <summary>名前の横に出す残りの秒</summary>
    public string CooldownText => $"<color=#ffffff>({Seconds})</color>";
}
