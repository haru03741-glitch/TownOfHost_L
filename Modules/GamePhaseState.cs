using HarmonyLib;
using TownOfHostL.Roles.Core;
using TownOfHostL.Attributes;

namespace TownOfHostL;

public static partial class GameStates
{
    public static bool CalledMeeting;
    public static bool ExiledAnimate;
    public static bool Intro;

    /// 会議の呼び出しから、追放の演出の後に暗転対策が客の画面の役職を戻し終えるまで (ホストのみ)。
    public static bool InMeetingWindow
        => CalledMeeting || ExiledAnimate || MeetingHud.Instance || ExileController.Instance
        || AntiBlackout.IsCached || AntiBlackout.IsRevertPending;

    /// 通報を受けてから暗転対策の戻し (追放の締めの 2 秒後) までの間か。InMeetingWindow から、戻しの後の追放の演出の残り (ExiledAnimate だけが立っている間) を除いた物。
    public static bool InMeetingUntilRevert
        => MeetingHud.Instance || ExileController.Instance || MeetingStates.MeetingCalled
        || AntiBlackout.IsCached || AntiBlackout.IsRevertPending;

    public static bool InMeetingUntilWrapUp
        => MeetingHud.Instance || MeetingStates.MeetingCalled || ExileController.Instance || AntiBlackout.IsCached;

    [GameModuleInitializer]
    public static void InitPhaseFlags()
    {
        CalledMeeting = false;
        ExiledAnimate = false;
        Intro = false;
    }
}

public partial class Main
{
    public static float LagTime = 0.2f;
}

public static partial class CustomWinnerHolder
{
    public static int WinPriority = -1;

    public static bool ResetAndSetAndChWinner(CustomWinner winner, byte playerId, bool AddWin = true, CustomRoles hantrole = CustomRoles.NotAssigned)
    {
        if (GameEndChecker.EndingStarted) return false;
        GameStates.CalledMeeting = false;
        var said = winner;
        if (!Modules.RoleMoves.TryTranslate(ref winner)) return false;
        var priority = System.Math.Max(0, hantrole is CustomRoles.NotAssigned ? TownOfHostL.WinPriority.Of(said) : TownOfHostL.WinPriority.OfRole(hantrole));
        if (WinPriority < priority)
        {
            if (WinnerTeam is not CustomWinner.Default and not CustomWinner.Draw)
                Utils.AddGameLog("Winner", $"{Utils.GetRoleColorAndName((CustomRoles)WinnerTeam)} => {Utils.GetRoleColorAndName((CustomRoles)winner)}");
            Reset();
            WinPriority = priority;
            WinnerTeam = winner;
            winners.Add(winner);
            if (playerId is byte.MaxValue) return true;
            WinnerIds.Add(playerId);
            return true;
        }
        if (WinPriority == priority && AddWin)
        {
            Utils.AddGameLog("AddWinner", $"AddWin:{Utils.GetRoleColorAndName((CustomRoles)winner)}");
            AdditionalWinnerRoles.Add((CustomRoles)winner);
            winners.Add(winner);
            if (playerId is byte.MaxValue) return true;
            WinnerIds.Add(playerId);
            CantWinPlayerIds.Remove(playerId);
            return true;
        }
        return false;
    }
}

[HarmonyPatch(typeof(PlayerControl), nameof(PlayerControl.StartMeeting))]
[TownOfHostL.Core.Modes.PatchBundle(TownOfHostL.Core.Modes.PatchBundles.Core)]
class CalledMeetingStatePatch
{
    public static void Prefix() { if (AmongUsClient.Instance.AmHost) GameStates.CalledMeeting = true; }
}
[HarmonyPatch(typeof(MeetingHud), nameof(MeetingHud.Start))]
[TownOfHostL.Core.Modes.PatchBundle(TownOfHostL.Core.Modes.PatchBundles.Core)]
class MeetingStartStatePatch
{
    public static void Prefix()
    {
        GameStates.ExiledAnimate = false;
        if (!TownOfHostL.Core.Modes.PatchBundleSet.StandardLive) return;
        SpawnState.SetAll(false);
        AirshipExileWrapUpStatePatch.Arm();
    }
}
[HarmonyPatch(typeof(MeetingHud), nameof(MeetingHud.VotingComplete))]
[TownOfHostL.Core.Modes.PatchBundle(TownOfHostL.Core.Modes.PatchBundles.Core)]
class VotingCompleteStatePatch
{
    public static void Postfix() => GameStates.ExiledAnimate = true;
}
[HarmonyPatch(typeof(ExileController), nameof(ExileController.WrapUp))]
[TownOfHostL.Core.Modes.PatchBundle(TownOfHostL.Core.Modes.PatchBundles.Core)]
class ExileWrapUpStatePatch
{
    [HarmonyPriority(Priority.First)]
    public static void Postfix()
    {
        GameStates.CalledMeeting = false;
        _ = new LateTask(() => GameStates.ExiledAnimate = false, 3f + Main.LagTime, "Tuihoufin");
        if (!TownOfHostL.Core.Modes.PatchBundleSet.StandardLive) return;
        SpawnState.SetAll(true);
        RoleHooks.OnExileWrapUp(false);
    }
}
[HarmonyPatch(typeof(AirshipExileController), nameof(AirshipExileController.WrapUpAndSpawn))]
[TownOfHostL.Core.Modes.PatchBundle(TownOfHostL.Core.Modes.PatchBundles.Core)]
class AirshipExileWrapUpStatePatch
{
    static bool armed;
    public static void Arm() => armed = true;
    public static void Postfix() => Run();
    public static void Run()
    {
        if (!armed) return;
        armed = false;
        GameStates.CalledMeeting = false;
        _ = new LateTask(() => GameStates.ExiledAnimate = false, 3f + Main.LagTime, "Tuihoufin");
        if (!TownOfHostL.Core.Modes.PatchBundleSet.StandardLive) return;
        SpawnState.SetAll(true);
        RoleHooks.OnExileWrapUp(true);
    }
}
[HarmonyPatch(typeof(IntroCutscene), nameof(IntroCutscene.CoBegin))]
[TownOfHostL.Core.Modes.PatchBundle(TownOfHostL.Core.Modes.PatchBundles.Core)]
class IntroStatePatch
{
    public static void Prefix() => GameStates.Intro = true;
}
[HarmonyPatch]
[TownOfHostL.Core.Modes.PatchBundle(TownOfHostL.Core.Modes.PatchBundles.Core)]
class IntroEndStatePatch
{
    static System.Reflection.MethodBase TargetMethod() => TownOfHostL.Platform.IntroEndTarget.Method;
    public static void Postfix()
    {
        GameStates.Intro = false;
        if (!TownOfHostL.Core.Modes.PatchBundleSet.StandardLive)
        {
            if (TownOfHostL.Core.Modes.PatchBundleSet.Live.HasFlag(TownOfHostL.Core.Modes.PatchBundles.VanillaHideAndSeek) && !TownOfHostL.Core.Modes.VanillaHnsMeeting.Active)
                Modules.Net.BlackoutWatch.Begin();
            return;
        }
        SpawnState.SetAll(true);
        RoleHooks.OnIntroEnd();
    }
}

static class SpawnState
{
    public static void SetAll(bool spawned)
    {
        foreach (var state in PlayerState.AllPlayerStates.Values) state.HasSpawned = spawned;
        if (spawned) Modules.Net.SpawnStuckWatch.Begin();
        else Modules.Net.SpawnStuckWatch.End();
        // 暗転したまま動けない人を見張る
        if (spawned) Modules.Net.BlackoutWatch.Begin();
        else Modules.Net.BlackoutWatch.End();
    }
}
