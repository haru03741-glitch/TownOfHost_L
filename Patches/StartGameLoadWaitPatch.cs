using System;
using HarmonyLib;

namespace TownOfHostL.Patches;

[TownOfHostL.Core.Modes.PatchBundle(TownOfHostL.Core.Modes.PatchBundles.Core)]
[HarmonyPatch(typeof(AmongUsClient._CoStartGameHost_d__28), nameof(AmongUsClient._CoStartGameHost_d__28.MoveNext))]
static class StartGameLoadWaitPatch
{
    const double WaitSeconds = 25;
    const double WaitSecondsLargeMap = 30;
    const double ClientWaitSeconds = 15;
    const double ClientWaitSecondsLargeMap = 20;
    const double ClientMarginSeconds = 3;
    const double ServerDeadlineSeconds = 24;

    static long lastWrittenTicks;
    static Il2CppSystem.DateTime realStart;
    static bool loggedOverVanilla;
    static bool loggedCutoff;
    static bool sawWaitStep;
    static DateTime firstReadyAt;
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
            if (start.Ticks == 0) return;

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
