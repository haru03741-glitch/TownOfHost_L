using System.Collections.Generic;
using HarmonyLib;
using TownOfHostL.Attributes;
using UnityEngine;

namespace TownOfHostL.Modules.Net;

public static class MeetingPresenceWatch
{
    private const string Tag = nameof(MeetingPresenceWatch);
    private const float GraceSeconds = 1.5f;

    private static float meetingAt = float.PositiveInfinity;
    private static readonly HashSet<byte> reported = new();

    [GameModuleInitializer]
    public static void Init()
    {
        meetingAt = float.PositiveInfinity;
        reported.Clear();
    }

    [HarmonyPatch(typeof(MeetingHud), nameof(MeetingHud.Start))]
    [TownOfHostL.Core.Modes.PatchBundle(TownOfHostL.Core.Modes.PatchBundles.Standard)]
    private static class MeetingStartPatch
    {
        public static void Postfix()
        {
            if (!AmongUsClient.Instance || !AmongUsClient.Instance.AmHost) return;
            meetingAt = Time.realtimeSinceStartup;
            reported.Clear();
            if (ScreenRescue.InCutscene)
                Incidents.Add(Incidents.Kind.Blackout, Translator.GetString("Incident.MeetingOverRescue"));
        }
    }

    [HarmonyPatch(typeof(CustomNetworkTransform), nameof(CustomNetworkTransform.HandleRpc))]
    [TownOfHostL.Core.Modes.PatchBundle(TownOfHostL.Core.Modes.PatchBundles.Standard)]
    private static class SnapToPatch
    {
        public static void Prefix(CustomNetworkTransform __instance, byte callId)
        {
            if (callId != (byte)RpcCalls.SnapTo || !__instance) return;
            if (!AmongUsClient.Instance || !AmongUsClient.Instance.AmHost || !MeetingHud.Instance) return;
            if (MeetingHud.Instance.state is MeetingHud.MeetingStates.Results or MeetingHud.MeetingStates.Proceeding) return;
            float since = Time.realtimeSinceStartup - meetingAt;
            if (since < GraceSeconds) return;
            var pc = __instance.myPlayer;
            if (pc == null || pc.AmOwner || pc.Data == null || pc.Data.Disconnected) return;
            if (TownOfHostL.Core.CustomNetObject.Is(pc) || MeetingEscape.HasEscaped(pc.PlayerId)) return;
            if (!reported.Add(pc.PlayerId)) return;
            Incidents.Add(Incidents.Kind.Blackout, string.Format(Translator.GetString("Incident.OutOfMeeting"), pc.GetRealName(), since.ToString("0.0")));
        }
    }
}
