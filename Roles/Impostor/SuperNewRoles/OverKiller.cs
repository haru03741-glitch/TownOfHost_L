using System;
using AmongUs.GameOptions;
using Hazel;
using InnerNet;
using UnityEngine;
using System.Linq;
using TownOfHostL.Modules.Net;
using TownOfHostL.Roles.Core;
using TownOfHostL.Roles.Core.Interfaces;

namespace TownOfHostL.Roles.Impostor;

/// <summary>
/// オーバーキラー。キルすると死体が設定の数 (元の死体を含む) に増える。設定でまわりに散らばる。
/// どの死体を通報しても、殺された人の通報になる。
/// ホストだけで動かすため、増える死体は「殺された人の死」をもう一度、殺された人以外の画面へ送って作る
/// (殺された人の画面には増えない)。
/// </summary>
public sealed class OverKiller : RoleBase, IImpostor
{
    // 役職の元: SuperNewRoles
    public static readonly SimpleRoleInfo RoleInfo =
        SimpleRoleInfo.Create(
            typeof(OverKiller),
            player => new OverKiller(player),
            CustomRoles.OverKiller,
            () => RoleTypes.Impostor,
            CustomRoleTypes.Impostor,
            (int)Options.offsetId.Hamo + 191300,
            SetupOptionItem,
            "ovk",
            introSound: () => GetIntroSound(RoleTypes.Impostor)
        );
    public OverKiller(PlayerControl player) : base(RoleInfo, player) { }

    static OptionItem OptionKillCooldown;
    static OptionItem OptionKillCount;
    static OptionItem OptionScatterBodies;
    static OptionItem OptionScatterRange;
    enum OptionName
    {
        OverKillerKillCount,
        OverKillerScatterBodies,
        OverKillerScatterRange,
    }
    private static void SetupOptionItem()
    {
        OptionKillCooldown = FloatOptionItem.Create(RoleInfo, GeneralOption.KillCooldown, new(2.5f, 120f, 2.5f), 45f, false)
            .SetValueFormat(OptionFormat.Seconds);
        OptionKillCount = IntegerOptionItem.Create(RoleInfo, OptionName.OverKillerKillCount, new(1, 60, 1), 10, false).KeepRule()
            .SetValueFormat(OptionFormat.Pieces);
        OptionScatterBodies = BooleanOptionItem.Create(RoleInfo, OptionName.OverKillerScatterBodies, true, false);
        OptionScatterRange = FloatOptionItem.Create(RoleInfo, OptionName.OverKillerScatterRange, new(0f, 5f, 0.1f), 1.5f, false, OptionScatterBodies);
    }
    public float CalculateKillCooldown() => OptionKillCooldown.GetFloat();

    // 死体を置く間隔。客は死体を置く場所を次のフレーム以降に決めるので、続けて送ると最後に動かした所へ重なる
    const float BodyInterval = 0.2f;
    // ほかの TP のために残しておく SnapTo の本数
    const float SnapReserve = 30f;

    public void OnMurderPlayerAsKiller(MurderInfo info)
    {
        if (!AmongUsClient.Instance.AmHost) return;
        var target = info.AppearanceTarget;
        if (target == null || target.PlayerId == Player.PlayerId) return;
        int extra = Math.Max(0, OptionKillCount.GetInt() - 1);
        if (extra == 0) return;
        Vector2 origin = target.GetTruePosition();
        // 倒れる演出が始まってから増やす
        _ = new LateTask(() => SpawnBodies(target, origin, extra, null, default), 0.6f, "OverKiller.Bodies");
    }

    // ghost: 殺された人の本当の位置 (まだ動かしていなければ null)。sentTo: 最後に動かした先
    void SpawnBodies(PlayerControl target, Vector2 origin, int remaining, Vector2? ghost, Vector2 sentTo)
    {
        if (target == null || target.Data == null || target.Data.Disconnected) return;
        if (!GameStates.IsInTask || MeetingHud.Instance != null || AmongUsClient.Instance.IsGameOver) return;
        bool scatter = OptionScatterBodies.GetBool();
        // 動かした先と違う所にいれば、本人が動いた
        Vector2 now = target.transform.position;
        if (ghost == null || Vector2.Distance(now, sentTo) > 0.1f) ghost = now;
        if (remaining <= 0)
        {
            // 最後に、幽霊を本当の位置へ戻す
            if (scatter && (target.AmOwner || ghost.Value != now)) Move(target, ghost.Value, ghost.Value, toOwner: true);
            return;
        }
        // 公式サーバーの上限に当たらないよう、送信の枠に残りがある分だけ置く (足りない時は、たまるのを待って続きを置く)
        int others = Main.AllPlayerControls.Count(pc => pc.PlayerId != target.PlayerId && !pc.AmOwner);
        if (!scatter || SnapToBudget.HasHeadroom(SnapReserve + 2f))
        {
            var pos = origin;
            if (scatter)
            {
                float r = OptionScatterRange.GetFloat();
                pos += new Vector2(UnityEngine.Random.Range(-r, r), UnityEngine.Random.Range(-r, r));
                Move(target, pos, ghost.Value, toOwner: !SnapToBudget.HasHeadroom(SnapReserve + others));
                sentTo = pos;
            }
            SendBody(target);
            remaining--;
        }
        _ = new LateTask(() => SpawnBodies(target, origin, remaining, ghost, sentTo), BodyInterval, "OverKiller.Bodies");
    }

    ushort lastSid;
    bool hasSid;
    ushort NextSid(PlayerControl target)
    {
        ushort sid = (ushort)(target.NetTransform.lastSequenceId + 5);
        if (hasSid && !NetHelpers.SidGreaterThan(sid, lastSid)) sid = (ushort)(lastSid + 1);
        lastSid = sid;
        hasSid = true;
        return sid;
    }

    static void WriteSnap(PlayerControl target, Vector2 pos, ushort sid, int clientId = -1)
    {
        var writer = AmongUsClient.Instance.StartRpcImmediately(target.NetTransform.NetId, (byte)RpcCalls.SnapTo, SendOption.Reliable, clientId);
        NetHelpers.WriteVector2(pos, writer);
        writer.Write(sid);
        AmongUsClient.Instance.FinishRpcImmediately(writer);
    }

    /// <summary>
    /// 殺された人を <paramref name="pos"/> へ動かす (死体は殺された人の位置に出る)。
    /// 送信の枠に余裕がある時は、殺された人以外へ 1 人ずつ送る。余裕が無い時 (<paramref name="toOwner"/>) は全員へ 1 本で送り、
    /// 殺された人の画面は続けて元の位置 <paramref name="ghost"/> へ戻す
    /// </summary>
    void Move(PlayerControl target, Vector2 pos, Vector2 ghost, bool toOwner)
    {
        try
        {
            ushort sid = NextSid(target);
            if (!target.AmOwner) target.NetTransform.SnapTo(pos, sid);
            if (toOwner)
            {
                WriteSnap(target, pos, sid);
                int own = target.GetClientId();
                if (!target.AmOwner && own >= 0 && pos != ghost) WriteSnap(target, ghost, NextSid(target), own);
                return;
            }
            foreach (var pc in Main.AllPlayerControls)
            {
                if (pc == null || pc.Data == null || pc.Data.Disconnected || pc.AmOwner || pc.PlayerId == target.PlayerId) continue;
                int clientId = pc.GetClientId();
                if (clientId >= 0) WriteSnap(target, pos, sid, clientId);
            }
        }
        catch (Exception ex) { Logger.Exception(ex, nameof(OverKiller)); }
    }

    /// <summary>殺された人以外の画面で、殺された人の今の位置にもう 1 つ死体を置く</summary>
    void SendBody(PlayerControl target)
    {
        try
        {
            const MurderResultFlags flags = MurderResultFlags.Succeeded | MurderResultFlags.DecisionByHost;
            foreach (var pc in Main.AllPlayerControls)
            {
                if (pc == null || pc.Data == null || pc.Data.Disconnected || pc.PlayerId == target.PlayerId) continue;
                if (pc.AmOwner)
                {
                    MurderPlayerPatch.PlayVisualOnly(target, flags);
                    continue;
                }
                int clientId = pc.GetClientId();
                if (clientId < 0) continue;
                var writer = AmongUsClient.Instance.StartRpcImmediately(target.NetId, (byte)RpcCalls.MurderPlayer, SendOption.Reliable, clientId);
                writer.WriteNetObject(target);
                writer.Write((int)flags);
                AmongUsClient.Instance.FinishRpcImmediately(writer);
            }
        }
        catch (Exception ex) { Logger.Exception(ex, nameof(OverKiller)); }
    }
}
