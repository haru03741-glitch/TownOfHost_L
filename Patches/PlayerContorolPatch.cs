using System.Collections.Generic;
using System.Linq;
using System.Text;
using AmongUs.GameOptions;
using HarmonyLib;
using Hazel;
using UnityEngine;

using TownOfHostL.Modules;
using TownOfHostL.Roles;
using TownOfHostL.Roles.Core;
using TownOfHostL.Roles.Core.Interfaces;
using TownOfHostL.Roles.Neutral;
using TownOfHostL.Roles.AddOns.Common;
using TownOfHostL.Roles.AddOns.Crewmate;
using static TownOfHostL.Translator;
using TownOfHostL.Roles.Impostor;
using Il2CppInterop.Runtime.InteropTypes.Arrays;

using TownOfHostL.Core.Modes;

namespace TownOfHostL;

[HarmonyPatch(typeof(PlayerControl), nameof(PlayerControl.CheckProtect))]
[PatchBundle(PatchBundles.Standard)]
class CheckProtectPatch
{
    public static bool Prefix(PlayerControl __instance, [HarmonyArgument(0)] PlayerControl target)
    {
        if (!AmongUsClient.Instance.AmHost) return false;
        if (Core.CustomNetObject.Is(target) || Core.CustomNetObject.Is(__instance)) return false;
        Logger.Info("CheckProtect発生: " + __instance.GetNameWithRole() + "=>" + target.GetNameWithRole(), "CheckProtect");
        if (TempGhost.IsGhost(__instance)) return false;
        if (GhostAbility.TryUse(__instance, target)) return false;
        var role = __instance.GetCustomRole();
        if (role.GetRoleInfo()?.IsDesyncImpostor == true && (role.IsCrewmate() || role.IsMadmate()))
        {
            if (__instance.Data.IsDead)
            {
                Logger.Info("守護をブロックしました。", "CheckProtect");
                return false;
            }
        }
        return true;
    }
}
[HarmonyPatch(typeof(PlayerControl), nameof(PlayerControl.CheckMurder))]
[PatchBundle(PatchBundles.Standard)]
class CheckMurderPatch
{
    public static Dictionary<byte, float> TimeSinceLastKill = new();
    public static void Update()
    {
        for (byte i = 0; i < 15; i++)
        {
            if (TimeSinceLastKill.ContainsKey(i))
            {
                TimeSinceLastKill[i] += Time.deltaTime;
                if (15f < TimeSinceLastKill[i]) TimeSinceLastKill.Remove(i);
            }
        }
    }
    public static bool Prefix(PlayerControl __instance, [HarmonyArgument(0)] PlayerControl target)
    {
        if (!AmongUsClient.Instance.AmHost || AmongUsClient.Instance.IsGameOver) return false;
        if (GameStates.IsLobbyRoom) return false;
        if (GameManagerWindow.InWindow) return false;
        if (DecoyClone.TryTakeKill(__instance, target)) return false;
        if (Core.CustomNetObject.Is(target) || Core.CustomNetObject.Is(__instance)) return false;

        if (!CustomRoleManager.OnCheckMurder(__instance, target))
        {
            __instance.RpcFailedMurderPlayer(target);
        }

        return false;
    }
    public static void RevealVisualRoleBeforeMurder(PlayerControl killer, PlayerControl target)
    {

        bool killerIsViper = killer.Is(RoleTypes.Viper);
        if (killerIsViper)
        {
            var before = new Dictionary<byte, RoleTypes>();
            foreach (var seer in Main.AllPlayerControls)
            {
                if (seer.PlayerId == killer.PlayerId) continue;
                if (seer.GetClientId() == -1) continue;
                var was = RoleView.Living(killer, seer);
                if (RoleView.IsDesync(seer) && !RoleView.IsKillerRole(was)) continue;
                if (RoleView.IsMasking(seer)) continue;
                before[seer.PlayerId] = was;
                killer.RpcSetRoleDesync(RoleTypes.Viper, seer.GetClientId(), transient: true);
            }

            var capKiller = killer;
            _ = new LateTask(() =>
            {
                if (capKiller == null || !capKiller.IsAlive()) return;
                foreach (var seer in Main.AllPlayerControls)
                {
                    if (seer.PlayerId == capKiller.PlayerId) continue;
                    if (seer.GetClientId() == -1) continue;
                    if (!before.TryGetValue(seer.PlayerId, out var back)) continue;
                    capKiller.RpcSetRoleDesync(back, seer.GetClientId());
                }
            }, 2f, "RevertViperVisualReveal");
        }

        bool targetIsNoisemaker = target.Is(RoleTypes.Noisemaker);
        if (targetIsNoisemaker)
        {
            foreach (var seer in Main.AllPlayerControls)
            {
                if (seer.PlayerId == target.PlayerId) continue;
                if (seer.GetClientId() == -1) continue;
                target.RpcSetRoleDesync(RoleTypes.Noisemaker, seer.GetClientId());
            }
        }
    }

    public static bool InReportHooks;

    public static bool CheckForInvalidMurdering(MurderInfo info, bool killerMyselfInvoke)
    {
        (var killer, var target) = info.AttemptTuple;

        if (!killer.IsAlive())
        {
            Logger.Info($"{killer.GetNameWithRole()}は死亡しているためキャンセルされました。", "CheckMurder");
            return false;
        }
        if (
            target.Data == null ||
            target.inVent ||
            target.MyPhysics.Animations.IsPlayingEnterVentAnimation() ||
            target.MyPhysics.Animations.IsPlayingAnyLadderAnimation() ||
            target.inMovingPlat)
        {
            Logger.Info("targetは現在キルできない状態です。", "CheckMurder");
            return false;
        }
        if (!target.IsAlive())
        {
            Logger.Info("targetは既に死んでいたため、キルをキャンセルしました。", "CheckMurder");
            return false;
        }
        if (TempGhost.IsGhost(killer) || TempGhost.IsGhost(target))
        {
            TempGhost.TryInterrupt(killer);
            Logger.Info("一時的に幽霊になっている人が関わるため、キルをキャンセルしました。", "CheckMurder");
            return false;
        }
        if (MeetingHud.Instance != null || (MeetingStates.MeetingCalled && !InReportHooks) || ExileController.Instance != null || AntiBlackout.IsCached)
        {
            Logger.Info("会議中（またはコール直後）のためキルをキャンセルしました。", "CheckMurder");
            return false;
        }

        if (!killerMyselfInvoke && !info.IsFakeSuicide)
        {
            float minTime = Mathf.Max(0.02f, AmongUsClient.Instance.Ping / 1000f * 6f);
            if (TimeSinceLastKill.TryGetValue(killer.PlayerId, out var time) && time < minTime)
            {
                Logger.Info("前回のキルからの時間が早すぎるため、キルをブロックしました。", "CheckMurder");
                return false;
            }
        }
        if (!killerMyselfInvoke && !info.IsFakeSuicide && !Modules.Net.BlackoutWatch.IntroSettled)
        {
            Logger.Info("イントロが終わるまではキルできないので、キャンセルしました。", "CheckMurder");
            return false;
        }
        TimeSinceLastKill[killer.PlayerId] = 0f;

        if (!info.IsFakeSuicide && !killer.CanUseKillButton())
        {
            Logger.Info(killer.GetNameWithRole() + "はKillできないので、キルはキャンセルされました。", "CheckMurder");
            return false;
        }
        return true;
    }
}
[HarmonyPatch(typeof(PlayerControl), nameof(PlayerControl.MurderPlayer))]
[PatchBundle(PatchBundles.Standard)]
class MurderPlayerPatch
{
    private static readonly LogHandler logger = Logger.Handler(nameof(PlayerControl.MurderPlayer));
    private static bool visualOnly;
    public static void PlayVisualOnly(PlayerControl target, MurderResultFlags flags)
    {
        visualOnly = true;
        try { target.MurderPlayer(target, flags); }
        finally { visualOnly = false; }
    }
    public static void Prefix(PlayerControl __instance, [HarmonyArgument(0)] PlayerControl target, [HarmonyArgument(1)] MurderResultFlags resultFlags, ref bool __state )
    {
        if (visualOnly) { __state = false; return; }
        logger.Info($"{__instance.GetNameWithRole()} => {target.GetNameWithRole()}({resultFlags})");
        var isProtectedByClient = resultFlags.HasFlag(MurderResultFlags.DecisionByHost) && target.IsProtected();
        var isProtectedByHost = resultFlags.HasFlag(MurderResultFlags.FailedProtected);
        var isFailed = resultFlags.HasFlag(MurderResultFlags.FailedError);
        var isSucceeded = __state = !isProtectedByClient && !isProtectedByHost && !isFailed;
        if (isProtectedByClient)
        {
            logger.Info("守護されているため，キルは失敗します");
        }
        if (isProtectedByHost)
        {
            logger.Info("守護されているため，キルはホストによってキャンセルされました");
        }
        if (isFailed)
        {
            logger.Info("キルはホストによってキャンセルされました");
        }

        if (isSucceeded)
        {
            if (target.shapeshifting)
            {
                _ = new LateTask(
                    () =>
                    {
                        if (GameStates.IsInTask)
                        {
                            target.RpcShapeshift(target, false);
                        }
                    },
                    1.5f, "RevertShapeshift");
            }
            else
            {
                if (Main.CheckShapeshift.TryGetValue(target.PlayerId, out var shapeshifting) && shapeshifting)
                {
                    target.RpcShapeshift(target, false);
                }
            }
            Camouflage.RpcSetSkin(Camouflage.IsCamouflage, target, ForceRevert: true);
            if (Options.IsSyncColorMode && Options.SCM_RestoredDeadPlayer.GetBool())
            {
                SkinChangeMode.RpcSetSkin(target, target);
            }
        }
    }
    public static void Postfix(PlayerControl __instance, [HarmonyArgument(0)] PlayerControl target, bool __state)
    {
        if (!__state) return;

        if (target.AmOwner) RemoveDisableDevicesPatch.UpdateDisableDevices();
        if (!target.Data.IsDead || !AmongUsClient.Instance.AmHost) return;
        if (__instance.Is(RoleTypes.Viper)) DissolveKill.NoteDissolve(DissolveKill.ViperSeconds);
        CustomRoleManager.OnMurderPlayer(__instance, target);
        AntiBlackout.SetRoleChangeAfterMurder(__instance);
    }
}
[HarmonyPatch(typeof(PlayerControl), nameof(PlayerControl.CheckShapeshift))]
[PatchBundle(PatchBundles.Standard)]
public static class PlayerControlCheckShapeshiftPatch
{
    private static readonly LogHandler logger = Logger.Handler(nameof(PlayerControl.CheckShapeshift));

    public static bool Prefix(PlayerControl __instance, [HarmonyArgument(0)] PlayerControl target, [HarmonyArgument(1)] bool shouldAnimate)
    {
        if (AmongUsClient.Instance.IsGameOver || !AmongUsClient.Instance.AmHost)
        {
            return false;
        }

        if (target != null && target.PlayerId == __instance.PlayerId
            && (__instance.CurrentOutfitType == PlayerOutfitType.Shapeshifted || (Main.CheckShapeshift.TryGetValue(__instance.PlayerId, out var shifted) && shifted)))
            AbilityCooldownClock.OnRevertShapeshift(__instance);

        // 無効な変身を弾く．これより前に役職等の処理をしてはいけない
        // CNO (客の手元の一覧に残る偽のプレイヤー) は Data がホストの物なので、ここで先に弾く
        if (Core.CustomNetObject.Is(target) || !CheckInvalidShapeshifting(__instance, target, shouldAnimate))
        {
            __instance.RpcRejectShapeshift();
            return false;
        }
        if (FirstTurnMeeting.BeforeFirstMeeting)
        {
            __instance.RpcRejectShapeshift();
            return false;
        }
        var shapeshifter = __instance;
        var shapeshifting = shapeshifter.PlayerId != target.PlayerId;
        if (shapeshifter.CanMakeMadmate() && shapeshifting)
        {
            var sidekickable = shapeshifter.RoleAs<ISidekickable>();
            var targetRole = sidekickable?.SidekickTargetRole ?? CustomRoles.SKMadmate;

            Vector2 shapeshifterPosition = shapeshifter.transform.position;
            Dictionary<PlayerControl, float> mpdistance = new();
            float dis;
            foreach (var p in Main.AllAlivePlayerControls)
            {
                if (p.Data.Role.Role != RoleTypes.Shapeshifter && !p.Is(CustomRoleTypes.Impostor) && !p.Is(targetRole))
                {
                    dis = Vector2.Distance(shapeshifterPosition, p.transform.position);
                    mpdistance.Add(p, dis);
                }
            }
            if (mpdistance.Count != 0)
            {
                var min = mpdistance.OrderBy(c => c.Value).FirstOrDefault();
                PlayerControl targetm = min.Key;
                if (targetm.GetCustomRole() is not (CustomRoles.King or CustomRoles.Merlin or CustomRoles.AlienHijack or CustomRoles.Autocrat))
                {
                    var source = shapeshifter.Is(CustomRoles.Egoist) || targetRole is CustomRoles.Jackaldoll
                        ? Roles.Crewmate.Walkure.RoleChangeSource.Jackal
                        : Roles.Crewmate.Walkure.RoleChangeSource.Impostor;
                    if (Roles.Crewmate.Walkure.TryRejectRoleChange(shapeshifter, targetm, source))
                    {
                        shapeshifter.RpcRejectShapeshift();
                        return false;
                    }
                    targetm.RpcSetCustomRole(targetRole);
                    Logger.Info($"Make SKMadmate:{targetm.name}", "Shapeshift");
                    Main.SKMadmateNowCount++;
                    Utils.MarkEveryoneDirtySettings();
                    Utils.NotifyRoles();
                }
            }
        }
        if (shapeshifting && TownOfHostL.Roles.Impostor.Thief.StolenAbility.TryConsume(shapeshifter, "シェイプシフト"))
        {
            shapeshifter.RpcRejectShapeshift();
            return false;
        }
        var role = shapeshifter.AbilityRole();
        if (role?.OnCheckShapeshift(target, ref shouldAnimate) == false)
        {
            if (role.CanDesyncShapeshift)
            {
                shapeshifter.RpcSpecificRejectShapeshift(target, shouldAnimate);
            }
            else
            {
                shapeshifter.RpcRejectShapeshift();
            }
            return false;
        }

        shapeshifter.RpcShapeshift(target, shouldAnimate);
        return false;
    }
    private static bool CheckInvalidShapeshifting(PlayerControl instance, PlayerControl target, bool animate)
    {
        logger.Info($"Checking shapeshift {instance.GetNameWithRole()} -> {(target == null || target.Data == null ? "(null)" : target.GetNameWithRole())}");

        if (!target || target.Data == null)
        {
            logger.Info("targetがnullのため変身をキャンセルします");
            return false;
        }
        if (!instance.IsAlive())
        {
            logger.Info("変身者が死亡しているため変身をキャンセルします");
            return false;
        }
        if (instance.Data.Role.Role != RoleTypes.Shapeshifter && instance.GetCustomRole().GetRoleInfo()?.BaseRoleType?.Invoke() != RoleTypes.Shapeshifter)
        {
            logger.Info("変身者がシェイプシフターではないため変身をキャンセルします");
            return false;
        }
        if (instance.Data.Disconnected)
        {
            logger.Info("変身者が切断済のため変身をキャンセルします");
            return false;
        }
        if (target.IsMushroomMixupActive() && animate)
        {
            logger.Info("キノコカオス中のため変身をキャンセルします");
            return false;
        }
        if (MeetingHud.Instance && animate)
        {
            logger.Info("会議中のため変身をキャンセルします");
            return false;
        }
        return true;
    }
}
[HarmonyPatch(typeof(PlayerControl), nameof(PlayerControl.Shapeshift))]
[PatchBundle(PatchBundles.Standard)]
class ShapeshiftPatch
{
    public static void Prefix(PlayerControl __instance, [HarmonyArgument(0)] PlayerControl target)
    {
        if (Core.CustomNetObject.Is(__instance)) return;
        if (GameStates.IsLobbyRoom) return;
        Logger.Info($"{__instance?.GetNameWithRole()} => {target?.GetNameWithRole()}", "Shapeshift");

        var shapeshifter = __instance;
        var shapeshifting = shapeshifter.PlayerId != target.PlayerId;

        if (Main.CheckShapeshift.TryGetValue(shapeshifter.PlayerId, out var last) && last == shapeshifting)
        {
            Logger.Info($"{__instance?.GetNameWithRole()}:Cancel Shapeshift.Prefix", "Shapeshift");
            return;
        }

        Main.CheckShapeshift[shapeshifter.PlayerId] = shapeshifting;
        Main.ShapeshiftTarget[shapeshifter.PlayerId] = target.PlayerId;

        shapeshifter.GetRoleClass()?.OnShapeshift(target);
        shapeshifter.Extra()?.OnShapeshift(target);

        if (!AmongUsClient.Instance.AmHost) return;

        if (!shapeshifting) Camouflage.RpcSetSkin(Camouflage.IsCamouflage, __instance);

        if (shapeshifting)
        {
            Utils.NotifyRoles(NoCache: true);
            byte shifterId = shapeshifter.PlayerId, targetId = target.PlayerId;
            _ = new LateTask(() =>
            {
                if (!GameStates.IsInTask) return;
                if (!Main.CheckShapeshift.TryGetValue(shifterId, out var still) || !still) return;
                if (!Main.ShapeshiftTarget.TryGetValue(shifterId, out var nowTarget) || nowTarget != targetId) return;
                Utils.NotifyRoles(NoCache: true);
            },
            1.2f, "ShapeShiftNotifyAfterEffect");
        }
        else
        {
            _ = new LateTask(() =>
            {
                PortedRole.RefreshColors();
                Utils.NotifyRoles(NoCache: true);
            },
            1.2f, "ShapeShiftNotify");
        }
    }
}
[HarmonyPatch(typeof(PlayerControl), nameof(PlayerControl.CheckVanish))]
[PatchBundle(PatchBundles.Standard)]
public static class PlayerControlCheckVanishPatch
{
    private static readonly LogHandler logger = Logger.Handler(nameof(PlayerControl.CheckVanish));

    public static bool Prefix(PlayerControl __instance)
    {
        if (AmongUsClient.Instance.IsGameOver)
        {
            return false;
        }

        if (!AmongUsClient.Instance.AmHost)
        {
            return true;
        }

        var phantom = __instance;
        cancelling.Remove(phantom.PlayerId);
        cancelSerial[phantom.PlayerId] = cancelSerial.GetValueOrDefault(phantom.PlayerId) + 1;
        if (FirstTurnMeeting.BeforeFirstMeeting)
        {
            if (phantom.PlayerId != PlayerControl.LocalPlayer.PlayerId) CancelVanishForSelf(phantom);
            return false;
        }
        Logger.Info($"{phantom.GetNameWithRole()} : CheckVanishStart", "CheckVanish");
        if (!phantom.IsAlive() || GameStates.InMeetingUntilWrapUp)
        {
            Logger.Info($"{phantom.GetNameWithRole()} : 死後か会議の間なので捨てる", "CheckVanish");
            // 会議の中で捨てた押しは、本編の投票の終わり (PhantomRole.OnVotingComplete) が本人の画面を戻す。
            // 会議の後 (追放の演出・暗転対策の戻しの前) に届いた押しは戻す物が無く、本人の画面が消える途中で止まるので、取り消しを本人にだけ返す
            if (phantom.IsAlive() && phantom.PlayerId != PlayerControl.LocalPlayer.PlayerId && AfterMeeting) CancelVanishForSelf(phantom);
            return false;
        }

        var role = phantom.AbilityRole();

        if (TownOfHostL.Roles.Impostor.Thief.StolenAbility.TryConsume(phantom, "ファントムのボタン"))
        {
            if (phantom.PlayerId != PlayerControl.LocalPlayer.PlayerId) CancelVanishForSelf(phantom);
            else phantom.RpcResetAbilityCooldown();
            return false;
        }
        if (role is IUsePhantomButton phantomButton && phantomButton.UseOneclickButton)
            return PhantomButton.CheckVanish(phantom, phantomButton);

        float killCooldown = 10.0f;
        bool canResetAbilityCooldown = false;
        if (role?.OnCheckVanish(ref killCooldown, ref canResetAbilityCooldown) == false)
        {
            Logger.Info($"{phantom.GetNameWithRole()} : OnCheckVanish() == false", "CheckVanish");

            if (phantom.IsAlive())
            {
                if (phantom.PlayerId != PlayerControl.LocalPlayer.PlayerId)
                {
                    CancelVanishForSelf(phantom);
                }
                else
                {
                    phantom.RpcResetAbilityCooldown();
                }
            }

            if (killCooldown >= 0f)
                phantom.SetKillCooldown(killCooldown);
            if (canResetAbilityCooldown)
            {
                phantom.RpcResetAbilityCooldown();
            }
            return false;
        }

        return true;
    }
    internal static bool AfterMeeting => GameStates.InGame && !MeetingHud.Instance && !MeetingStates.MeetingCalled;

    private const float ShortDuration = 1.5f;
    private const float CancelFallbackSeconds = 6f;
    private static readonly HashSet<byte> cancelling = new();
    private static readonly Dictionary<byte, int> cancelSerial = new();

    [Attributes.GameModuleInitializer]
    public static void Init() => cancelling.Clear();

    internal static bool TakeCancelledAppear(byte playerId) => cancelling.Remove(playerId);

    internal static void CancelVanishForSelf(PlayerControl phantom)
    {
        SendVanishToSelfOnly(phantom);
        float duration = PlayerGameOptionsSender.Of(phantom.PlayerId)?.SentPhantomDuration ?? -1f;
        bool waitSelf = duration > 0f && duration <= ShortDuration;
        byte id = phantom.PlayerId;
        int serial = cancelSerial[id] = cancelSerial.GetValueOrDefault(id) + 1;
        if (waitSelf) cancelling.Add(id);
        _ = new LateTask(() =>
        {
            if (cancelSerial.GetValueOrDefault(id) != serial) return;
            if (waitSelf && !cancelling.Remove(id)) return;
            if (GameStates.InMeetingUntilWrapUp) return;
            if (phantom != null && phantom.IsAlive()) SendAppearToSelfOnly(phantom);
        }, waitSelf ? CancelFallbackSeconds : 1.0f, "PhantomVanishCancel");
    }
    internal static void AppearToSelfAfterCancel(PlayerControl phantom)
    {
        if (phantom != null && phantom.IsAlive()) SendAppearToSelfOnly(phantom);
    }
    private static void SendVanishToSelfOnly(PlayerControl phantom)
    {
        if (phantom.LacksClient("StartVanish")) return;
        var writer = AmongUsClient.Instance.StartRpcImmediately(
            phantom.NetId, (byte)RpcCalls.StartVanish, SendOption.Reliable, phantom.GetClientId());
        AmongUsClient.Instance.FinishRpcImmediately(writer);
    }
    private static void SendAppearToSelfOnly(PlayerControl phantom)
    {
        if (phantom.LacksClient("StartAppear")) return;
        var writer = AmongUsClient.Instance.StartRpcImmediately(
            phantom.NetId, (byte)RpcCalls.StartAppear, SendOption.Reliable, phantom.GetClientId());
        writer.Write(true);
        AmongUsClient.Instance.FinishRpcImmediately(writer);
    }
}
[HarmonyPatch(typeof(PlayerControl), nameof(PlayerControl.CheckAppear))]
[PatchBundle(PatchBundles.Standard)]
public static class PlayerControlCheckAppearPatch
{
    public static bool Prefix(PlayerControl __instance)
    {
        if (!AmongUsClient.Instance.AmHost || !__instance) return true;
        if (!PlayerControlCheckVanishPatch.TakeCancelledAppear(__instance.PlayerId)) return true;
        PlayerControlCheckVanishPatch.AppearToSelfAfterCancel(__instance);
        return false;
    }
}
[HarmonyPatch(typeof(PlayerControl), nameof(PlayerControl.CmdCheckVanish))]
[PatchBundle(PatchBundles.Standard)]
public static class PlayerControlCmdCheckVanishPatch
{
    public static bool Prefix(PlayerControl __instance)
    {
        if (!AmongUsClient.Instance.AmHost)
        {
            return true;
        }

        __instance?.CheckVanish();
        return false;
    }
}
[HarmonyPatch(typeof(PhantomRole), nameof(PhantomRole.UseAbility))]
[PatchBundle(PatchBundles.Standard)]
public static class PhantomRoleUseAbilityPatch
{
    public static bool Prefix(PhantomRole __instance)
    {
        if (__instance.Player.AmOwner && !__instance.Player.Data.IsDead && __instance.Player.moveable && !Minigame.Instance && !__instance.IsCoolingDown && !__instance.fading)
        {
            System.Func<RoleEffectAnimation, bool> roleEffectAnimation = x => x.effectType == RoleEffectAnimation.EffectType.Vanish_Charge;
            if (!__instance.Player.currentRoleAnimations.Find(roleEffectAnimation) && !__instance.Player.walkingToVent && !__instance.Player.inMovingPlat)
            {
                if (__instance.isInvisible)
                {
                    __instance.MakePlayerVisible(true, true);
                    return false;
                }
                DestroyableSingleton<HudManager>.Instance.AbilityButton.SetSecondImage(__instance.Ability);
                DestroyableSingleton<HudManager>.Instance.AbilityButton.OverrideText(DestroyableSingleton<TranslationController>.Instance.GetString(StringNames.PhantomAbilityUndo, new Il2CppReferenceArray<Il2CppSystem.Object>((long)0)));
                __instance.Player.CmdCheckVanish(10f);
                return false;
            }
        }
        return true;
    }

}
[HarmonyPatch(typeof(PlayerControl), nameof(PlayerControl.ReportDeadBody))]
[PatchBundle(PatchBundles.Standard)]
public partial class ReportDeadBodyPatch
{
    public static NetworkedPlayerInfo reporter;
    public static NetworkedPlayerInfo ReportTarget;
    public static bool SpecialMeeting = reporter?.PlayerId == ReportTarget?.PlayerId;

    public static List<byte> CannotReportList;
    public static List<byte> CannotReportByDeadBodyList;
    public static List<byte> DontReportMarkList;
    public static Dictionary<byte, List<NetworkedPlayerInfo>> WaitReport = new();
    public static bool Prefix(PlayerControl __instance, [HarmonyArgument(0)] NetworkedPlayerInfo target)
    {
        if (GameStates.IsMeeting) return false;
        if (GameStates.IsFreePlay && !GameStates.IsInGame) FreePlayRole.Prepare();
        // 試合の外や、試合の終わりを送っている間の通報は会議にしない。
        // 通すと下で「会議中」と全員の暗転を立てたまま本編に捨てられ、戻す会議が来ないまま残る
        // (勝者の値だけでは見ない。役職が決めた勝ちを止める設定では、勝者が入ったまま試合が続く)
        if (AmongUsClient.Instance.AmHost
            && (!GameStates.IsInGame || AmongUsClient.Instance.IsGameOver || GameEndChecker.EndingStarted))
            return false;
        reporter = __instance.Data;
        ReportTarget = target;
        SpecialMeeting = reporter?.PlayerId == ReportTarget?.PlayerId;
        Logger.Info($"{__instance.GetNameWithRole()} => {target?.Object?.GetNameWithRole() ?? "null"}", "ReportDeadBody");
        if (target != null && !ForceReport && !SpecialMeeting && Revive.WasRevived(target.PlayerId) && !(PlayerState.GetByPlayerId(target.PlayerId)?.IsDead ?? true)) return false;
        if (AmongUsClient.Instance.AmHost && !ForceReport && !SpecialMeeting && !DeadBodyMover.AllowsReport(__instance, target)) return false;
        if (AmongUsClient.Instance.AmHost && !ForceReport && !SpecialMeeting && !DecoyClone.AllowsReport(__instance, target)) return false;
        if (AmongUsClient.Instance.AmHost && !ForceReport && TempGhost.TryInterrupt(__instance)) return false;
        if (AmongUsClient.Instance.AmHost) TempGhost.ReturnAllForMeeting();
        if (AmongUsClient.Instance.AmHost) SeekerBody.ReleaseAllForMeeting();
        if (AmongUsClient.Instance.AmHost && Revive.HoldReport(__instance, target)) return false;
        if (ForceReport)
        {
            ForceReport = false;
            goto confirmed;
        }
        if (SpecialMeeting) return true;
        if (!ModeCatalog.Current.AllowsReport(__instance, target)) return false;
        if (target == null && Options.DisableButtonInMushroomMixup.GetBool() && MushroomMixupUpdateSystemPatch.InSabotage)
        {
            Logger.Info("DisableButton InMushroomMixup", "ReportDeadBody");
            return false;
        }
        if (target != null ? TownOfHostL.Core.PlayerTraits.CannotReport(reporter.Object, target.Object) || TownOfHostL.Roles.AddOns.Hamo.HamoAddOns.Transparent.Hides(reporter.Object, target) : TownOfHostL.Core.PlayerTraits.CannotPressButton(reporter.Object))
        {
            var marked = reporter;
            DontReportMarkList.Add(marked.PlayerId);
            Utils.NotifyRoles(SpecifySeer: marked.Object);
            _ = new LateTask(() =>
            {
                DontReportMarkList.Remove(marked.PlayerId);
                Utils.NotifyRoles(SpecifySeer: marked.Object);
            }, 5f, "Don't Report Mark Remove");
            return false;
        }
        if (target != null && CannotReportByDeadBodyList.Contains(target.PlayerId))
        {
            var marked = reporter;
            DontReportMarkList.Add(marked.PlayerId);
            Utils.NotifyRoles(SpecifySeer: marked.Object);
            _ = new LateTask(() =>
            {
                DontReportMarkList.Remove(marked.PlayerId);
                Utils.NotifyRoles(SpecifySeer: marked.Object);
            }, 5f, "CannotReportBody Mark Remove");
            return false;
        }

        if (CannotReportList.Contains(__instance.PlayerId))
        {
            WaitReport[__instance.PlayerId].Add(target);
            Logger.Warn($"{__instance.GetNameWithRole()}:通報禁止中のため可能になるまで待機します", "ReportDeadBody");
            return false;
        }

        if (target == null && Utils.IsActiveDontOpenMeetingSabotage(out var sabotage))
        {
            Logger.Warn($"{sabotage}サボタージュ中です", "ReportDeadBody");
            return false;
        }

        if (!AmongUsClient.Instance.AmHost) return true;

        if (__instance.Data.IsDead) return false;

        bool countedSyncButton = false;
        if (Options.SyncButtonMode.GetBool() && target == null)
        {
            Logger.Info("最大:" + Options.SyncedButtonCount.GetInt() + ", 現在:" + Options.UsedButtonCount, "ReportDeadBody");
            if (Options.SyncedButtonCount.GetFloat() <= Options.UsedButtonCount)
            {
                Logger.Info("使用可能ボタン回数が最大数を超えているため、ボタンはキャンセルされました。", "ReportDeadBody");
                return false;
            }
            else { Options.UsedButtonCount++; countedSyncButton = true; }
            if (Options.SyncedButtonCount.GetFloat() == Options.UsedButtonCount)
            {
                Logger.Info("使用可能ボタン回数が最大数に達しました。", "ReportDeadBody");
            }
        }

        if (RoleCancelsReport(__instance, target))
        {
            if (countedSyncButton) Options.UsedButtonCount--;
            return false;
        }
        if (target == null)
        {
            var buttonState = PlayerState.GetByPlayerId(__instance.PlayerId);
            if (buttonState != null && buttonState.NumberOfRemainingButtons > 0)
            {
                buttonState.NumberOfRemainingButtons--;
                PlayerGameOptionsSender.SetDirty(__instance.PlayerId);
            }
        }

    confirmed:
        PrepareMeeting(__instance, target);

        if (ShapeKiller.DummyReportDeadBody(__instance, target)) return false;

        if (!__instance.IsAlive())
        {
            RPC.ReportDeadBodyForced(__instance, target);
            return false;
        }

        return true;
    }

    /// 会議を開くと決めた後の後始末 (ベントの閉じ込め・暗転・変身の解除・役職の通報の処理・会議用の名前と設定)。
    public static void PrepareMeeting(PlayerControl __instance, NetworkedPlayerInfo target)
    {
        if (AmongUsClient.Instance.AmHost) VentCage.ReleaseAllForMeeting();
        MeetingStates.MeetingCalled = true;
        MeetingStates.AdvanceSerial();
        // バイタルの嘘は、暗転対策の退避や会議の札より前に本物へ戻す
        if (AmongUsClient.Instance.AmHost)
        {
            try { Modules.Net.VitalsMask.EndAll(); }
            catch (System.Exception ex) { Logger.Exception(ex, "VitalsMask.EndAll"); }
        }

        foreach (var pc in Main.AllPlayerControls)
        {
            var state = PlayerState.GetByPlayerId(pc.PlayerId);

            if (pc.IsAlive())
            {
                state.IsBlackOut = true;
                pc.MarkDirtySettings();
            }

            state.LastRoom = pc.GetPlainShipRoom();

            if (Main.CheckShapeshift.ContainsKey(pc.PlayerId))
            {
                Camouflage.RpcSetSkin(Camouflage.IsCamouflage, pc);
            }
        }

        HamoFall.OnReportDeadBody();
        TownOfHostL.Roles.AddOns.Hamo.HamoAddOns.OnReport(__instance, target);
        MushroomMixupDeterioratePatch.RestorName();

        CheckMurderPatch.InReportHooks = true;
        try { RoleHooks.ForEachRole(role => role.OnReportDeadBody(__instance, target), "OnReportDeadBody"); }
        finally { CheckMurderPatch.InReportHooks = false; }

        Main.ShowChangeMainRole.Clear();

        // 会議を開くと決めた後なので、付随の処理の例外で本編の通報まで止めない
        // (止まると会議中の旗と全員の暗転が立ったまま会議が開かない)
        // 1 つずつ囲い、前の処理の例外で会議用の名前と設定の送信を飛ばさない
        static void Step(System.Action action, string tag)
        {
            try { action(); }
            catch (System.Exception ex) { Logger.Exception(ex, tag); }
        }
        Step(MeetingTimeManager.OnReportDeadBody, "MeetingTimeManager.OnReportDeadBody");
        Step(DeadBodyEraser.OnReportDeadBody, "DeadBodyEraser.OnReportDeadBody");
        Step(DeadBodyMover.OnReportDeadBody, "DeadBodyMover.OnReportDeadBody");
        Step(DecoyClone.OnReportDeadBody, "DecoyClone.OnReportDeadBody");
        Step(AbilityCooldownClock.ClearAll, "AbilityCooldownClock.ClearAll");
        Step(SeerFlash.ClearAll, "SeerFlash.ClearAll");
        Step(RandomSpawn.Plan, "ReportDeadBody.PlanSpawn");
        Step(GavelAbility.BeforeMeeting, "GavelAbility.BeforeMeeting");
        Step(() => Utils.NotifyRoles(isForMeeting: true, NoCache: true), "ReportDeadBody.NotifyRoles");
        Step(Utils.SyncAllSettings, "ReportDeadBody.SyncAllSettings");
    }
}
[HarmonyPatch(typeof(PlayerControl), nameof(PlayerControl.StartMeeting))]
[PatchBundle(PatchBundles.Standard)]
public static class PlayerControlStartMeetingPatch
{
    public static void Prefix()
    {
    }
}

[HarmonyPatch(typeof(PlayerControl), nameof(PlayerControl.Start))]
[PatchBundle(PatchBundles.Standard)]
class PlayerStartPatch
{
    public static void Postfix(PlayerControl __instance)
    {
        var roleText = UnityEngine.Object.Instantiate(__instance.cosmetics.nameText);
        roleText.transform.SetParent(__instance.cosmetics.nameText.transform);
        roleText.transform.localPosition = new Vector3(0f, 0.2f, 0f);
        roleText.transform.localScale = new(1f, 1f, 1f);
        roleText.fontSize = Main.RoleTextSize;
        roleText.text = "RoleText";
        roleText.gameObject.name = "RoleText";
        roleText.enabled = false;
    }
}
[HarmonyPatch(typeof(PlayerControl), nameof(PlayerControl.SetColor))]
[PatchBundle(PatchBundles.Standard)]
class SetColorPatch
{
    public static bool IsAntiGlitchDisabled = false;
    public static bool Prefix(PlayerControl __instance, int bodyColor)
    {
        if (!AmongUsClient.Instance.AmHost || Core.CustomNetObject.Is(__instance) || __instance.CurrentOutfit.ColorId == bodyColor || IsAntiGlitchDisabled) return true;
        if (AmongUsClient.Instance.IsGameStarted && ModeCatalog.Current.KillsOnColorChange)
        {
            Roles.Core.Kill.Suicide(__instance);
        }
        return true;
    }
}
[HarmonyPatch(typeof(PlayerPhysics), nameof(PlayerPhysics.CoEnterVent))]
[PatchBundle(PatchBundles.Standard)]
class CoEnterVentPatch
{
    public static bool Prefix(PlayerPhysics __instance, [HarmonyArgument(0)] int id)
    {
        if (AmongUsClient.Instance.AmHost)
        {
            if (Modules.VentCage.Forcing) return true;
            if (FirstTurnMeeting.BeforeFirstMeeting)
            {
                _ = new LateTask(() =>
                {
                    if (GameStates.IsInTask && __instance != null && __instance.myPlayer.IsAlive()) __instance.RpcBootFromVent(id);
                }, 0.5f, "FirstTurnMeeting.BootVent");
                return true;
            }
            if (RpcEnterVentPatch.Depth == 0)
                Modules.VentLimit.OnEnterVent(__instance, id);

            if (RpcEnterVentPatch.Depth == 0)
                OnEnterVent(__instance, id);
        }
        return true;
    }

    public static void OnEnterVent(PlayerPhysics physics, int id)
    {
        if (physics && physics.myPlayer) AddonRules.Fire("vent", physics.myPlayer, vent: id);
        var user = physics.myPlayer;
        if (user == null) return;
        RoleHooks.NowVentId[user.PlayerId] = (byte)id;
        if (!user.IsAlive() || GameStates.InMeetingUntilWrapUp)
        {
            Logger.Info($"{user.GetNameWithRole()}: 死後か会議の間のベントなので、役職の能力を起こさない", "EnterVent");
            return;
        }
        foreach (var vent in CustomRoleManager.OnEnterVentOthers.ToArray())
        {
            try { vent(physics, id); }
            catch (System.Exception ex) { Logger.Exception(ex, "OnEnterVentOthers"); }
        }
        bool roleAllowsVent = false, ventTaskAllows = false;
        try
        {
            var ventRole = user.GetRoleClass();
            if (ventRole != null && ventRole.GetType().GetMethod(nameof(RoleBase.OnEnterVent))?.DeclaringType != typeof(RoleBase)
                && TownOfHostL.Roles.Impostor.Thief.StolenAbility.TryConsume(user, "ベントの能力"))
                roleAllowsVent = false;
            else
                roleAllowsVent = (ventRole?.OnEnterVent(physics, id) ?? false) & (user.Extra()?.OnEnterVent(physics, id) ?? true);
        }
        catch (System.Exception ex) { Logger.Exception(ex, "OnEnterVent"); }
        try { ventTaskAllows = VentEnterTask.OnEnterVent(physics, id); }
        catch (System.Exception ex) { Logger.Exception(ex, "VentEnterTask.OnEnterVent"); }

        bool isCat = user.GetCustomRole().IsCCCatRoles();
        bool catCanVent = isCat && CatchCat.CatPlayer.CanUseVent(user);
        bool boot = !roleAllowsVent
            || !ventTaskAllows
            || (isCat && !catCanVent)
            || (!catCanVent && !SeesSelfAsEngineer(user) && !user.CanUseImpostorVentButton());
        if (boot)
        {
            Logger.Info($"{user.GetNameWithRole()}: ベントから押し出す (役職={roleAllowsVent}, タスク={ventTaskAllows})", "EnterVent");
            _ = new LateTask(() => { if (physics != null && physics.myPlayer != null && physics.myPlayer.inVent && GameStates.IsInTask) physics.RpcBootFromVent(id); }, 0.5f, "Cancel Vent");
        }
    }

    static bool SeesSelfAsEngineer(PlayerControl user)
        => user.Data.Role.Role == RoleTypes.Engineer || RoleView.Living(user, user) == RoleTypes.Engineer;
}
[HarmonyPatch(typeof(PlayerPhysics), nameof(PlayerPhysics.RpcEnterVent))]
[PatchBundle(PatchBundles.Standard)]
class RpcEnterVentPatch
{
    public static int Depth;

    public static void Prefix() => Depth++;
    public static void Finalizer() => Depth--;

    public static void Postfix(PlayerPhysics __instance, [HarmonyArgument(0)] int id)
    {
        if (!AmongUsClient.Instance.AmHost) return;
        Modules.VentLimit.OnEnterVent(__instance, id);
        CoEnterVentPatch.OnEnterVent(__instance, id);
    }
}

[HarmonyPatch(typeof(PlayerControl), nameof(PlayerControl.SetName))]
[PatchBundle(PatchBundles.Standard)]
class SetNamePatch
{
    public static void Postfix(PlayerControl __instance, [HarmonyArgument(0)] string name)
    {
    }
}
[HarmonyPatch(typeof(PlayerControl), nameof(PlayerControl.CompleteTask))]
[PatchBundle(PatchBundles.Standard)]
class PlayerControlCompleteTaskPatch
{
    public static bool Silent = false;
    public static bool Prefix(PlayerControl __instance, [HarmonyArgument(0)] uint idx)
    {
        if (Silent) return true;
        var pc = __instance;

        var taskInfo = pc.Data?.FindTaskById(idx);
        if (taskInfo == null || taskInfo.Complete)
        {
            Logger.Warn($"{pc.GetNameWithRole()}: 済んだか持っていないタスクの完了 (id:{idx}) は数えない", "CompleteTask");
            return true;
        }

        Logger.Info($"TaskComplete:{pc.GetNameWithRole()}", "CompleteTask");
        var taskState = pc.GetPlayerTaskState();
        taskState.Update(pc);

        var roleClass = pc.GetRoleClass();
        var ret = true;
        if (roleClass != null)
        {
            ret = roleClass.OnCompleteTask();
            if (pc.Extra() is { } second) ret &= second.OnCompleteTask();
        }
        GavelAbility.Refresh(pc);
        ret &= Workhorse.OnCompleteTask(pc);
        CompreteCrew.OnCompleteTask(pc);
        TownOfHostL.Roles.AddOns.Hamo.HamoAddOns.OnTask(pc);

        if (ModeCatalog.IsCatchCat) CatchCat.CatPlayer.OnCompleteTask(pc, taskState);
        HamoModes.OnCompleteTask(pc, taskState);
        AddonRules.Fire("task", pc);
        if (taskState.IsTaskFinished) AddonRules.Fire("alltask", pc);

        Utils.NotifyRoles();
        return ret;
    }
    public static void Postfix()
    {
        GameData.Instance.RecomputeTaskCounts();
        Logger.Info($"TotalTaskCounts = {GameData.Instance.CompletedTasks}/{GameData.Instance.TotalTasks}", "TaskState.Update");
    }
}
[HarmonyPatch(typeof(PlayerControl), nameof(PlayerControl.ProtectPlayer))]
[PatchBundle(PatchBundles.Standard)]
class PlayerControlProtectPlayerPatch
{
    public static void Postfix(PlayerControl __instance, [HarmonyArgument(0)] PlayerControl target)
    {
        Logger.Info($"{__instance.GetNameWithRole()} => {target.GetNameWithRole()}", "ProtectPlayer");
    }
}
[HarmonyPatch(typeof(PlayerControl), nameof(PlayerControl.RemoveProtection))]
[PatchBundle(PatchBundles.Standard)]
class PlayerControlRemoveProtectionPatch
{
    public static void Postfix(PlayerControl __instance)
    {
        Logger.Info($"{__instance.GetNameWithRole()}", "RemoveProtection");
    }
}
[HarmonyPatch(typeof(PlayerControl), nameof(PlayerControl.RpcSetRole))]
[PatchBundle(PatchBundles.Standard)]
class PlayerControlSetRolePatch
{
    private const float GhostRoleSyncDelay = 0.5f;

    public static bool SendGhostRoleNow;

    static void RunGhostRoleSync(System.Action action, string name)
    {
        if (SendGhostRoleNow) action();
        else _ = new LateTask(() =>
        {
            if (!GameEndChecker.EndingStarted) action();
        }, GhostRoleSyncDelay, name);
    }

    public static bool Prefix(PlayerControl __instance, ref RoleTypes roleType, bool canOverrideRole)
    {
        if (RpcSetRoleReplacer.DoReplace()) return true;

        if (GameEndChecker.BlocksRoleSend) return false;

        var target = __instance;
        var targetName = __instance.GetNameWithRole();
        Logger.Info($"{targetName} =>{roleType}", "PlayerControl.RpcSetRole");
        if (!ShipStatus.Instance.enabled) return true;
        bool isGhostConversion = roleType is RoleTypes.CrewmateGhost or RoleTypes.ImpostorGhost;
        if (isGhostConversion)
        {
            var ghostRoles = new Dictionary<PlayerControl, RoleTypes>();
            foreach (var seer in Main.AllPlayerControls)
                ghostRoles[seer] = RoleView.Ghost(target, seer);
            if (ghostRoles.All(kvp => kvp.Value == RoleTypes.CrewmateGhost))
            {
                roleType = RoleTypes.CrewmateGhost;
            }
            else if (ghostRoles.All(kvp => kvp.Value == RoleTypes.ImpostorGhost))
            {
                roleType = RoleTypes.ImpostorGhost;
            }
            else
            {
                foreach ((var seer, var role) in ghostRoles)
                {
                    Logger.Info($"Desync {targetName} =>{role} for{seer.GetNameWithRole()}", "PlayerControl.RpcSetRole");
                    var capTarget = target;
                    var capRole = role;
                    var capSeer = seer;
                    RunGhostRoleSync(() =>
                    {
                        capTarget.RpcSetRoleDesync(capRole, capSeer.GetClientId());
                    }, "DelayedGhostRoleSyncDesync");
                }
                return false;
            }
        }

        if (isGhostConversion)
        {
            var capTarget2 = target;
            var capRoleType = roleType;
            // 本編の死 (AssignRoleOnDeath) は canOverride を false で送る。false の SetRole は本編の客でその人の roleAssigned を立て、
            // 以後その人への幽霊でない SetRole (復活・暗転対策の頭数合わせ・死体の合わせ直し) を全部捨てさせるので、true で送る
            RunGhostRoleSync(() =>
            {
                capTarget2.RpcSetRoleNormal(capRoleType, canOverrideRole: true);
            }, "DelayedGhostRoleSyncNormal");
        }
        else
        {
            target.RpcSetRoleNormal(roleType, canOverrideRole);
        }

        return false;
    }
}
[HarmonyPatch(typeof(PlayerControl), nameof(PlayerControl.Die))]
[PatchBundle(PatchBundles.Standard)]
public static class PlayerControlDiePatch
{
    public static void Postfix(PlayerControl __instance)
    {
        if (AmongUsClient.Instance.AmHost)
        {
            PetAbility.RemovePet(__instance);
            bool wasKillerOnOwnScreen = !__instance.AmOwner
                && RoleView.TryGetOnScreen(__instance, __instance, out var ownRole) && RoleView.IsKillerRole(ownRole);
            RoleView.OnDied(__instance);
            if (wasKillerOnOwnScreen) KeepCrewGhost(__instance);
        }
    }

    static void KeepCrewGhost(PlayerControl pc)
    {
        var id = pc.PlayerId;
        _ = new LateTask(() =>
        {
            var target = Utils.GetPlayerById(id);
            if (target == null || target.IsAlive() || target.Data == null || target.Data.Disconnected) return;
            if (GameEndChecker.BlocksRoleSend || !GameStates.IsInGame) return;
            if (RoleView.Ghost(target, target) != RoleTypes.CrewmateGhost || !Utils.HasTasks(target.Data, true)) return;
            if (RoleView.SendIfChanged(target, target, RoleTypes.CrewmateGhost))
                Logger.Info($"{target.GetNameWithRole().RemoveHtmlTags()} は本人の画面が Impostor 系のまま死んだので、クルーの幽霊を送り直した", "KeepCrewGhost");
        }, 0.3f, "KeepCrewGhost");
    }
}
[HarmonyPatch(typeof(PlayerControl), nameof(PlayerControl.CheckUseZipline))]
[PatchBundle(PatchBundles.Standard)]
public static class PlayerControlCheckUseZiplinePatch
{
    public static bool Prefix(PlayerControl target, ZiplineBehaviour ziplineBehaviour, bool fromTop)
    {
        if (AmongUsClient.Instance.AmHost)
        {
            if (Options.FungleCanUseZiplineFromTop.GetBool() && fromTop) return false;
            if (Options.FungleCanUseZiplineFromUnder.GetBool() && !fromTop) return false;
        }

        return true;
    }
    public static void Postfix(PlayerControl target, bool fromTop, bool __runOriginal)
    {
        if (!__runOriginal) return;
        Roles.Neutral.Spelunker.OnZiplineUsed(target, fromTop);
        ClientBodySync.OnZiplineUsed(target);
    }
}
[HarmonyPatch(typeof(PlayerControl), nameof(PlayerControl.CheckSporeTrigger))]
[PatchBundle(PatchBundles.Standard)]
public static class PlayerControlCheckSporeTriggerPatch
{
    public static bool Prefix()
    {
        return !Options.FungleCanSporeTrigger.GetBool();
    }
}