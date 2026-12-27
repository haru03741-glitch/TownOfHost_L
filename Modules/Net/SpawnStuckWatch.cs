using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using TownOfHostL.Attributes;
using UnityEngine;

namespace TownOfHostL.Modules.Net;

/// 選ぶ画面まで進めずに止まっている。2026-12-06 のログでは、続けて 3 試合、客の全員が湧けないまま暗転した。
public static class SpawnStuckWatch
{
    // 選ぶ時間だけで 10 秒ある。読み込みの遅い人を早く戻すと、湧き選びの途中に追放の演出が重なって暗転する
    private const float StuckAfterIntro = 32f;
    private const float StuckAfterMeeting = 20f;
    private static bool first = true;
    private static float StuckSeconds => first ? StuckAfterIntro : StuckAfterMeeting;
    private const float RescueSeconds = 14f;
    private static float rescuedAt = float.NegativeInfinity;

    public static bool Rescuing => Time.realtimeSinceStartup - rescuedAt < RescueSeconds;

    private static float phaseAt = float.PositiveInfinity;
    private static readonly HashSet<byte> rescued = new();

    [GameModuleInitializer]
    public static void Init()
    {
        first = true;
        phaseAt = float.PositiveInfinity;
        rescuedAt = float.NegativeInfinity;
        rescued.Clear();
    }

    public static void Begin()
    {
        phaseAt = Time.realtimeSinceStartup;
        first = MeetingStates.FirstMeeting;
        rescued.Clear();
    }

    public static void End() => phaseAt = float.PositiveInfinity;

    private static void Update()
    {
        if (float.IsPositiveInfinity(phaseAt)) return;
        var client = AmongUsClient.Instance;
        if (!client || !client.AmHost || !GameStates.IsInGame || !GameMap.IsAirship) return;
        if (Time.realtimeSinceStartup - phaseAt < StuckSeconds) return;
        if (!GameStates.IsInTask || MeetingHud.Instance || ExileController.Instance) return;
        if (MeetingStates.MeetingCalled) return;

        var firstTp = RandomSpawn.CustomNetworkTransformPatch.FirstTP;
        var stuck = Main.AllAlivePlayerControls
            .Where(pc => pc != null && !pc.AmOwner && pc.Data != null && !pc.Data.Disconnected
                && !rescued.Contains(pc.PlayerId) && !pc.GetCustomRole().IsSpectator()
                && !TownOfHostL.Core.CustomNetObject.Is(pc)
                && firstTp.TryGetValue(pc.PlayerId, out var waiting) && waiting)
            .ToList();
        phaseAt = float.PositiveInfinity;
        if (stuck.Count == 0) return;
        foreach (var pc in stuck)
        {
            rescued.Add(pc.PlayerId);
            IntroSelfRole.ReleaseOne(pc.PlayerId);
        }
        Logger.Warn($"湧き位置を選べないまま {StuckSeconds} 秒たった人を戻す: {string.Join(", ", stuck.Select(pc => pc.GetRealName()))}", "SpawnStuckWatch");
        Incidents.Add(Incidents.Kind.Blackout, string.Format(Translator.GetString("Incident.SpawnStuck"), string.Join(", ", stuck.Select(pc => pc.GetRealName())), StuckSeconds));
        int n = ScreenRescue.AutoRescue(stuck);
        if (n > 0) rescuedAt = Time.realtimeSinceStartup + (n - 1) * ScreenRescue.AutoRescueGap;
    }

    [HarmonyPatch(typeof(ModManager), nameof(ModManager.LateUpdate))]
    [TownOfHostL.Core.Modes.PatchBundle(TownOfHostL.Core.Modes.PatchBundles.Standard)]
    private static class DrivePatch
    {
        public static void Postfix() => Update();
    }
}
