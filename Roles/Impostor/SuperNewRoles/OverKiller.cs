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
        OptionKillCount = IntegerOptionItem.Create(RoleInfo, OptionName.OverKillerKillCount, new(1, 60, 1), 10, false)
            .SetValueFormat(OptionFormat.Pieces);
        OptionScatterBodies = BooleanOptionItem.Create(RoleInfo, OptionName.OverKillerScatterBodies, true, false);
        OptionScatterRange = FloatOptionItem.Create(RoleInfo, OptionName.OverKillerScatterRange, new(0f, 5f, 0.1f), 1.5f, false, OptionScatterBodies);
    }
    public float CalculateKillCooldown() => OptionKillCooldown.GetFloat();

    // 1 回に送る死体の上限と間隔 (送りすぎで切断されないよう少しずつ)
    const int PerBatch = 5;
    const float BatchInterval = 0.25f;

    public void OnMurderPlayerAsKiller(MurderInfo info)
    {
        if (!AmongUsClient.Instance.AmHost) return;
        var target = info.AppearanceTarget;
        if (target == null || target.PlayerId == Player.PlayerId) return;
        int extra = Math.Max(0, OptionKillCount.GetInt() - 1);
        if (extra == 0) return;
        Vector2 origin = target.GetTruePosition();
        // 倒れる演出が始まってから増やす
        _ = new LateTask(() => SpawnBodies(target, origin, extra, 0), 0.6f, "OverKiller.Bodies");
    }

    void SpawnBodies(PlayerControl target, Vector2 origin, int remaining, int sent)
    {
        if (target == null || target.Data == null || target.Data.Disconnected) return;
        if (!GameStates.IsInTask || MeetingHud.Instance != null || AmongUsClient.Instance.IsGameOver) return;
        bool scatter = OptionScatterBodies.GetBool();
        // 死体 1 つにつき人数分の SnapTo を送るので、公式サーバーの上限に当たらないよう、送信の枠に残りがある分だけ置く
        // (足りない時は、たまるのを待って続きを置く)
        int cost = Main.AllPlayerControls.Count();
        int n = 0;
        for (; n < Math.Min(PerBatch, remaining); n++)
        {
            if (scatter && !SnapToBudget.HasHeadroom(cost * 2)) break;
            var pos = origin;
            if (scatter)
            {
                float r = OptionScatterRange.GetFloat();
                pos += new Vector2(UnityEngine.Random.Range(-r, r), UnityEngine.Random.Range(-r, r));
            }
            SendBody(target, pos, scatter);
        }
        // 最後に元の場所へ戻す (幽霊の位置)
        remaining -= n;
        if (remaining > 0)
            _ = new LateTask(() => SpawnBodies(target, origin, remaining, sent + n), BatchInterval, "OverKiller.Bodies");
        else if (scatter)
            SendSnap(target, origin);
    }

    ushort lastSid;
    bool hasSid;
    /// <summary>殺された人以外の画面で、殺された人の位置を動かす</summary>
    void SendSnap(PlayerControl target, Vector2 pos)
    {
        try
        {
            var net = target.NetTransform;
            ushort sid = (ushort)(net.lastSequenceId + 5);
            if (hasSid && !NetHelpers.SidGreaterThan(sid, lastSid)) sid = (ushort)(lastSid + 1);
            lastSid = sid;
            hasSid = true;
            foreach (var pc in Main.AllPlayerControls)
            {
                if (pc == null || pc.Data == null || pc.Data.Disconnected || pc.PlayerId == target.PlayerId) continue;
                if (pc.AmOwner)
                {
                    net.SnapTo(pos, sid);
                    continue;
                }
                int clientId = pc.GetClientId();
                if (clientId < 0) continue;
                var writer = AmongUsClient.Instance.StartRpcImmediately(net.NetId, (byte)RpcCalls.SnapTo, SendOption.Reliable, clientId);
                NetHelpers.WriteVector2(pos, writer);
                writer.Write(sid);
                AmongUsClient.Instance.FinishRpcImmediately(writer);
            }
        }
        catch (Exception ex) { Logger.Exception(ex, nameof(OverKiller)); }
    }
    /// <summary>殺された人以外の画面で、<paramref name="pos"/> にもう 1 つ死体を置く</summary>
    void SendBody(PlayerControl target, Vector2 pos, bool scatter)
    {
        if (scatter) SendSnap(target, pos);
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
