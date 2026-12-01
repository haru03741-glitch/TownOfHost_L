using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using Hazel;
using UnityEngine;

using static TownOfHostL.Translator;

namespace TownOfHostL.Core.Modes;

/// <summary>
/// 本編のかくれんぼの「鬼の本気」。鬼がペットをかわいがると、1 試合に 1 回だけ、その鬼の画面だけが後半戦になる
/// (隠れる側の位置の印とマップが出て、足が後半戦の速さになる)。代わりに残り時間が減る。
/// 後半戦かどうかは客の手元の残り時間で決まるので、その鬼にだけ「残り 0」を送る。その間は全員宛ての時計を止め、1 人ずつ送り分ける。
/// 切れた後は時計を戻す。赤い画面は客の手元に残り、戻せない。
/// </summary>
[PatchBundle(PatchBundles.VanillaHideAndSeek)]
public static class VanillaHnsFury
{
    private const float SendInterval = 1f;
    // 本気でない人の時計は手元でも進むので、ずれを直す程度に送る
    private const float OthersInterval = 4f;

    private static readonly HashSet<byte> used = new();
    private static readonly Dictionary<byte, float> until = new();
    private static float nextSend, nextOthers;

    private static float Now => Time.realtimeSinceStartup;
    public static bool Enabled => Options.VanillaHnsFury.GetBool();

    internal static void Reset()
    {
        used.Clear();
        until.Clear();
    }

    /// <summary>ペットをかわいがった時 (ホストのみ)。</summary>
    internal static void OnPet(PlayerControl pc)
    {
        if (!Enabled || !VanillaHnsRoleSwap.IsSeeker(pc) || used.Contains(pc.PlayerId)) return;
        if (!GameManager.Instance || !GameManager.Instance.GameHasStarted) return;
        if (GameManager.Instance.LogicFlow?.TryCast<LogicGameFlowHnS>() is not { } flow || flow.IsFinalCountdown) return;
        float cost = Options.VanillaHnsFuryCost.GetInt();
        // 残り時間を使い切る時は、そのまま本当の後半戦になってしまうので使えない
        if (flow.currentHideTime <= cost + 1f)
        {
            VanillaHnsIntroNotice.ShowOwn(pc, GetString("VanillaHns.FuryTooLate"), 3f);
            return;
        }
        used.Add(pc.PlayerId);
        if (cost > 0f) flow.AdjustEscapeTimer(cost, false);
        until[pc.PlayerId] = Now + Options.VanillaHnsFuryDuration.GetInt();
        nextSend = nextOthers = 0f;
        VanillaHnsIntroNotice.ShowOwn(pc, GetString("VanillaHns.FuryOn"), 4f);
        Logger.Info($"{pc.Data.PlayerName} が本気を出した (残り {flow.currentHideTime:0.0})", nameof(VanillaHnsFury));
    }

    internal static void Tick(LogicGameFlowHnS flow)
    {
        if (until.Count == 0) return;
        // 本当の後半戦に入ったら、全員同じ時計に戻す
        if (flow.IsFinalCountdown)
        {
            until.Clear();
            flow.SetDirty();
            return;
        }
        foreach (var (id, t) in until.ToArray())
        {
            var pc = Players.ById(id);
            bool seeker = pc && VanillaHnsRoleSwap.IsSeeker(pc) && !pc.Data.IsDead;
            if (seeker && Now < t) continue;
            until.Remove(id);
            if (seeker) VanillaHnsIntroNotice.ShowOwn(pc, GetString("VanillaHns.FuryOff"), 3f);
            nextSend = nextOthers = 0f;
        }
        if (until.Count == 0)
        {
            flow.SetDirty();
            return;
        }
        if (Now < nextSend) return;
        nextSend = Now + SendInterval;
        bool others = Now >= nextOthers;
        if (others) nextOthers = Now + OthersInterval;
        foreach (var pc in Players.All)
        {
            if (pc.AmOwner || pc.Data == null || pc.Data.Disconnected) continue;
            if (until.TryGetValue(pc.PlayerId, out var t)) SendClock(pc, -0.01f, Math.Min(t - Now, flow.totalFinalHideTime));
            else if (others) SendClock(pc, flow.currentHideTime, flow.currentFinalHideTime);
        }
    }

    private static void SendClock(PlayerControl pc, float hide, float final)
    {
        var gm = GameManager.Instance;
        int index = -1;
        for (int i = 0; i < gm.LogicComponents.Count; i++)
            if (gm.LogicComponents[i].TryCast<LogicGameFlowHnS>() != null) index = i;
        if (index < 0) return;
        var msg = MessageWriter.Get(SendOption.Reliable);
        msg.StartMessage(6);
        msg.Write(AmongUsClient.Instance.GameId);
        msg.WritePacked(pc.OwnerId);
        msg.StartMessage(1);
        msg.WritePacked(gm.NetId);
        msg.StartMessage((byte)index);
        msg.Write(hide);
        msg.Write(final);
        msg.EndMessage();
        msg.EndMessage();
        msg.EndMessage();
        AmongUsClient.Instance.SendOrDisconnect(msg);
        msg.Recycle();
    }

    // 本編は部品が「送らない」と返しても区画を閉じて送り、客が続きを読み違える。部品の Serialize は止めず、送る前に印を下ろす
    [HarmonyPatch(typeof(GameManager), nameof(GameManager.Serialize))]
    private static class SerializePatch
    {
        public static void Prefix(GameManager __instance, [HarmonyArgument(1)] bool initialState)
        {
            if (!initialState && until.Count > 0 && __instance.LogicFlow?.TryCast<LogicGameFlowHnS>() is { } flow) flow.IsDirty = false;
        }
    }

    // ホスト自身の本気。ホストの時計は本物なので、マップだけを開けるようにする
    [HarmonyPatch(typeof(LogicGameFlowHnS), nameof(LogicGameFlowHnS.SeekerAdminMapEnabled))]
    private static class HostMapPatch
    {
        public static void Postfix([HarmonyArgument(0)] PlayerControl player, ref bool __result)
        {
            if (until.Count > 0 && player && player.AmOwner && until.ContainsKey(player.PlayerId)) __result = true;
        }
    }
}
