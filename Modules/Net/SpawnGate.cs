using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using TownOfHostL.Attributes;
using UnityEngine;

namespace TownOfHostL.Modules.Net;

/// <remarks>AirShip の会議の後、本人が湧く場所を選んだ合図を待って役職を戻すやり方は TownOfHost-K に倣った。</remarks>
/// 本編は追放の演出の締めで頭数を調べてから湧く場所を選ばせるので、選んだ合図が届いた人はもう暗転しない。
public static class SpawnGate
{
    private const float Earliest = 5f;
    private const float AllCap = 8f;
    private const float EachCap = 18f;
    private const float Step = 0.2f;

    private static readonly HashSet<int> passed = new();
    private static float closedAt = float.PositiveInfinity;
    private static float wrappedAt = float.PositiveInfinity;
    private static float nextAt;
    private static bool allDone;

    [GameModuleInitializer]
    public static void Init()
    {
        passed.Clear();
        closedAt = wrappedAt = float.PositiveInfinity;
        allDone = false;
    }

    public static bool Waiting => Time.realtimeSinceStartup < wrappedAt + EachCap + 1f && !float.IsPositiveInfinity(wrappedAt);

    public static bool HasPassed(int clientId) => passed.Contains(clientId);

    public static void OnMeetingClosed()
    {
        Init();
        if (GameMap.IsAirship) closedAt = Time.realtimeSinceStartup;
    }

    public static void OnWrapUp() => wrappedAt = Time.realtimeSinceStartup;

    private static void Update()
    {
        float now = Time.realtimeSinceStartup;
        if (float.IsPositiveInfinity(wrappedAt) || now < nextAt) return;
        nextAt = now + Step;
        if (!AmongUsClient.Instance || !AmongUsClient.Instance.AmHost || !GameStates.IsInGame)
        {
            wrappedAt = float.PositiveInfinity;
            return;
        }
        if (MeetingHud.Instance)
        {
            Finish();
            return;
        }
        float since = now - wrappedAt;
        bool everyone = Main.AllPlayerControls.All(pc => pc.AmOwner || pc.Data == null || pc.Data.Disconnected || pc.GetClientId() < 0
            || Core.CustomNetObject.Is(pc) || passed.Contains(pc.GetClientId()));
        if (everyone || since >= EachCap)
        {
            if (!everyone) Logger.Warn($"湧く場所を選んだ合図が {EachCap} 秒届かない人がいるので、役職を戻す", nameof(SpawnGate));
            Finish();
            return;
        }
        if (allDone || since < AllCap)
        {
            AntiBlackout.RevertPassed();
            return;
        }
        allDone = true;
        AntiBlackout.RevertFilledCrew(onlyPassed: true);
    }

    private static void Finish()
    {
        wrappedAt = float.PositiveInfinity;
        if (allDone) AntiBlackout.RevertRest();
        else AntiBlackout.RevertFilledCrew();
    }

    [HarmonyPatch(typeof(CustomNetworkTransform), nameof(CustomNetworkTransform.HandleRpc))]
    [TownOfHostL.Core.Modes.PatchBundle(TownOfHostL.Core.Modes.PatchBundles.Standard)]
    private static class SnapToPatch
    {
        public static void Prefix(CustomNetworkTransform __instance, byte callId)
        {
            if (callId != (byte)RpcCalls.SnapTo || !__instance || Time.realtimeSinceStartup < closedAt + Earliest || MeetingHud.Instance) return;
            var pc = __instance.myPlayer;
            if (pc == null || pc.AmOwner || Core.CustomNetObject.Is(pc)) return;
            if (passed.Add(pc.GetClientId())) Logger.Info($"{pc.PlayerId} が湧く場所を選んだ", nameof(SpawnGate));
        }
    }

    [HarmonyPatch(typeof(ModManager), nameof(ModManager.LateUpdate))]
    [TownOfHostL.Core.Modes.PatchBundle(TownOfHostL.Core.Modes.PatchBundles.Standard)]
    private static class DrivePatch
    {
        public static void Postfix() => Update();
    }
}
