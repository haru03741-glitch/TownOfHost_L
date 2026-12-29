using System.Linq;
using System.Collections.Generic;
using HarmonyLib;
using TownOfHostL.Roles.Core;

namespace TownOfHostL;

public partial class ReportDeadBodyPatch
{
    public static bool ForceReport;
    static (string info, string color)? meetingInfo;
    public static (string info, string color)? BannerInfo;
    static int exReportWaited;
    public static Dictionary<byte, (float time, RoleBase.DontReportReason reason)> DontReport = new();

    [Attributes.GameModuleInitializer]
    public static void InitRoleReport()
    {
        ForceReport = false;
        meetingInfo = null;
        BannerInfo = null;
        exReportWaited = 0;
        DontReport.Clear();
    }

    static bool RoleCancelsReport(PlayerControl reporter, NetworkedPlayerInfo target)
    {
        if (target != null && Modules.Tuning.BlocksReport(reporter)) return true;
        foreach (var role in Modules.RoleMerge.All)
        {
            var reason = RoleBase.DontReportReason.None;
            bool cancels;
            try { cancels = role.CancelReportDeadBody(reporter, target, ref reason); }
            catch (System.Exception ex) { Logger.Exception(ex, "CancelReportDeadBody"); cancels = false; }
            if (cancels)
            {
                Logger.Info($"{reporter.GetNameWithRole().RemoveHtmlTags()} の通報を {role.Player.GetNameWithRole().RemoveHtmlTags()} が取り消し ({reason})", "ReportDeadBody");
                DontReport[reporter.PlayerId] = (0f, reason);
                Utils.NotifyRoles(SpecifySeer: reporter);
                _ = new LateTask(() =>
                {
                    DontReport.Remove(reporter.PlayerId);
                    Utils.NotifyRoles(SpecifySeer: reporter);
                }, 5f, "DontReport");
                return true;
            }
        }
        return false;
    }

    public static void ExReportDeadBody(PlayerControl reporter, NetworkedPlayerInfo target = null, bool? Cancelcheck = true, string Meetinginfo = "", string colorcode = "#000000")
    {
        if (!AmongUsClient.Instance.AmHost) return;
        // 追放の画面の途中に会議を始めると暗転のまま進めなくなるので、終わるまで待つ
        if (ExileController.Instance != null)
        {
            if (exReportWaited >= 40) { exReportWaited = 0; Logger.Warn("追放の画面が終わらないので、会議を開くのをやめました", "ExReportDeadBody"); return; }
            exReportWaited++;
            _ = new LateTask(() => ExReportDeadBody(reporter, target, Cancelcheck, Meetinginfo, colorcode), 0.5f, "ExReportDeadBody.WaitExile");
            return;
        }
        exReportWaited = 0;
        if (CustomWinnerHolder.WinnerTeam is not CustomWinner.Default) return;
        if (reporter == null) { Logger.Error("通報者が null", "ExReportDeadBody"); return; }
        Logger.Info($"{reporter.GetNameWithRole().RemoveHtmlTags()} => {target?.Object?.GetNameWithRole()?.RemoveHtmlTags() ?? "null"}", "ExReportDeadBody");
        if (GameStates.IsMeeting || GameStates.IsLobby) return;
        var State = PlayerState.GetByPlayerId(reporter.PlayerId);
        if (State.NumberOfRemainingButtons <= 0 && target is null && Cancelcheck is not false) return;

        if (target is null && SabotageBlocksMeeting) { Logger.Info("サボタージュの間なので、会議を開きません", "ExReportDeadBody"); return; }

        GameStates.CalledMeeting = true;
        if (!string.IsNullOrEmpty(Meetinginfo)) meetingInfo = BannerInfo = (Meetinginfo, colorcode);
        ForceReport = Cancelcheck is false;
        reporter.ReportDeadBody(target);
        ForceReport = false;
        if (!MeetingStates.MeetingCalled && !GameStates.IsMeeting && !TownOfHostL.Modules.Revive.HasHeldReport
            && target?.PlayerId != reporter.PlayerId)
        {
            ClearCalledMeeting();
        }
    }

    public static bool SabotageBlocksMeeting
    {
        get
        {
            if (PlayerControl.LocalPlayer == null) return false;
            foreach (var task in PlayerControl.LocalPlayer.myTasks) if (task != null && PlayerTask.TaskIsEmergency(task)) return true;
            return false;
        }
    }

    public static void ClearCalledMeeting()
    {
        GameStates.CalledMeeting = false;
        meetingInfo = null;
        BannerInfo = null;
    }

    [HarmonyPatch(typeof(MeetingHud), nameof(MeetingHud.Start))]
    [TownOfHostL.Core.Modes.PatchBundle(TownOfHostL.Core.Modes.PatchBundles.Standard)]
    class MeetingInfoPatch
    {
        public static void Postfix()
        {
            if (!AmongUsClient.Instance.AmHost || meetingInfo is not { } data) return;
            meetingInfo = null;
            _ = new LateTask(() =>
            {
                var title = Translator.GetString(data.info);
                Utils.SendMessage(Utils.ColorString(StringHelper.CodeColor(data.color), title));
            }, 3f, "MeetingInfo");
        }
    }

    [HarmonyPatch(typeof(MeetingHud), nameof(MeetingHud.OnDestroy))]
    [TownOfHostL.Core.Modes.PatchBundle(TownOfHostL.Core.Modes.PatchBundles.Standard)]
    class BannerInfoClearPatch
    {
        public static void Postfix() => BannerInfo = null;
    }
}
