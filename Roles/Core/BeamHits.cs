using System;
using System.Collections.Generic;
using UnityEngine;

namespace TownOfHostL.Roles.Core;

/// <summary>
/// ビームに当たった人を、1 発につき 1 人 1 回だけ、間を空けて順に倒す (ホストのみ)。
/// 当たりは毎フレーム見るので、覚えないと守りに止められた相手へ判定 (守りの回数・演出・送信) を重ねる。
/// 同じフレームで何人も倒すと、キルのたびの送信が 1 秒に重なり、公式サーバーに送りすぎでホストが切られる
/// </summary>
public sealed class BeamHits
{
    const float Interval = 0.6f;
    readonly HashSet<byte> judged = new();
    readonly Queue<byte> waiting = new();
    float nextAt;

    /// <summary>撃ち始めた時。前の 1 発で当たってまだ倒していない人は残す</summary>
    public void Begin() => judged.Clear();
    /// <summary>会議や死亡で、まだ倒していない人を取り消す</summary>
    public void Cancel() => waiting.Clear();

    /// <summary>当たった人を列に入れる。キルできない状態 (ベントの中・はしご・動く床) の人は、次のフレームで見直す</summary>
    public void Hit(PlayerControl target)
    {
        if (!Untouchable(target) && judged.Add(target.PlayerId)) waiting.Enqueue(target.PlayerId);
    }

    /// <summary>毎フレーム呼ぶ (ビームが消えた後も)。間が空いていれば 1 人だけ倒す</summary>
    public void Tick(Action<PlayerControl> kill)
    {
        if (waiting.Count == 0 || Time.time < nextAt) return;
        for (var n = waiting.Count; n > 0; n--)
        {
            var target = Utils.GetPlayerById(waiting.Dequeue());
            if (target == null || !target.IsAlive() || target.Data == null || target.Data.Disconnected) continue;
            // 当たった後でキルできない状態になった人は、後ろへ回して待つ
            if (Untouchable(target))
            {
                waiting.Enqueue(target.PlayerId);
                continue;
            }
            nextAt = Time.time + Interval;
            kill(target);
            return;
        }
    }

    static bool Untouchable(PlayerControl target)
        => target.inVent || target.inMovingPlat || target.MyPhysics.Animations.IsPlayingEnterVentAnimation() || target.MyPhysics.Animations.IsPlayingAnyLadderAnimation();
}
