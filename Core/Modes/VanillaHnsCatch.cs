using System;
using System.Collections.Generic;
using System.Linq;
using AmongUs.GameOptions;
using HarmonyLib;
using TownOfHostL.Roles.Core;
using UnityEngine;

using static TownOfHostL.Translator;

namespace TownOfHostL.Core.Modes;

[PatchBundle(PatchBundles.VanillaHideAndSeek)]
public static class VanillaHnsCatch
{
    private static readonly Dictionary<byte, float> lockedUntil = new();
    private static readonly Dictionary<byte, float> safeUntil = new();

    private static float Now => Time.realtimeSinceStartup;
    private static float Grace => Options.VanillaHnsCatchGrace.GetInt();
    public static bool Spread => Options.VanillaHnsCatch.GetValue() == 1;
    public static bool Tag => Options.VanillaHnsCatch.GetValue() == 2;
    public static bool Enabled => Spread || Tag;

    internal static void Reset()
    {
        lockedUntil.Clear();
        safeUntil.Clear();
        recoverUntil.Clear();
    }

    internal static void OnBecameSeeker(PlayerControl pc, RoleTypes role)
    {
        lockedUntil[pc.PlayerId] = Now + Grace;
        VanillaHnsIntroNotice.ShowOwn(pc, GetString("VanillaHns.YouBecameSeeker"), 5f);
        if (VanillaHnsFury.Enabled || role == RoleTypes.Phantom) VanillaHideAndSeekRoles.EnsurePet(pc);
    }

    internal static void Protect(byte id) => safeUntil[id] = Now + Grace;

    private const string WhyRecover = "recover";
    private const float RecoverSpeed = 0.4f;
    private static readonly Dictionary<byte, float> recoverUntil = new();

    private static void Recover(PlayerControl seeker)
    {
        int seconds = Options.VanillaHnsCatchCooldown.GetInt();
        if (seconds <= 0) return;
        lockedUntil[seeker.PlayerId] = recoverUntil[seeker.PlayerId] = Now + seconds;
        VanillaHnsSpeed.Set(seeker.PlayerId, WhyRecover, RecoverSpeed);
        VanillaHnsIntroNotice.ShowOwn(seeker, string.Format(GetString("VanillaHns.Caught"), seconds), seconds);
    }

    internal static void Tick()
    {
        foreach (var (id, t) in recoverUntil.ToArray())
        {
            if (Now < t) continue;
            recoverUntil.Remove(id);
            VanillaHnsSpeed.Clear(id, WhyRecover);
        }
    }

    private static void Catch(PlayerControl seeker, PlayerControl target)
    {
        VanillaHnsSpeed.FinishCatch(seeker, target);
        var role = seeker.Data.RoleType;
        if (Tag) VanillaHnsAbilities.End(seeker);
        VanillaHnsRoleSwap.Turn(target, role);
        OnBecameSeeker(target, role);
        if (Tag)
        {
            VanillaHnsRoleSwap.Turn(seeker, RoleTypes.Engineer);
            safeUntil[seeker.PlayerId] = Now + Grace;
            if (VanillaHnsDash.CanDash(seeker)) VanillaHideAndSeekRoles.EnsurePet(seeker);
            VanillaHnsIntroNotice.ShowOwn(seeker, GetString("VanillaHns.YouBecameHider"), 5f);
        }
        else VanillaHnsRules.ApplyTimeOnKill(target);
    }

    [HarmonyPatch(typeof(PlayerControl), nameof(PlayerControl.CheckMurder))]
    private static class MurderPatch
    {
        [HarmonyPriority(Priority.Low)]
        public static bool Prefix(PlayerControl __instance, [HarmonyArgument(0)] ref PlayerControl target, bool __runOriginal)
        {
            if (!__runOriginal || !(VanillaHnsRoleSwap.Active || VanillaHnsFreeze.Enabled) || !AmongUsClient.Instance.AmHost) return true;
            bool caught = false;
            try
            {
                if (!VanillaHnsRoleSwap.IsSeeker(__instance) || __instance.Data.IsDead || !VanillaHnsRoleSwap.IsLivingHider(target)) return true;
                if (VanillaHnsFreeze.Enabled)
                {
                    var aim = VanillaHnsFreeze.Redirect(__instance, target);
                    if (!aim)
                    {
                        __instance.RpcFailedMurderPlayer(target);
                        return false;
                    }
                    target = aim;
                }
                if ((lockedUntil.TryGetValue(__instance.PlayerId, out var locked) && Now < locked)
                    || (safeUntil.TryGetValue(target.PlayerId, out var safe) && Now < safe)
                    || VanillaHnsRoleSwap.IsDisguised(target.PlayerId))
                {
                    __instance.RpcFailedMurderPlayer(target);
                    return false;
                }
                if (!Enabled && !VanillaHnsFreeze.Enabled) return true;
                if (target.inVent || target.inMovingPlat || target.onLadder || __instance.inVent) return true;
                if (VanillaHideAndSeekRoles.RoleOf(target.PlayerId) == CustomRoles.HASTroll) return true;
                if (__instance.Data.RoleType == RoleTypes.Phantom && VanillaHnsAbilities.InUse(__instance.PlayerId)) return true;
                if (Spread && Players.All.Count(VanillaHnsRoleSwap.IsLivingHider) <= 1) return true;
                caught = true;
                if (!Tag) Recover(__instance);
                if (VanillaHnsFreeze.Enabled) VanillaHnsFreeze.Freeze(__instance, target);
                else Catch(__instance, target);
                return false;
            }
            catch (Exception ex)
            {
                Logger.Exception(ex, nameof(VanillaHnsCatch));
                return !caught;
            }
        }
    }
}
