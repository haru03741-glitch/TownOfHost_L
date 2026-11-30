using System;
using System.Collections.Generic;
using AmongUs.GameOptions;
using Hazel;
using InnerNet;
using UnityEngine;
using TownOfHostL.Modules;
using TownOfHostL.Roles.Core;
using TownOfHostL.Roles.Core.Interfaces;

namespace TownOfHostL.Roles.Impostor;

/// <summary>
/// サイレントキラー。ほかの人の姿が見えず、キルもできないインポスター。
/// 決めた秒数止まっている人 (とベントの中の人) だけが見え、キルできる。
/// 動いている人は、本人の画面だけで守護天使にして隠す (動き出しと止まった時にだけ役職を送る)。
/// 位置は本物のままなので、隠れている間のベント・はしご・キル (死体の位置) もそのまま正しく映る。
/// 会議の前に全員を生きている時の見え方へ戻す。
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
    readonly Dictionary<byte, Vector2> RealPos = new();
    readonly Dictionary<byte, float> StopTimer = new();
    readonly Dictionary<byte, bool> LocalVisible = new();
    // サイレントキラーの画面で隠している人と、隠す前の見え方 (暗転対策の身代わりのこともある)
    readonly Dictionary<byte, RoleTypes> hidden = new();
    // その人の PlayerInfo を送った時刻。届くと客の手元で生存に戻って見えるので、隠している人は守護天使を送り直す
    static readonly Dictionary<byte, float> infoSentAt = new();
    const float RehideDelay = 0.1f;
    int hideOffset;
    float hideFrom;
    // 1 人宛てに続けて送る役職の本数を抑える
    const float SendsPerSecond = 8f;
    float tokens = SendsPerSecond;
    // 会議明けは、役職の配り直しが済んでから隠し始める
    const float AfterMeetingDelay = 3f;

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

        tokens = Mathf.Min(SendsPerSecond, tokens + Time.fixedDeltaTime * SendsPerSecond);
        bool canHide = Player.AmOwner || (!AntiBlackout.IsRevertPending && !Revive.IsSettling && Time.time >= hideFrom);

        // 1 周で送り切れない人数の時に、後ろの人だけ隠れないことがないよう、始める人をずらす
        var all = System.Linq.Enumerable.ToArray(Main.AllPlayerControls);
        hideOffset++;
        for (int k = 0; k < all.Length; k++)
        {
            var p = all[(k + hideOffset) % all.Length];
            if (p.PlayerId == player.PlayerId) continue;
            byte id = p.PlayerId;
            if (!p.IsAlive() || p.Data == null || p.Data.Disconnected || TempGhost.IsGhost(p))
            {
                // 死ねば本編の幽霊になるので戻さない
                hidden.Remove(id);
                continue;
            }
            if (OptCanSeeNakama.GetBool() && p.GetCustomRole().IsImpostor()) continue;

            var cur = (Vector2)p.transform.position;
            StopTimer.TryGetValue(id, out var timer);
            if (RealPos.TryGetValue(id, out var last) && Vector2.Distance(last, cur) < 0.01f) timer += Time.fixedDeltaTime;
            else timer = 0f;
            RealPos[id] = cur;
            StopTimer[id] = timer;
            bool visible = timer >= StopTime || p.inVent;

            // ホストがサイレントキラーの時は、手元で見せ隠しする
            if (Player.AmOwner)
            {
                SetLocalVisible(p, visible);
                continue;
            }
            // ほかの処理 (暗転対策など) がこの人の役職を送り直していたら、もう見えている
            if (hidden.ContainsKey(id) && RoleView.TryGetOnScreen(Player, p, out var now) && now != RoleTypes.GuardianAngel) hidden.Remove(id);
            if (hidden.ContainsKey(id) && !visible && tokens >= 1f && infoSentAt.TryGetValue(id, out float at) && Time.time - at >= RehideDelay)
            {
                infoSentAt.Remove(id);
                tokens -= 1f;
                RoleView.Send(p, Player, RoleTypes.GuardianAngel, transient: true);
            }
            if (!canHide || visible != hidden.ContainsKey(id) || tokens < 1f) continue;
            tokens -= 1f;
            if (visible) Reveal(p);
            else
            {
                infoSentAt.Remove(id);
                hidden[id] = RoleView.TryGetOnScreen(Player, p, out var before) ? before : RoleView.Living(p, Player);
                RoleView.Send(p, Player, RoleTypes.GuardianAngel, transient: true);
            }
        }
    }

    /// <summary>サイレントキラー本人の画面の <paramref name="target"/> を、隠す前の見え方へ戻す</summary>
    void Reveal(PlayerControl target)
    {
        if (!hidden.Remove(target.PlayerId, out var before)) return;
        RoleView.Send(target, Player, before, transient: true);
    }

    void SetLocalVisible(PlayerControl target, bool visible)
    {
        if (LocalVisible.TryGetValue(target.PlayerId, out var now) && now == visible) return;
        LocalVisible[target.PlayerId] = visible;
        // ベントの中の姿は本編に任せる
        if (!target.inVent) target.Visible = visible;
    }

    void RestoreAll()
    {
        if (!AmongUsClient.Instance.AmHost) return;
        var back = new List<PlayerControl>();
        foreach (var p in Main.AllPlayerControls)
        {
            if (p.PlayerId == Player.PlayerId || !p.IsAlive()) continue;
            if (Player.AmOwner) p.Visible = !p.inVent;
            else if (hidden.ContainsKey(p.PlayerId) && (!RoleView.TryGetOnScreen(Player, p, out var now) || now == RoleTypes.GuardianAngel)) back.Add(p);
        }
        int clientId = Player.GetClientId();
        // 大勢を一度に戻すので、1 つのパケットに束ねる (懐中電灯の点け直しの最中は、後回しにする送り方へ任せる)
        if (back.Count > 1 && clientId >= 0 && !GameEndChecker.BlocksRoleSend && !Flashlight.IsHolding(Player.PlayerId))
        {
            var sender = CustomRpcSender.Create("SilentKiller.RestoreAll", Hazel.SendOption.Reliable);
            sender.StartMessage(clientId);
            foreach (var p in back) sender.WriteSetRole(p, Player, hidden[p.PlayerId], transient: true);
            sender.EndMessage();
            sender.SendMessage();
        }
        else foreach (var p in back) Reveal(p);
        hidden.Clear();
        RealPos.Clear();
        StopTimer.Clear();
        LocalVisible.Clear();
    }
    [Attributes.GameModuleInitializer]
    public static void Init()
    {
        infoSentAt.Clear();
        active = 0;
    }
    public override void Add() => active++;
    // この役職がいない試合では、送り出しごとの記録をしない
    static int active;

    [HarmonyLib.HarmonyPatch(typeof(NetworkedPlayerInfo), nameof(NetworkedPlayerInfo.Serialize))]
    static class InfoSentPatch
    {
        public static void Postfix(NetworkedPlayerInfo __instance, bool __result)
        {
            if (active > 0 && __result) infoSentAt[__instance.PlayerId] = Time.time;
        }
    }

    public override void OnReportDeadBody(PlayerControl reporter, NetworkedPlayerInfo target) => RestoreAll();
    public override void AfterMeetingTasks() => hideFrom = Time.time + AfterMeetingDelay;
    public override void OnSpawn(bool initialState = false) => hideFrom = Time.time + AfterMeetingDelay;
    public override void OnStartMeeting() => RestoreAll();
    public override void OnDestroy() => RestoreAll();
}
