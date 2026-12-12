using System;
using System.Collections.Generic;
using System.Linq;
using AmongUs.GameOptions;
using TownOfHostL.Roles.Core;
using UnityEngine;

namespace TownOfHostL.Core.Modes;

/// <summary>
/// 本編のかくれんぼの百鬼夜行。後半戦に入ると、死んだ人が死んだ場所で鬼としてよみがえる (人数は設定まで)。
/// 前半で死んだ人に後半の出番を作り、逃げ切る側には後半の山を作る。幽霊の居場所でよみがえると隠れている人の真上に出られるので、死んだ場所にする。
/// キルされることが勝ちのトロールはよみがえらない。
/// </summary>
public static class VanillaHnsRise
{
    private const float FirstDelay = 1.5f;
    private const float Interval = 0.6f;

    private static readonly Dictionary<byte, Vector2> diedAt = new();
    private static readonly Queue<byte> rising = new();
    private static bool done;
    private static float nextAt;

    public static bool Enabled => Options.VanillaHnsRise.GetBool();

    internal static void Reset()
    {
        diedAt.Clear();
        rising.Clear();
        done = false;
    }

    internal static void OnDeath(PlayerControl pc) => diedAt[pc.PlayerId] = pc.transform.position;

    private static bool IsDeadHere(byte id) => Players.ById(id) is { } pc && pc.Data is { IsDead: true, Disconnected: false };

    internal static void Tick(LogicGameFlowHnS flow)
    {
        if (!Enabled || !VanillaHnsRoleSwap.Active) return;
        if (!done)
        {
            if (!flow.IsFinalCountdown) return;
            done = true;
            var dead = diedAt.Keys.Where(id => IsDeadHere(id) && VanillaHideAndSeekRoles.RoleOf(id) != CustomRoles.HASTroll).ToList();
            var rand = IRandom.Instance;
            for (int n = Math.Min(dead.Count, Options.VanillaHnsRiseCount.GetInt()); n > 0; n--)
            {
                var id = dead[rand.Next(dead.Count)];
                dead.Remove(id);
                rising.Enqueue(id);
            }
            nextAt = Time.realtimeSinceStartup + FirstDelay;
        }
        if (rising.Count == 0 || Time.realtimeSinceStartup < nextAt) return;
        nextAt = Time.realtimeSinceStartup + Interval;
        var riser = rising.Dequeue();
        if (!IsDeadHere(riser)) return;
        var pc = Players.ById(riser);
        VanillaHnsRoleSwap.Rise(pc, RoleTypes.Impostor, diedAt[riser]);
        VanillaHnsCatch.OnBecameSeeker(pc, RoleTypes.Impostor);
    }
}
