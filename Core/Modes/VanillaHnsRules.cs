using System;
using AmongUs.GameOptions;
using HarmonyLib;

namespace TownOfHostL.Core.Modes;

[PatchBundle(PatchBundles.VanillaHideAndSeek)]
public static class VanillaHnsRules
{
    private static bool IsHns => GameOptionsManager.Instance != null && GameOptionsManager.Instance.currentGameMode == GameModes.HideNSeek;

    private static bool assigning;
    internal static bool Assigning => assigning;

    private static RoleTypes SeekerRole => Options.VanillaHnsSeekerRole.GetValue() switch
    {
        1 => RoleTypes.Shapeshifter,
        2 => RoleTypes.Phantom,
        _ => RoleTypes.Impostor,
    };

    internal static bool SeekerHasAbility => SeekerRole is RoleTypes.Shapeshifter or RoleTypes.Phantom;

    [HarmonyPatch(typeof(IGameOptionsExtensions), nameof(IGameOptionsExtensions.GetAdjustedNumImpostors))]
    private static class NumSeekersPatch
    {
        public static void Postfix([HarmonyArgument(1)] int playerCount, ref int __result)
        {
            if (!IsHns || playerCount < 2) return;
            int seekers = Options.VanillaHnsSeekers.GetInt();
            if (assigning) seekers = Math.Max(seekers, VanillaHnsSeekerPick.PendingCount);
            if (VanillaHnsHiddenSeeker.Enabled) seekers = Math.Min(seekers, VanillaHnsSeekerPick.MaxHiddenSeekers);
            // GM は隠れる側に数えない (鬼だけの試合にしない)
            int others = Options.EnableGM.GetBool() ? Math.Max(playerCount - 2, 1) : playerCount - 1;
            __result = Math.Clamp(seekers, 1, others);
        }
    }

    [HarmonyPatch(typeof(RoleManager), nameof(RoleManager.SelectRoles))]
    private static class SelectRolesPatch
    {
        public static void Prefix()
        {
            try
            {
                assigning = AmongUsClient.Instance && AmongUsClient.Instance.AmHost && IsHns;
                if (assigning)
                {
                    VanillaHnsAbilities.Reset();
                    VanillaHnsRoleSwap.Begin();
                    VanillaHnsSpeed.Reset();
                    VanillaHnsFreeze.Reset();
                    VanillaHnsDash.Reset();
                    VanillaHnsCatch.Reset();
                    VanillaHnsRise.Reset();
                    VanillaHnsFury.Reset();
                    VanillaHnsMimic.Reset();
                    VanillaHnsHiddenSeeker.Reset();
                    VanillaHnsSeekerButton.Reset();
                    VanillaHnsSeekerPick.Begin();
                    VanillaHnsSeekerPick.SkipGone();
                }
            }
            catch (Exception ex) { Logger.Exception(ex, nameof(VanillaHnsRules)); }
        }
        [HarmonyPriority(Priority.First)]
        public static void Postfix()
        {
            if (!assigning) return;
            try { VanillaHnsSeekerPick.End(); }
            catch (Exception ex) { Logger.Exception(ex, nameof(VanillaHnsRules)); }
        }
        public static Exception Finalizer(Exception __exception)
        {
            if (assigning)
            {
                VanillaHnsHiddenSeeker.Flush();
                VanillaHnsSeekerButton.Flush();
                VanillaHnsRoleSwap.SendStart();
            }
            assigning = false;
            return __exception;
        }
    }

    [HarmonyPatch(typeof(PlayerControl), nameof(PlayerControl.RpcSetRole))]
    private static class SetRolePatch
    {
        public static void Prefix(PlayerControl __instance, [HarmonyArgument(0)] ref RoleTypes roleType, bool __runOriginal)
        {
            if (!__runOriginal) return;
            if (!AmongUsClient.Instance || !AmongUsClient.Instance.AmHost || !(IsHns || VanillaHnsMeeting.Active)) return;
            var from = roleType;
            if (assigning && roleType == RoleTypes.Impostor) roleType = SeekerRole;
            else if (!assigning && roleType == RoleTypes.CrewmateGhost && Options.VanillaHnsGhostGuard.GetBool() && !VanillaHnsMatch.IsGM(__instance)) roleType = RoleTypes.GuardianAngel;
            if (roleType != from) Logger.Info($"{__instance.Data?.PlayerName}: {from} → {roleType}", nameof(VanillaHnsRules));
        }
    }

    [HarmonyPatch(typeof(HideAndSeekManager), nameof(HideAndSeekManager.OnPlayerDeath))]
    private static class TimeOnKillPatch
    {
        public static void Postfix(HideAndSeekManager __instance, [HarmonyArgument(0)] PlayerControl player)
        {
            if (!AmongUsClient.Instance.AmHost || !player || player.Data?.Role == null || player.Data.Role.IsImpostor || VanillaHnsMatch.IsGM(player) || VanillaHnsMeeting.Active) return;
            try { VanillaHnsRise.OnDeath(player); }
            catch (Exception ex) { Logger.Exception(ex, nameof(VanillaHnsRules)); }
            ApplyTimeOnKill(player);
        }
    }

    [HarmonyPatch(typeof(PlayerControl), nameof(PlayerControl.FixedUpdate))]
    private static class TickPatch
    {
        public static void Postfix(PlayerControl __instance)
        {
            if (__instance != PlayerControl.LocalPlayer || !(VanillaHnsRoleSwap.Active || VanillaHnsFury.Enabled || VanillaHnsFreeze.Enabled || VanillaHnsDash.NeedsTick || VanillaHnsSpeed.NeedsTick) || !IsHns || !AmongUsClient.Instance || !AmongUsClient.Instance.AmHost || !AmongUsClient.Instance.IsGameStarted) return;
            if (!GameManager.Instance || !GameManager.Instance.GameHasStarted || GameManager.Instance.LogicFlow?.TryCast<LogicGameFlowHnS>() is not { } flow) return;
            try
            {
                VanillaHnsMimic.Tick();
                VanillaHnsFury.Tick(flow);
                VanillaHnsRise.Tick(flow);
                VanillaHnsCatch.Tick();
                VanillaHnsFreeze.Tick();
                VanillaHnsDash.Tick();
                VanillaHnsSpeed.Tick();
            }
            catch (Exception ex) { Logger.Exception(ex, nameof(VanillaHnsRules)); }
        }
    }

    internal static void ApplyTimeOnKill(PlayerControl player)
    {
        try
        {
            float sec = Options.VanillaHnsTimeOnKill.GetInt();
            var flow = GameManager.Instance ? GameManager.Instance.TryCast<HideAndSeekManager>()?.LogicFlowHnS : null;
            if (sec == 0f || flow == null) return;
            if (flow.IsFinalCountdown)
            {
                float d = sec > 0f ? Math.Min(sec, Math.Max(0f, flow.totalFinalHideTime - flow.currentFinalHideTime)) : -Math.Min(-sec, Math.Max(0f, flow.currentFinalHideTime));
                if (d != 0f) flow.AdjustFinalEscapeTimer(d);
            }
            else
            {
                float d = sec > 0f ? Math.Min(sec, Math.Max(0f, flow.totalHideTime - flow.currentHideTime)) : -Math.Min(-sec, Math.Max(0f, flow.currentHideTime));
                if (d != 0f) flow.AdjustEscapeTimer(-d, false);
            }
            Logger.Info($"{player.Data.PlayerName} が死んだので残り時間を {sec:+0;-0} 秒", nameof(VanillaHnsRules));
        }
        catch (Exception ex) { Logger.Exception(ex, nameof(VanillaHnsRules)); }
    }
}
