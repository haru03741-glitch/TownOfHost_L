using System;
using System.Collections.Generic;
using AmongUs.GameOptions;
using HarmonyLib;
using UnityEngine;

namespace TownOfHostL.Core.Modes;

/// <summary>
/// 本編のかくれんぼで、鬼の変身・透明化と、守護天使の護衛の長さと待ち時間をホストが数える。
/// 本編のかくれんぼでは役職の能力の秒数が客の手元で 1 秒に決まり、ホストの設定では変えられない。
/// そこで客が送ってくる要求をホストの側で止める:
/// 戻す要求 (変身を解く・姿を出す) は設定の長さまで待たせてからホストが通し、待ち時間の間の次の要求は通さない。
/// 護衛は守った人と時刻をホストが覚え、その間のキルを本編の「守られて失敗したキル」にする。
/// 客の画面のボタンは本編の 1 秒のまま動くので、待ち時間の間も押せる見た目だが、押しても何も起きない。
/// </summary>
[PatchBundle(PatchBundles.VanillaHideAndSeek)]
public static class VanillaHnsAbilities
{
    private static readonly Dictionary<byte, float> usedAt = new();
    private static readonly Dictionary<byte, float> readyAt = new();
    private static readonly Dictionary<byte, float> guardReadyAt = new();
    private static readonly Dictionary<byte, float> protectedUntil = new();
    private static readonly Dictionary<byte, float> lastBlockedAt = new();
    // 守りに弾かれたキルの知らせ (全員宛て) を、同じ鬼からは 1 秒に 1 回までにする。連打で同じ電文を続けて送らない
    private const float BlockedNoticeInterval = 1f;
    private static readonly HashSet<byte> pendingRevert = new();
    private static readonly HashSet<byte> pendingAppear = new();
    // 待ち時間の間に押した「消える」を取り消して、本人の画面へ「現れる」を返すのを待っている人
    private static readonly HashSet<byte> cancelling = new();
    private static readonly Dictionary<byte, float> lastStrayAppearAt = new();
    // 取り消しの回の番号。保険の遅れた処理が、その後の押し直しの待ちを消さないように比べる
    private static readonly Dictionary<byte, int> cancelSerial = new();
    // 待ち時間の間の透明化を取り消した後、本人の時間切れの「現れる」を待つ長さ。本人の求めは許可から 3〜4.5 秒ほどで届く
    // (溜め + 煙 2 段 + 手元の長さ 1 秒 + 遅れ・2026-12-07 実機)
    private const float CancelFallbackSeconds = 6f;
    // ホストが自分で戻す時は、待たせる処理を通さない
    private static bool hostCall;

    private static float Now => Time.realtimeSinceStartup;
    private static float Duration => Options.VanillaHnsAbilityDuration.GetInt();
    private static float Cooldown => Options.VanillaHnsAbilityCooldown.GetInt();

    private static bool Active
        => AmongUsClient.Instance && AmongUsClient.Instance.AmHost && AmongUsClient.Instance.IsGameStarted
           && GameOptionsManager.Instance != null && GameOptionsManager.Instance.currentGameMode == GameModes.HideNSeek;

    /// <summary>試合の始め (配役の前) に呼ぶ。</summary>
    public static void Reset()
    {
        usedAt.Clear();
        readyAt.Clear();
        guardReadyAt.Clear();
        protectedUntil.Clear();
        lastBlockedAt.Clear();
        pendingRevert.Clear();
        pendingAppear.Clear();
        cancelling.Clear();
        cancelSerial.Clear();
        lastStrayAppearAt.Clear();
    }

    // 能力を使い終えた (戻した) 時。次に使えるのは待ち時間の後
    private static void Finished(byte id)
    {
        usedAt.Remove(id);
        readyAt[id] = Now + Cooldown;
    }

    /// <summary>変身・透明化の最中か。</summary>
    internal static bool InUse(byte id) => usedAt.ContainsKey(id);

    /// <summary>変身の最中なら、すぐ元の姿に戻す。</summary>
    internal static void End(PlayerControl pc)
    {
        byte id = pc.PlayerId;
        if (pc.Data?.Role?.Role != RoleTypes.Shapeshifter || !usedAt.ContainsKey(id)) return;
        pendingRevert.Remove(id);
        Finished(id);
        hostCall = true;
        try { pc.CheckShapeshift(pc, false); }
        finally { hostCall = false; }
    }

    /// <summary>
    /// ペットをかわいがった時 (ホストのみ)。透明化の最中のファントムなら、設定の長さを待たずにその場で姿を出す。
    /// 本人の手元の長さは 1 秒なので、それを過ぎると本人の画面は姿を出す途中で止まり、能力のボタンでは戻れない。
    /// 本編はその間もかわいがりを止めない (PlayerControl.CanPet はファントムの状態を見ない) ので、ペットを戻る口にする
    /// </summary>
    internal static void OnPet(PlayerControl pc)
    {
        if (!Active || !pc || pc.Data?.Role?.Role != RoleTypes.Phantom) return;
        byte id = pc.PlayerId;
        if (!usedAt.ContainsKey(id)) return;
        pendingAppear.Remove(id);
        Finished(id);
        Logger.Info($"{pc.Data.PlayerName}: ペットで姿を出します", nameof(VanillaHnsAbilities));
        hostCall = true;
        try { pc.CheckAppear(true); }
        finally { hostCall = false; }
    }

    /// <summary>守護天使に守られているか。</summary>
    internal static bool IsGuarded(byte id) => protectedUntil.TryGetValue(id, out var t) && Now < t;

    private static bool CanUse(byte id) => !usedAt.ContainsKey(id) && !(readyAt.TryGetValue(id, out var r) && Now < r);

    // 戻す要求を待たせるか。待たせたら、長さが過ぎた時に Tick で通す
    private static bool Hold(byte id, HashSet<byte> pending)
    {
        if (!usedAt.TryGetValue(id, out var t) || Now - t >= Duration) return false;
        if (pending.Add(id)) Logger.Info($"{id}: 戻しを {Duration - (Now - t):0.0} 秒待たせます", nameof(VanillaHnsAbilities));
        return true;
    }

    [HarmonyPatch(typeof(PlayerControl), nameof(PlayerControl.CheckShapeshift))]
    private static class ShapeshiftPatch
    {
        [HarmonyPriority(Priority.First)]
        public static bool Prefix(PlayerControl __instance, [HarmonyArgument(0)] PlayerControl target)
        {
            if (!Active || hostCall || !__instance || !target) return true;
            byte id = __instance.PlayerId;
            if (target == __instance)
            {
                if (Hold(id, pendingRevert))
                {
                    // 客は戻す要求を送ると、ホストの返事 (Shapeshift か RejectShapeshift) が来るまで歩けない
                    // (waitingForShapeshiftResponse を PlayerControl.CanMove が見る)。待たせる間は本人にだけ断りを返して歩けるようにし、
                    // 戻すのは長さが過ぎた時の Release に任せる。断りは印を下ろすだけで、本人の画面の変身は残る。
                    // 待つ間にボタンで戻そうとすると同じ要求がまた来るので、そのたびに返す
                    if (!__instance.AmOwner) SendToSelf(__instance, RpcCalls.RejectShapeshift, null);
                    return false;
                }
                // 変身していない人の戻しは本編に任せ、待ち時間は始めない
                if (usedAt.ContainsKey(id)) Finished(id);
                return true;
            }
            // 変身している間 (客は 1 秒で解けたと思っている) と待ち時間の間の変身は通さない
            if (!CanUse(id))
            {
                __instance.RpcRejectShapeshift();
                return false;
            }
            usedAt[id] = Now;
            return true;
        }
    }

    [HarmonyPatch(typeof(PlayerControl), nameof(PlayerControl.CheckVanish))]
    private static class VanishPatch
    {
        [HarmonyPriority(Priority.First)]
        public static bool Prefix(PlayerControl __instance)
        {
            if (!Active || !__instance) return true;
            byte id = __instance.PlayerId;
            if (!CanUse(id))
            {
                // 押した本人の画面は押した時点で消える途中になり、ホストの許可 (StartVanish) を待っている。
                // 許可が来ないと透明のまま、キルもはしごも使えずに止まるので、本人にだけ消えて戻るを返して画面を戻す
                // (通常モードの PlayerControlCheckVanishPatch と同じ取り消し)。他の人の画面では消えていない。
                // ホスト自身は本編が部屋の外 (公式鯖) を回して CheckVanish を呼ぶので、ここへ来る。電文ではなく手元で同じ処理を通す
                Logger.Info($"{__instance.Data?.PlayerName}: 待ち時間の間の透明化を取り消します", nameof(VanillaHnsAbilities));
                // 本編のかくれんぼでは本人の手元の長さも 1 秒なので、本人が時間切れで「現れる」を求めてくるのと、ここから返す「現れる」が
                // 前後する。先に求めてきたら、その場で動きつきで返す (動きなしで返すと、姿を出す途中の印が残ってキルできない)。
                // ここから返す方も動きつきにする。本人の画面の消える流れ (溜め → 煙 → 透明に描く → 煙 → 印を下ろす) は 1 秒より長く、
                // その途中に動きなしの「現れる」が届くと、後から透明に描き直されて、本人の画面だけ透明のまま残る。
                // 動きつきなら最後に姿と印を下ろす処理が消える流れより後に終わるので、どこに届いても見える姿に落ち着く
                // ここからの「現れる」は、本人の時間切れの求めが来なかった時だけの保険にする。本人の画面のボタンの字 (出現する) と
                // 残り時間の数字は、本人の時間切れ (MakePlayerVisible) でしか戻らないので、先に返すと見えているのに「出現する」のまま残る
                var phantom = __instance;
                cancelling.Add(id);
                int serial = cancelSerial[id] = cancelSerial.GetValueOrDefault(id) + 1;
                if (phantom.AmOwner) phantom.HandleServerVanish();
                else SendToSelf(phantom, RpcCalls.StartVanish, null);
                _ = new LateTask(() =>
                {
                    if (cancelSerial.GetValueOrDefault(id) != serial) return;
                    if (!cancelling.Remove(id) || !phantom || phantom.Data == null || phantom.Data.Disconnected || !Active) return;
                    Logger.Info($"{phantom.Data.PlayerName}: 取り消しの後の「現れる」が来ないので、本人にだけ返します", nameof(VanillaHnsAbilities));
                    AppearToSelf(phantom, true);
                }, CancelFallbackSeconds, "VanillaHnsAbilities.CancelVanish");
                return false;
            }
            usedAt[id] = Now;
            return true;
        }
    }

    [HarmonyPatch(typeof(PlayerControl), nameof(PlayerControl.CheckAppear))]
    private static class AppearPatch
    {
        [HarmonyPriority(Priority.First)]
        public static bool Prefix(PlayerControl __instance)
        {
            if (!Active || hostCall || !__instance) return true;
            byte id = __instance.PlayerId;
            // 待ち時間の間に押した「消える」の後に本人が求めてくる出現は、本人にだけ返す (他の人の画面では消えていない)
            if (cancelling.Remove(id))
            {
                AppearToSelf(__instance, true);
                return false;
            }
            if (!usedAt.ContainsKey(id))
            {
                if (__instance.AmOwner) return true;
                // 本編の客が「現れる」を求めるのは、本人の画面で透明の時だけ (取り消しの後に消える流れが続いた時など)。
                // 他の人の画面では消えていないので全員へは流さないが、捨てると本人の画面が透明のまま止まるので、本人にだけ返す。
                // 続けて送ってきても、返すのは 1 人につき 1 秒に 1 回まで
                if (lastStrayAppearAt.TryGetValue(id, out var last) && Now - last < 1f) return false;
                lastStrayAppearAt[id] = Now;
                Logger.Info($"{__instance.Data?.PlayerName}: 消えていない人の「現れる」を本人にだけ返します", nameof(VanillaHnsAbilities));
                AppearToSelf(__instance, true);
                return false;
            }
            if (Hold(id, pendingAppear)) return false;
            Finished(id);
            return true;
        }
    }

    [HarmonyPatch(typeof(PlayerControl), nameof(PlayerControl.CheckProtect))]
    private static class ProtectPatch
    {
        [HarmonyPriority(Priority.First)]
        public static bool Prefix(PlayerControl __instance, [HarmonyArgument(0)] PlayerControl target)
        {
            if (!Active || !__instance) return true;
            // 本編の守護天使は鬼も守れるが、かくれんぼでは隠れる側だけを守る
            if (!target || target.Data == null || target.Data.IsDead || target.Data.Role == null || target.Data.Role.IsImpostor) return false;
            byte id = __instance.PlayerId;
            if (guardReadyAt.TryGetValue(id, out var r) && Now < r) return false;
            guardReadyAt[id] = Now + Options.VanillaHnsGuardCooldown.GetInt();
            protectedUntil[target.PlayerId] = Now + Options.VanillaHnsGuardDuration.GetInt();
            Logger.Info($"{__instance.Data?.PlayerName} が {target.Data.PlayerName} を守りました", nameof(VanillaHnsAbilities));
            return true;
        }
    }

    // 守られている間のキルは、本編の守られて失敗したキルとして全員に返す
    [HarmonyPatch(typeof(PlayerControl), nameof(PlayerControl.CheckMurder))]
    private static class MurderPatch
    {
        [HarmonyPriority(Priority.First)]
        public static bool Prefix(PlayerControl __instance, [HarmonyArgument(0)] PlayerControl target)
        {
            if (!Active || !__instance || !target || __instance == target) return true;
            if (!protectedUntil.TryGetValue(target.PlayerId, out var until) || Now >= until) return true;
            // キルできない要求 (死んだ人・鬼でない人・死んだ相手・透明化中のファントム) は本編の判定に任せる
            if (__instance.Data == null || __instance.Data.IsDead || __instance.Data.Role == null || !__instance.Data.Role.IsImpostor) return true;
            if (target.Data == null || target.Data.IsDead) return true;
            if (__instance.Data.Role.Role == RoleTypes.Phantom && usedAt.ContainsKey(__instance.PlayerId)) return true;
            if (lastBlockedAt.TryGetValue(__instance.PlayerId, out var last) && Now - last < BlockedNoticeInterval) return false;
            lastBlockedAt[__instance.PlayerId] = Now;
            __instance.RpcMurderPlayer(target, false);
            Logger.Info($"{__instance.Data?.PlayerName} のキルを {target.Data?.PlayerName} の護衛が防ぎました", nameof(VanillaHnsAbilities));
            return false;
        }
    }

    [HarmonyPatch(typeof(PlayerControl), nameof(PlayerControl.FixedUpdate))]
    private static class TickPatch
    {
        public static void Postfix(PlayerControl __instance)
        {
            if (__instance == PlayerControl.LocalPlayer && Active) WatchOwnFading(__instance);
            // 1 フレームに 1 回だけ回す
            if (__instance != PlayerControl.LocalPlayer || (pendingRevert.Count == 0 && pendingAppear.Count == 0 && !usedAt.ContainsKey(__instance.PlayerId)) || !Active) return;
            try
            {
                // ホスト自身の役職は長さが過ぎても戻しを求めてこないので、自分の分は求められたことにする
                var role = __instance.Data?.Role?.Role;
                if (usedAt.ContainsKey(__instance.PlayerId))
                {
                    if (role == RoleTypes.Phantom) pendingAppear.Add(__instance.PlayerId);
                    else if (role == RoleTypes.Shapeshifter) pendingRevert.Add(__instance.PlayerId);
                }
                Release(pendingRevert, pc => pc.CheckShapeshift(pc, true));
                Release(pendingAppear, pc => pc.CheckAppear(true));
            }
            catch (Exception ex) { Logger.Exception(ex, nameof(VanillaHnsAbilities)); }
        }
    }

    // ホスト自身のファントムは、姿を出し終えても「姿を出す途中」(fading) の印が残ることがあり、
    // その間はベント・はしご・ジップライン・昇降台が使えない (PhantomRole.CanUse)。
    // 見えていて、能力を使っていないのに印だけが 2 秒残っていたら下ろす (姿を出す動きは 2 秒より短い。
    // 動きが終わらずに残っていることもあるので、動きの有無では見分けない)
    private static float fadingStuckSince = -1f;
    private const float FadingStuckSeconds = 2f;
    private static void WatchOwnFading(PlayerControl me)
    {
        try
        {
            var phantom = me.Data?.Role?.TryCast<PhantomRole>();
            if (phantom == null || !phantom.fading || phantom.isInvisible || usedAt.ContainsKey(me.PlayerId)
                || cancelling.Contains(me.PlayerId))
            {
                fadingStuckSince = -1f;
                return;
            }
            if (fadingStuckSince < 0f) { fadingStuckSince = Now; return; }
            if (Now - fadingStuckSince < FadingStuckSeconds) return;
            fadingStuckSince = -1f;
            var anims = new System.Text.StringBuilder();
            if (me.currentRoleAnimations != null)
                foreach (var a in me.currentRoleAnimations) if (a) anims.Append(a.effectType).Append(' ');
            Logger.Warn($"{me.Data.PlayerName}: 姿を出し終えたのに fading が残っていたので下ろします (serverApproved={phantom.serverApproved} invisibleAlpha={me.invisibilityAlpha:0.00} 動き=[{anims.ToString().Trim()}])", nameof(VanillaHnsAbilities));
            phantom.SetFading(false);
            me.SetInvisibility(false);
        }
        catch (Exception ex) { Logger.Exception(ex, nameof(VanillaHnsAbilities)); fadingStuckSince = -1f; }
    }

    // 本人の画面だけで姿を出す。ホスト自身は電文でなく手元で同じ処理を通す
    private static void AppearToSelf(PlayerControl pc, bool animate)
    {
        if (pc.AmOwner) pc.HandleServerAppear(animate);
        else SendToSelf(pc, RpcCalls.StartAppear, animate);
    }

    private static void SendToSelf(PlayerControl pc, RpcCalls call, bool? arg)
    {
        if (pc.LacksClient(call.ToString())) return;
        var writer = AmongUsClient.Instance.StartRpcImmediately(pc.NetId, (byte)call, Hazel.SendOption.Reliable, pc.OwnerId);
        if (arg is bool b) writer.Write(b);
        AmongUsClient.Instance.FinishRpcImmediately(writer);
    }

    // 長さが過ぎた戻しを、ホストが本編の判定に通す
    private static void Release(HashSet<byte> pending, Action<PlayerControl> pass)
    {
        if (pending.Count == 0) return;
        foreach (var id in new List<byte>(pending))
        {
            if (usedAt.TryGetValue(id, out var t) && Now - t < Duration) continue;
            pending.Remove(id);
            Finished(id);
            var pc = Players.ById(id);
            if (pc == null || pc.Data == null || pc.Data.Disconnected) continue;
            Logger.Info($"{pc.Data.PlayerName}: 長さが過ぎたので戻します", nameof(VanillaHnsAbilities));
            hostCall = true;
            try { pass(pc); }
            finally { hostCall = false; }
        }
    }
}
