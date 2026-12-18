using System.Collections.Generic;
using HarmonyLib;
using TownOfHostL.Attributes;
using UnityEngine;

namespace TownOfHostL.Modules.Net;

/// <summary>
/// 会議の画面に入れていない客を見つけて、出来事として残す (直しはしない。ログと NetTrace で原因を追えるようにする)。
///
/// 本編の客は会議の画面の間に SnapTo を送らない (歩けず、湧き位置の選択も会議の始まりで閉じる)。
/// 会議が始まってからしばらくたって SnapTo が届いた客は、会議の画面の外で湧き位置の選択や移動を続けている。
/// 2026-12-18 のログでは、画面の戻しの演出の途中に会議が始まった客が、会議の始まりの 1〜2 秒後に湧き位置の SnapTo を送り、
/// 会議の画面に入れず会議のチャットも流れないまま残った。
/// あわせて、画面の戻しの演出中に会議が始まったこと自体も残す (待たせる道を通らずに会議が開いた入口を見つけるため)。
/// </summary>
public static class MeetingPresenceWatch
{
    private const string Tag = nameof(MeetingPresenceWatch);
    // 会議の始まりの直前に送られた SnapTo (死体の合わせ直しの返事など) が遅れて届く分は数えない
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
            // 票の結果の画面からは、会議明けに向けた動きと重なるので数えない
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
