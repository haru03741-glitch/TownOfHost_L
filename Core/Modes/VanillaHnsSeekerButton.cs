using System;
using System.Collections.Generic;
using AmongUs.GameOptions;
using HarmonyLib;

namespace TownOfHostL.Core.Modes;

[PatchBundle(PatchBundles.VanillaHideAndSeek)]
public static class VanillaHnsSeekerButton
{
    private static readonly Dictionary<byte, RoleTypes> seekers = new();
    private static readonly List<(PlayerControl hider, RoleTypes role, bool canOverride)> pending = new();

    internal static bool HasAbility(RoleTypes role) => role is RoleTypes.Shapeshifter or RoleTypes.Phantom or RoleTypes.GuardianAngel;

    private static bool IsHns => GameOptionsManager.Instance != null && GameOptionsManager.Instance.currentGameMode == GameModes.HideNSeek;

    internal static void Reset()
    {
        seekers.Clear();
        pending.Clear();
    }

    internal static void Flush()
    {
        try
        {
            foreach (var (hider, role, canOverride) in pending)
            {
                if (hider == null || hider.Data == null) continue;
                foreach (var pc in Players.All)
                {
                    if (pc == null || pc.Data == null || pc.Data.Disconnected || pc.AmOwner) continue;
                    var shown = seekers.TryGetValue(pc.PlayerId, out var seekerRole) && HasAbility(seekerRole) ? RoleTypes.Crewmate : role;
                    int clientId = pc.GetClientId();
                    if (clientId < 0) continue;
                    var writer = AmongUsClient.Instance.StartRpcImmediately(hider.NetId, (byte)RpcCalls.SetRole, Hazel.SendOption.Reliable, clientId);
                    writer.Write((ushort)shown);
                    writer.Write(canOverride);
                    AmongUsClient.Instance.FinishRpcImmediately(writer);
                    Modules.RoleView.Note(pc, hider, shown, transient: true);
                }
            }
            if (pending.Count > 0) Logger.Info($"隠れる側 {pending.Count} 人の役職を、能力を持つ鬼にはクルーとして配った", nameof(VanillaHnsSeekerButton));
        }
        catch (Exception ex) { Logger.Exception(ex, nameof(VanillaHnsSeekerButton)); }
        finally { pending.Clear(); }
    }

    [HarmonyPatch(typeof(PlayerControl), nameof(PlayerControl.RpcSetRole))]
    private static class RpcSetRolePatch
    {
        [HarmonyPriority(Priority.LowerThanNormal)]
        public static bool Prefix(PlayerControl __instance, [HarmonyArgument(0)] RoleTypes roleType, [HarmonyArgument(1)] bool canOverrideRole, bool __runOriginal)
        {
            if (!__runOriginal) return true;
            try
            {
                if (!VanillaHnsRules.Assigning || VanillaHnsRoleSwap.Active || !VanillaHnsRules.SeekerHasAbility) return true;
                if (RoleManager.IsImpostorRole(roleType))
                {
                    seekers[__instance.PlayerId] = roleType;
                    return true;
                }
                __instance.StartCoroutine(__instance.CoSetRole(roleType, canOverrideRole));
                pending.Add((__instance, roleType, canOverrideRole));
                return false;
            }
            catch (Exception ex)
            {
                Logger.Exception(ex, nameof(VanillaHnsSeekerButton));
                return true;
            }
        }
    }

    [HarmonyPatch(typeof(EngineerRole), nameof(EngineerRole.Initialize))]
    private static class EngineerInitializePatch
    {
        public static void Postfix([HarmonyArgument(0)] PlayerControl player)
        {
            try
            {
                if (!player || player.AmOwner || !IsHns) return;
                var me = PlayerControl.LocalPlayer;
                var role = me ? me.Data?.Role : null;
                if (role == null || !HasAbility(role.Role) || !role.Ability || !HudManager.InstanceExists) return;
                if (role.TryCast<PhantomRole>() is { } phantom && (phantom.IsInvisible || phantom.IsFading)) return;
                if (me.shapeshifting || me.CurrentOutfitType == PlayerOutfitType.Shapeshifted) return;
                HudManager.Instance.AbilityButton.SetFromSettings(role.Ability);
            }
            catch (Exception ex) { Logger.Exception(ex, nameof(VanillaHnsSeekerButton)); }
        }
    }
}
