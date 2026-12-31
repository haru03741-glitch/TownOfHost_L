using System;
using System.Collections.Generic;
using UnityEngine;

namespace TownOfHostL.Roles.Core;

public sealed class BeamHits
{
    // 1 人倒すごとに全員へ 60 本ほどのパケットが出る。0.6 秒ごとに 4 人続いた時にホストが公式サーバーから切断されたので、間を広げている
    public const float Interval = 1f;
    readonly HashSet<byte> judged = new();
    readonly Queue<byte> waiting = new();
    float nextAt;

    /// 今のキルのすぐ後に、同じビームで次に倒す人が残っているか (キルの処理の中でだけ true になる)
    public static bool MoreToCome { get; private set; }

    public static void KillInChain(Queue<byte> rest, Action kill)
    {
        MoreToCome = false;
        foreach (var id in rest)
        {
            var next = Utils.GetPlayerById(id);
            if (next == null || !next.IsAlive() || next.Data == null || next.Data.Disconnected || Untouchable(next)) continue;
            MoreToCome = true;
            break;
        }
        try { kill(); }
        finally { MoreToCome = false; }
    }

    public void Begin() => judged.Clear();
    public void Cancel() => waiting.Clear();

    public void Hit(PlayerControl target)
    {
        if (!Untouchable(target) && judged.Add(target.PlayerId)) waiting.Enqueue(target.PlayerId);
    }

    public void Tick(Action<PlayerControl> kill)
    {
        if (waiting.Count == 0 || Time.time < nextAt) return;
        for (var n = waiting.Count; n > 0; n--)
        {
            var target = Utils.GetPlayerById(waiting.Dequeue());
            if (target == null || !target.IsAlive() || target.Data == null || target.Data.Disconnected) continue;
            if (Untouchable(target))
            {
                waiting.Enqueue(target.PlayerId);
                continue;
            }
            nextAt = Time.time + Interval;
            KillInChain(waiting, () => kill(target));
            return;
        }
    }

    static bool Untouchable(PlayerControl target)
        => target.inVent || target.inMovingPlat || target.MyPhysics.Animations.IsPlayingEnterVentAnimation() || target.MyPhysics.Animations.IsPlayingAnyLadderAnimation();
}
