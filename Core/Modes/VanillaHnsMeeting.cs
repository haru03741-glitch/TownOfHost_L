using System;
using System.Linq;
using AmongUs.GameOptions;
using HarmonyLib;
using InnerNet;
using TownOfHostL.Modules;
using TownOfHostL.Roles.Core;
using UnityEngine;

namespace TownOfHostL.Core.Modes;

/// 本編のかくれんぼの試合中に会議を開く (試作)。
/// かくれんぼの GameManager のままだと会議の時計が進まず、明けに暗転する。会議の間だけ通常の GameManager へ替え、
/// 明けにかくれんぼの物へ戻す。残り時間のバー・危険メーター・鬼の変身はイントロの終わりにしか作られないので、
/// 役職を送り直して MOD なしのクライアントにもイントロをもう一度流させ、残り時間を会議の前の値へ戻す。
[PatchBundle(PatchBundles.VanillaHideAndSeek)]
public static class VanillaHnsMeeting
{
    private enum Phase { Idle, SpawnNormal, Open, WaitOpen, WaitEnd, DespawnNormal, SpawnHns, WaitExile, Renew, SpawnRenewed, Intro, WaitStart, EndSpawn, End }

    private const float SpawnGap = 0.8f;
    private const float Settle = 1f;
    private const float ExileBegun = 0.6f;
    private const float AfterExile = 0.7f;
    private const float OpenLimit = 10f;
    private const float IntroLimit = 25f;

    private static Phase phase;
    private static float nextAt, limitAt;
    private static float hideTime, finalTime;
    private static byte callerId;
    private static GameOverReason endReason;

    /// 会議を開くと決めてから、イントロをもう一度流し終えるまで。
    public static bool Active => phase != Phase.Idle;
    /// イントロをやり直している間 (試合の始まりの処理をもう一度走らせない)。
    public static bool Replaying => phase is Phase.Intro or Phase.WaitStart;

    private static LogicGameFlowHnS Flow => GameManager.Instance ? GameManager.Instance.LogicFlow?.TryCast<LogicGameFlowHnS>() : null;

    /// 開けない時は理由を返す。
    public static string Request(PlayerControl caller)
    {
        if (!AmongUsClient.Instance.AmHost || Active || !GameStates.IsInTask || !GameManager.Instance || !GameManager.Instance.GameHasStarted
            || Flow is not { } flow || flow.IsFinalCountdown || !VanillaHnsGameEnd.CanEnd) return GetCannotNow();
        if (!VanillaHnsRoleSwap.Active) return string.Format(Translator.GetString("VanillaHns.ReviveOff"), Options.VanillaHnsAllowRevive.GetName(disableColor: true));
        if (caller == null || !caller.IsAlive()) caller = Main.AllAlivePlayerControls.FirstOrDefault();
        if (caller == null) return GetCannotNow();
        callerId = caller.PlayerId;
        hideTime = flow.currentHideTime;
        finalTime = flow.currentFinalHideTime;
        Logger.Info($"会議を開く: {caller.GetPlainName()} (残り {hideTime:0} 秒)", nameof(VanillaHnsMeeting));
        Modules.Net.BlackoutWatch.End();
        Go(Phase.SpawnNormal, SpawnGap);
        Despawn();
        return null;
    }

    private static string GetCannotNow() => Translator.GetString("Hamo.CannotNow");

    private static void Go(Phase to, float wait)
    {
        phase = to;
        nextAt = Time.realtimeSinceStartup + wait;
        limitAt = nextAt + (to == Phase.WaitOpen ? OpenLimit : IntroLimit);
    }

    private static void Despawn() => GameManagerWindow.Discard(AmongUsClient.Instance);

    private static void Spawn(GameModes mode)
    {
        var gm = GameManagerCreator.CreateGameManager(mode);
        AmongUsClient.Instance.Spawn(gm, -2, SpawnFlags.None);
        gm.LogicOptions?.SyncOptions();
    }

    private static void Advance()
    {
        bool late = Time.realtimeSinceStartup >= limitAt;
        switch (phase)
        {
            case Phase.SpawnNormal:
                RoomOptions.EnterHnsMeeting();
                Spawn(GameModes.Normal);
                Go(Phase.Open, Settle);
                break;
            case Phase.Open:
                var caller = Utils.GetPlayerById(callerId) is { } pc && pc.IsAlive() ? pc : Main.AllAlivePlayerControls.FirstOrDefault();
                if (caller == null) { Go(Phase.DespawnNormal, 0f); break; }
                VanillaHnsRoleSwap.Expose(true);
                MeetingRoomManager.Instance.AssignSelf(caller, null);
                HudManager.Instance.OpenMeetingRoom(caller);
                caller.RpcStartMeeting(null);
                Go(Phase.WaitOpen, 0f);
                break;
            case Phase.WaitOpen:
                if (MeetingHud.Instance) Go(Phase.WaitEnd, Settle);
                else if (late) Go(Phase.DespawnNormal, 0f);
                break;
            case Phase.WaitEnd:
                // 追放の画面が終わる前に戻す。通常の物のままだと、鬼と隠れる側が同数になった時に決着と見られて暗転する
                if (!MeetingHud.Instance) Go(Phase.DespawnNormal, ExileBegun);
                break;
            case Phase.DespawnNormal:
                Despawn();
                Go(Phase.SpawnHns, SpawnGap);
                break;
            case Phase.SpawnHns:
                RoomOptions.LeaveHnsMeeting();
                Spawn(GameModes.HideNSeek);
                Go(Phase.WaitExile, Settle);
                break;
            case Phase.WaitExile:
                if (!ExileController.Instance) Go(Phase.Renew, AfterExile);
                break;
            case Phase.Renew:
                // 追放の画面の終わりに残り時間のバーが作られ、イントロの終わりにもう 1 本重なるので、出し直して消す
                Despawn();
                Go(Phase.SpawnRenewed, SpawnGap);
                break;
            case Phase.SpawnRenewed:
                Spawn(GameModes.HideNSeek);
                Go(Phase.Intro, Settle);
                break;
            case Phase.Intro:
                if (OverReason() is { } over)
                {
                    endReason = over;
                    Go(Phase.End, 0f);
                    break;
                }
                VanillaHnsRoleSwap.Expose(false);
                VanillaHnsRoleSwap.ReplayIntro();
                HudManager.Instance.StartCoroutine(HudManager.Instance.CoShowIntro());
                Go(Phase.WaitStart, 0f);
                break;
            case Phase.WaitStart:
                if (!GameManager.Instance.GameHasStarted)
                {
                    if (!late) return;
                    Logger.Warn("イントロのやり直しが終わらないので、試合を続けます", nameof(VanillaHnsMeeting));
                    GameManager.Instance.StartGame();
                }
                if (Flow is { } flow)
                {
                    flow.currentHideTime = hideTime;
                    flow.currentFinalHideTime = finalTime;
                    flow.SetDirty();
                }
                phase = Phase.Idle;
                VanillaHnsSpeed.Resend();
                Modules.Net.BlackoutWatch.Begin();
                Logger.Info($"会議を終えて試合に戻った (残り {hideTime:0} 秒)", nameof(VanillaHnsMeeting));
                break;
            case Phase.EndSpawn:
                RoomOptions.LeaveHnsMeeting();
                Spawn(GameModes.HideNSeek);
                Go(Phase.End, Settle);
                break;
            case Phase.End:
                // 始めていない GameManager のまま終えると、時計がロビーでも進んで、ロビーでもう一度試合が終わる
                if (!GameManager.Instance.GameHasStarted) GameManager.Instance.StartGame();
                phase = Phase.Idle;
                VanillaHnsGameEnd.End(endReason);
                break;
        }
    }

    /// 暗転したまま戻れない 1 人の画面だけで、イントロをもう一度流す。終わりに画面と操作が戻る。
    internal static void ReplayFor(PlayerControl pc)
    {
        if (Active || !GameStates.IsInTask || Flow is not { IsFinalCountdown: false }) return;
        Logger.Info($"{pc.GetPlainName()} の画面でイントロを流し直す", nameof(VanillaHnsMeeting));
        VanillaHnsRoleSwap.ReplayIntro(pc);
        // イントロの終わりに、その人の手元の残り時間が最初の値へ戻る
        foreach (float wait in TimeResends)
            _ = new LateTask(() => { if (!Active && GameStates.IsInTask) Flow?.SetDirty(); }, wait, "VanillaHnsMeeting.ReplayFor");
    }
    private static readonly float[] TimeResends = { 10f, 14f };

    // 追放で鬼か隠れる側がいなくなった時は、イントロを流さずに終える
    private static GameOverReason? OverReason()
    {
        bool seekers = Players.All.Any(pc => VanillaHnsRoleSwap.IsSeeker(pc) && !pc.Data.IsDead), hiders = Players.All.Any(VanillaHnsRoleSwap.IsLivingHider);
        if (seekers && (hiders || Options.NoGameEnd.GetBool())) return null;
        return seekers ? GameOverReason.HideAndSeek_ImpostorsByKills : GameOverReason.HideAndSeek_CrewmatesByTimer;
    }

    /// 会議の間に試合を終える。かくれんぼの GameManager へ戻してから終える。
    internal static void EndLater(GameOverReason reason)
    {
        if (phase is Phase.EndSpawn or Phase.End) return;
        endReason = reason;
        if (GameManager.Instance && GameManager.Instance.TryCast<HideAndSeekManager>() != null) { Go(Phase.End, 0f); return; }
        Despawn();
        Go(Phase.EndSpawn, SpawnGap);
    }

    private static void Update()
    {
        if (!Active || Time.realtimeSinceStartup < nextAt) return;
        try { Advance(); }
        catch (Exception ex)
        {
            Logger.Exception(ex, nameof(VanillaHnsMeeting));
            Recover();
        }
    }

    // 途中で失敗したら、かくれんぼの物へ戻して廃村にする (片方だけ替わったまま続けない)
    private static void Recover()
    {
        Reset();
        try
        {
            if (!AmongUsClient.Instance.AmHost || !AmongUsClient.Instance.IsGameStarted) return;
            if (!GameManager.Instance || GameManager.Instance.TryCast<HideAndSeekManager>() == null)
            {
                Despawn();
                Spawn(GameModes.HideNSeek);
            }
            if (!GameManager.Instance.GameHasStarted) GameManager.Instance.StartGame();
            VanillaHnsGameEnd.Abort();
        }
        catch (Exception ex) { Logger.Exception(ex, nameof(VanillaHnsMeeting)); }
    }

    [TownOfHostL.Attributes.GameModuleInitializer]
    public static void Reset()
    {
        phase = Phase.Idle;
        RoomOptions.LeaveHnsMeeting();
    }

    [HarmonyPatch(typeof(ModManager), nameof(ModManager.LateUpdate))]
    private static class TickPatch
    {
        public static void Postfix() => Update();
    }

    // 替えている間は本編のキルの判定に使う物が無いので通さない。返事をしないと、押した人のキルボタンが戻らない
    [HarmonyPatch(typeof(PlayerControl), nameof(PlayerControl.CheckMurder))]
    private static class MurderPatch
    {
        [HarmonyPriority(Priority.First)]
        public static bool Prefix(PlayerControl __instance, [HarmonyArgument(0)] PlayerControl target)
        {
            if (!Active) return true;
            if (AmongUsClient.Instance.AmHost && target) __instance.RpcFailedMurderPlayer(target);
            return false;
        }
    }

    // 通常の GameManager の間は、鬼の画面にサボタージュのボタンが出る
    [HarmonyPatch(typeof(SabotageSystemType), nameof(SabotageSystemType.UpdateSystem))]
    private static class SabotagePatch
    {
        public static bool Prefix() => !Active;
    }

    [HarmonyPatch(typeof(ShipStatus), nameof(ShipStatus.CloseDoorsOfType))]
    private static class DoorPatch
    {
        public static bool Prefix() => !Active;
    }

    [HarmonyPatch(typeof(ImpostorRole), nameof(ImpostorRole.FindClosestTarget))]
    private static class FindClosestTargetPatch
    {
        public static bool Prefix(ref PlayerControl __result)
        {
            if (!Active) return true;
            __result = null;
            return false;
        }
    }

    [HarmonyPatch(typeof(AmongUsClient), nameof(AmongUsClient.OnGameEnd))]
    private static class EndPatch
    {
        public static void Prefix() => Reset();
    }

    [HarmonyPatch(typeof(LobbyBehaviour), nameof(LobbyBehaviour.Start))]
    private static class LobbyPatch
    {
        public static void Postfix() => Reset();
    }

    [HarmonyPatch(typeof(InnerNetClient), nameof(InnerNetClient.DisconnectInternal))]
    private static class DisconnectPatch
    {
        // 部屋の作り直しが今のモードを読む前に、かくれんぼの設定へ戻す
        [HarmonyPriority(Priority.First)]
        public static void Prefix() => Reset();
    }
}
