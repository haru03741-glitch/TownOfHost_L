using System;
using HarmonyLib;

namespace TownOfHostL.Patches;

// 試合開始時、本編のホストは客のマップ読み込み完了を 10 秒 (Airship/Fungle は 15 秒) しか待たず、
// 間に合わない客を ClientTimeout で切断する。スマホなど読み込みの遅い端末は 12 秒以上かかることがあり、
// 開始と同時に落とされる。本編の処理はそのまま使い、待ちの起点 (_start) を寄せ続けて待ちを延ばす。
// 全員の読み込みが終われば本編がすぐに先へ進むので、速い部屋は待たない。
//
// 延ばせる長さには、ホストの外に 2 つの期限がある (本編 2026.12.1 の機械語と公式鯖の実測で確認):
// - 読み込みの済んだ客は、自分が Ready を送ってから 15 秒 (Airship/Fungle は 20 秒) のうちに全員の Ready と
//   自分の配役が揃わないと、自分から抜ける (AmongUsClient.CoStartGameClient の timeOut → CoWaitForDisconnect)。
//   これを過ぎてから配っても、待っていた客はもういない。
// - 公式鯖は StartGame から約 28 秒を過ぎて届いた開始のデータを Hacking としてホストを切る。
//   遅い客を待ち切ってから配役を送ると、部屋ごと消える。
// そこで延ばすのは「最初に Ready になった客の期限の 3 秒前」と「開始から 24 秒」のどちらにも届かない間だけにする。
// 本編の上限より短くはしない (本編の待ちはそのまま残る)。
//
// 本編の更新でコルーチンの型名 (_CoStartGameHost_d__NN) が変わった時はビルドが通らなくなるので、ここを直す。
// かくれんぼの開始も同じ待ちを通るので、本編のかくれんぼの間も当てる
[TownOfHostL.Core.Modes.PatchBundle(TownOfHostL.Core.Modes.PatchBundles.Core)]
[HarmonyPatch(typeof(AmongUsClient._CoStartGameHost_d__28), nameof(AmongUsClient._CoStartGameHost_d__28.MoveNext))]
static class StartGameLoadWaitPatch
{
    const double WaitSeconds = 25;
    const double WaitSecondsLargeMap = 30;
    // 本編の客の待ち (Ready の後)
    const double ClientWaitSeconds = 15;
    const double ClientWaitSecondsLargeMap = 20;
    // 客の期限の何秒前で待ちをやめるか (ホストに Ready が届くまでの遅れと、配役を送り切るまでの分)
    const double ClientMarginSeconds = 3;
    // StartGame から何秒で待ちをやめるか (公式鯖の約 28 秒から、配役を送り切るまでの分を引いた値)
    const double ServerDeadlineSeconds = 24;

    static long lastWrittenTicks;
    static Il2CppSystem.DateTime realStart;
    static bool loggedOverVanilla;
    static bool loggedCutoff;
    static bool sawWaitStep;
    static DateTime firstReadyAt;
    // StartGame を受けて開始の処理に入った時刻 (公式鯖の約 28 秒の起点)。試合の寿命の記録に頼らず自分で取る
    static DateTime startGameAt;

    [HarmonyPatch(typeof(AmongUsClient), nameof(AmongUsClient.CoStartGame))]
    [TownOfHostL.Core.Modes.PatchBundle(TownOfHostL.Core.Modes.PatchBundles.Core)]
    static class StartGameAtPatch
    {
        [HarmonyPriority(Priority.First)]
        static void Prefix() => startGameAt = DateTime.Now;
    }

    static void Prefix(AmongUsClient._CoStartGameHost_d__28 __instance)
    {
        try
        {
            var start = __instance._start_5__2;
            if (start.Ticks == 0) return; // まだ待ちに入っていない

            // 本編が書いた起点 (= 自分が最後に書いた値でも、覚えている起点でもない値) を見たら新しい待ちとして覚え直す。
            // コルーチンのアドレスは次の試合で使い回されることがあるので、アドレスでは判定しない。
            if (start.Ticks != lastWrittenTicks && start.Ticks != realStart.Ticks)
            {
                realStart = start;
                loggedOverVanilla = false;
                loggedCutoff = false;
                firstReadyAt = default;
                sawWaitStep = false;
                Logger.Info("プレイヤーの読み込み待ちを開始", "StartGameLoadWait");
            }

            var now = Il2CppSystem.DateTime.Now;
            var nowManaged = DateTime.Now;
            double elapsed = (now.Ticks - realStart.Ticks) / (double)TimeSpan.TicksPerSecond;
            bool largeMap = (byte)GameMap.Current is 4 or 5;
            double vanillaLimit = largeMap ? 15 : 10;
            double limit = largeMap ? WaitSecondsLargeMap : WaitSeconds;

            if (firstReadyAt == default && AnyGuestReady())
            {
                // 待ちに入った最初の一歩で既に Ready の客は、ホストの読み込みの間に Ready を送っている。
                // いつ送ったかは分からないので、いちばん早い開始の時刻を Ready とみなす (延長が短くなる側に倒す)
                firstReadyAt = !sawWaitStep && startGameAt != default ? startGameAt : nowManaged;
            }
            sawWaitStep = true;

            string cutoffReason = null;
            if (elapsed >= limit) cutoffReason = $"上限 {limit} 秒";
            else if (startGameAt != default
                && (nowManaged - startGameAt).TotalSeconds >= ServerDeadlineSeconds)
                cutoffReason = $"開始から {ServerDeadlineSeconds} 秒";
            else if (firstReadyAt != default
                && (nowManaged - firstReadyAt).TotalSeconds >= (largeMap ? ClientWaitSecondsLargeMap : ClientWaitSeconds) - ClientMarginSeconds)
                cutoffReason = "読み込みの済んだプレイヤーが抜ける前";

            if (!loggedOverVanilla && elapsed >= vanillaLimit && cutoffReason == null)
            {
                loggedOverVanilla = true;
                Logger.Info($"本編の上限を超えて待機中 ({elapsed:F1}秒 / 上限 {limit}秒)", "StartGameLoadWait");
                Logger.Info($"読み込みがまだの人: {Modules.Net.NetTrace.NotReady()}", "StartGameLoadWait");
            }
            if (cutoffReason != null && !loggedCutoff)
            {
                loggedCutoff = true;
                Logger.Info($"待ちの延長をやめる ({cutoffReason}・{elapsed:F1}秒)", "StartGameLoadWait");
                Logger.Warn($"待ちをやめた時に読み込みがまだの人: {Modules.Net.NetTrace.NotReady()}", "StartGameLoadWait");
                Modules.Net.NetTrace.Dump("開始の読み込みを待ち切れなかった");
            }
            // 延ばす間は本編から見た経過を 0 に保ち、やめたら本当の起点に戻して本編に切断させる
            var next = cutoffReason == null ? now : realStart;
            lastWrittenTicks = next.Ticks;
            __instance._start_5__2 = next;
        }
        catch (Exception ex)
        {
            Logger.Exception(ex, "StartGameLoadWait");
        }
    }

    static bool AnyGuestReady()
    {
        var client = AmongUsClient.Instance;
        if (client == null) return false;
        var clients = client.allClients;
        if (clients == null) return false;
        int hostId = client.ClientId;
        for (int i = 0; i < clients.Count; i++)
        {
            var cd = clients[i];
            if (cd != null && cd.Id != hostId && cd.IsReady) return true;
        }
        return false;
    }
}
