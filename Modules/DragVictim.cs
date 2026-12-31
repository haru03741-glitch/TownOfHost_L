using System;
using System.Collections.Generic;
using Hazel;
using TownOfHostL.Roles.Core;
using UnityEngine;

namespace TownOfHostL.Modules;

public sealed class DragPacer
{
    public const float Interval = 0.25f;
    public const float MinGap = 0.3f;

    private float nextAt;

    public bool Ready()
    {
        if (Time.time < nextAt) return false;
        nextAt = Time.time + Interval;
        return true;
    }

    private const float BlockedInterval = 1f;
    private readonly Dictionary<byte, (Vector2 to, Vector2 from, float at)> sent = new();

    public bool ShouldPull(PlayerControl victim, Vector2 position, int shared = 1)
    {
        Vector2 now = victim.transform.position;
        if (Vector2.Distance(now, position) < MinGap) return false;
        float interval = Interval * Math.Max(1, shared);
        if (sent.TryGetValue(victim.PlayerId, out var last))
        {
            if (Vector2.Distance(last.to, position) < MinGap && Vector2.Distance(last.from, now) < MinGap) interval = Math.Max(interval, BlockedInterval);
            if (Time.time - last.at < interval) return false;
        }
        sent[victim.PlayerId] = (position, now, Time.time);
        return true;
    }
}

public static class DragVictim
{
    public static bool TryKill(PlayerControl carrier, PlayerControl victim)
    {
        // ホストの追放の演出の終わりから暗転対策の戻しまでは死を送らない (先に届くと、MOD なしのクライアントが暗転しうる)
        if (AntiBlackout.InRevertWindow || carrier.MyPhysics.Animations.IsPlayingAnyLadderAnimation()) return false;
        if (victim.MyPhysics.Animations.IsPlayingAnyLadderAnimation()) return false;
        if (!victim.Data.IsDead)
        {
            victim.Data.IsDead = true;
            victim.Data.MarkDirty();
        }
        _ = new LateTask(() => Finish(carrier, victim), 0.3f, "DragVictim.Kill");
        return true;
    }

    private static void Finish(PlayerControl carrier, PlayerControl victim)
    {
        if (carrier == null || victim == null || victim.Data == null || victim.Data.Disconnected) return;
        Vector2 position = carrier.transform.position;
        victim.NetTransform.SnapTo(position, (ushort)(victim.NetTransform.lastSequenceId + 5));
        carrier.MurderPlayer(victim);

        var sender = CustomRpcSender.Create("DragVictim.Kill");
        sender.AutoStartRpc(victim.NetTransform.NetId, (byte)RpcCalls.SnapTo);
        NetHelpers.WriteVector2(position, sender.stream);
        sender.Write(victim.NetTransform.lastSequenceId);
        sender.EndRpc();
        sender.AutoStartRpc(carrier.NetId, (byte)RpcCalls.MurderPlayer);
        sender.WriteNetObject(victim);
        sender.Write((int)ExtendedPlayerControl.SucceededFlags);
        sender.EndRpc();
        sender.SendMessage();
    }
}
