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
        var target = Player.TryGetKilltarget();
        if (target == null) return false;
        Logger.Info($"{Player.GetNameWithRole()} : ペットで {target.GetNameWithRole()} を撃つ", "PetKill");
        Restart(cooldown);
        CustomRoleManager.OnCheckMurder(Player, target);
        return true;
    }

    /// <summary>名前の横に出す残りの秒</summary>
    public string CooldownText => $"<color=#ffffff>({Seconds})</color>";
}
