using System;
using System.Collections.Generic;
using AmongUs.GameOptions;
using Hazel;
using InnerNet;
using UnityEngine;
using TownOfHostL.Roles.Core;
using TownOfHostL.Roles.Core.Interfaces;

namespace TownOfHostL.Roles.Impostor;

/// <summary>
/// サイレントキラー。ほかの人の姿が見えず、キルもできないインポスター。
/// 決めた秒数止まっている人 (とベントの中の人) だけが見え、キルできる。
/// 動いている人は本人の画面だけマップの外へ送って隠す (ホストが本人の画面だけへ位置を送る)。
/// </summary>
public sealed class SilentKiller : RoleBase, IImpostor
{
    // 役職の元: TownOfHost_Pko
    public static readonly SimpleRoleInfo RoleInfo =
        SimpleRoleInfo.Create(
            typeof(SilentKiller),
            player => new SilentKiller(player),
            CustomRoles.SilentKiller,
            () => RoleTypes.Impostor,
            CustomRoleTypes.Impostor,
            (int)Options.offsetId.Hamo + 19500,
            SetupOptionItem,
            "skl",
            introSound: () => GetIntroSound(RoleTypes.Impostor)
        );
    public SilentKiller(PlayerControl player)
    : base(RoleInfo, player)
    {
        StopTime = OptStopTime.GetFloat();
        // 位置の RPC は ±50 ほどに丸められるので、その内側に隠す
        HidePos = new Vector2(45f, 45f);
        SyncTimer = 0f;
    }

    static OptionItem KillCoolDown;
    static OptionItem OptStopTime;
    static OptionItem OptFlash;
    static OptionItem OptCanSeeNakama;
    static OptionItem OptCanSabotage;
    static OptionItem OptCanReactor;
    static OptionItem OptCanElec;
    enum OptionName
    {
        SilentKillerStopTime,
        SilentKillerKillFlash,
        SilentKillerCanSeeNakama,
        SilentKillerCanSabotage,
        SilentKillerCanReactor,
        SilentKillerCanElec,
    }
    private static void SetupOptionItem()
    {
        KillCoolDown = FloatOptionItem.Create(RoleInfo, GeneralOption.KillCooldown, new(0f, 180f, 0.5f), 5f, false)
            .SetValueFormat(OptionFormat.Seconds);
        OptStopTime = FloatOptionItem.Create(RoleInfo, OptionName.SilentKillerStopTime, new(0.5f, 60f, 0.5f), 1f, false)
            .SetValueFormat(OptionFormat.Seconds);
        OptFlash = BooleanOptionItem.Create(RoleInfo, OptionName.SilentKillerKillFlash, false, false);
        OptCanSeeNakama = BooleanOptionItem.Create(RoleInfo, OptionName.SilentKillerCanSeeNakama, false, false);
        OptCanSabotage = BooleanOptionItem.Create(RoleInfo, OptionName.SilentKillerCanSabotage, false, false);
        OptCanReactor = BooleanOptionItem.Create(RoleInfo, OptionName.SilentKillerCanReactor, false, false, OptCanSabotage);
        OptCanElec = BooleanOptionItem.Create(RoleInfo, OptionName.SilentKillerCanElec, false, false, OptCanSabotage);
    }

    public float CalculateKillCooldown() => KillCoolDown.GetFloat();
    public bool CanUseSabotageButton() => OptCanSabotage.GetBool();

    readonly float StopTime;
    readonly Vector2 HidePos;
    const float SyncInterval = 0.15f;
    float SyncTimer;

    readonly Dictionary<byte, Vector2> RealPos = new();
    readonly Dictionary<byte, float> StopTimer = new();
    readonly Dictionary<byte, ushort> LastSid = new();
    readonly Dictionary<byte, float> NextReveal = new();
    readonly Dictionary<byte, bool> LocalVisible = new();
    readonly HashSet<byte> DeadedPlayers = new();
    int hideOffset;

    public void OnMurderPlayerAsKiller(MurderInfo info)
    {
        if (OptFlash.GetBool()) Utils.AllPlayerKillFlash();
    }
    public override bool OnSabotage(PlayerControl player, SystemTypes systemType)
    {
        if (player.PlayerId != Player.PlayerId) return true;
        if (!OptCanSabotage.GetBool()) return false;
        if (systemType is SystemTypes.Reactor or SystemTypes.Laboratory or SystemTypes.HeliSabotage)
            return OptCanReactor.GetBool();
        if (systemType is SystemTypes.Electrical or SystemTypes.MushroomMixupSabotage)
            return OptCanElec.GetBool();
        return true;
    }

    public override void OnFixedUpdate(PlayerControl player)
    {
        if (!AmongUsClient.Instance.AmHost) return;
        if (!player.IsAlive())
        {
            if (RealPos.Count > 0) RestoreAll();
            return;
        }
        if (!GameStates.IsInTask || GameStates.Intro) return;

        SyncTimer += Time.fixedDeltaTime;
        bool doSync = SyncTimer >= SyncInterval;
        if (doSync) SyncTimer = 0f;

        // 1 周で送り切れない人数の時に、後ろの人だけ隠れないことがないよう、始める人をずらす
        var all = System.Linq.Enumerable.ToArray(Main.AllPlayerControls);
        if (doSync) hideOffset++;
        for (int k = 0; k < all.Length; k++)
        {
            var p = all[(k + hideOffset) % all.Length];
            if (p.PlayerId == player.PlayerId) continue;
            byte id = p.PlayerId;
            // 死んだ人は 1 度だけ本当の位置へ戻す
            if (!p.IsAlive())
            {
                if (!DeadedPlayers.Contains(id) && RealPos.ContainsKey(id)) Restore(id);
                continue;
            }
            if (OptCanSeeNakama.GetBool() && p.GetCustomRole().IsImpostor()) continue;

            var cur = (Vector2)p.transform.position;
            bool atHide = Vector2.Distance(cur, HidePos) < 2f;

            StopTimer.TryGetValue(id, out var timer);
            if (!atHide)
            {
                if (RealPos.TryGetValue(id, out var last) && Vector2.Distance(last, cur) < 0.01f)
                    timer += Time.fixedDeltaTime;
                else
                    timer = 0f;
                RealPos[id] = cur;
            }
            else timer += Time.fixedDeltaTime;
            StopTimer[id] = timer;

            // ホストがサイレントキラーの時は、手元で見せ隠しする
            if (Player.AmOwner)
            {
                SetLocalVisible(p, timer >= StopTime || p.inVent);
                continue;
            }
            if (!doSync) continue;

            if (timer >= StopTime && RealPos.TryGetValue(id, out var real))
            {
                NextReveal.TryGetValue(id, out var t);
                // 止まっている間も届き直すように送り続けるので、隠す時と同じ枠で送る (ふつうの枠を減らすと、他の TP が取りやめになる)
                if (Time.time >= t && TownOfHostL.Modules.Net.SnapToBudget.TryStream(() => SnapTo(p, real)))
                    NextReveal[id] = Time.time + 1f;
            }
            else if (timer < 70f)
            {
                // 動いている → 隠す
                NextReveal[id] = 0f;
                TownOfHostL.Modules.Net.SnapToBudget.TryStream(() => SnapTo(p, HidePos));
            }
        }
    }

    /// <summary>サイレントキラー本人の画面だけで <paramref name="target"/> を動かす</summary>
    void SnapTo(PlayerControl target, Vector2 position)
    {
        try
        {
            int clientId = Player.GetClientId();
            if (clientId < 0) return;
            var net = target.NetTransform;
            ushort num = (ushort)(net.lastSequenceId + 2);
            if (LastSid.TryGetValue(target.PlayerId, out var last) && !NetHelpers.SidGreaterThan(num, last))
                num = (ushort)(last + 1);
            LastSid[target.PlayerId] = num;

            var writer = AmongUsClient.Instance.StartRpcImmediately(net.NetId, (byte)RpcCalls.SnapTo, SendOption.None, clientId);
            NetHelpers.WriteVector2(position, writer);
            writer.Write(num);
            AmongUsClient.Instance.FinishRpcImmediately(writer);
        }
        catch (Exception ex) { Logger.Exception(ex, nameof(SilentKiller)); }
    }

    void SetLocalVisible(PlayerControl target, bool visible)
    {
        if (LocalVisible.TryGetValue(target.PlayerId, out var now) && now == visible) return;
        LocalVisible[target.PlayerId] = visible;
        target.Visible = visible;
    }

    void RestoreAll()
    {
        if (!AmongUsClient.Instance.AmHost) return;
        foreach (var p in Main.AllPlayerControls)
        {
            if (p.PlayerId == Player.PlayerId) continue;
            if (Player.AmOwner)
            {
                p.Visible = true;
                continue;
            }
            if (RealPos.TryGetValue(p.PlayerId, out var real)) SnapTo(p, real);
        }
        RealPos.Clear();
        StopTimer.Clear();
        NextReveal.Clear();
        LocalVisible.Clear();
        SyncTimer = 0f;
    }
    void Restore(byte id)
    {
        var p = Utils.GetPlayerById(id);
        if (p == null) return;
        if (Player.AmOwner) p.Visible = true;
        if (RealPos.TryGetValue(id, out var real)) SnapTo(p, real);
        NextReveal.Remove(id);
        DeadedPlayers.Add(id);
        StopTimer[id] = 70f;
    }
    public override void OnStartMeeting() => RestoreAll();
    public override void OnDestroy() => RestoreAll();
}
