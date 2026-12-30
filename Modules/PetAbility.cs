using System;
using System.Collections.Generic;
using HarmonyLib;
using TownOfHostL.Core.Modes;
using TownOfHostL.Modules.Net;
using TownOfHostL.Roles.Core;
using TownOfHostL.Roles.Core.Interfaces;
using UnityEngine;

namespace TownOfHostL.Modules;

public static class PetAbility
{
    public const string DefaultPetId = "pet_test";
    private const float PressInterval = 0.5f;

    private static readonly Dictionary<byte, float> lastPressAt = new();

    [Attributes.GameModuleInitializer]
    public static void Init() => lastPressAt.Clear();

    /// 連打よけ。ペットと能力ボタンで同じ能力が 2 回動かないように、どちらもここを通す
    internal static bool TakePress(PlayerControl pc, float interval)
    {
        float now = Time.realtimeSinceStartup;
        if (lastPressAt.TryGetValue(pc.PlayerId, out var last) && now - last < interval) return false;
        lastPressAt[pc.PlayerId] = now;
        return true;
    }

    public static void Pressed(PlayerControl pc)
    {
        if (!AmongUsClient.Instance.AmHost || pc == null) return;
        var data = pc.Data;
        if (data == null || data.IsDead || data.Disconnected) return;
        if (GameStates.IsLobbyRoom) { LobbyShapeshift.OnPet(pc); return; }
        if (GameStates.IsMeeting || ExileController.Instance) return;
        if (pc.inVent || pc.inMovingPlat || pc.onLadder || pc.walkingToVent) return;
        var anim = pc.MyPhysics?.Animations;
        if (anim != null && (anim.IsPlayingEnterVentAnimation() || anim.IsPlayingAnyLadderAnimation())) return;

        if (!TakePress(pc, PressInterval)) return;

        if (GameOptionsManager.Instance.currentGameMode == AmongUs.GameOptions.GameModes.HideNSeek)
        {
            try
            {
                if (VanillaHnsFreeze.IsFrozen(pc.PlayerId)) return;
                VanillaHnsAbilities.OnPet(pc);
                VanillaHnsPortalMaker.OnPet(pc);
                VanillaHnsMimic.OnPet(pc);
                VanillaHnsFury.OnPet(pc);
                VanillaHnsDash.OnPet(pc);
            }
            catch (Exception ex) { Logger.Exception(ex, "PetAbility"); }
        }

        if (FirstTurnMeeting.BeforeFirstMeeting) return;

        AddonRules.Fire("pet", pc);
        Activate(pc);
    }

    public static void Activate(PlayerControl pc)
    {
        if (pc.GetRoleClass() is not IUsePetButton user || !user.UsesPet || !pc.IsAlive()) return;
        Logger.Info($"{pc.PlayerId} がペットの能力を使った", "PetAbility");
        if (TownOfHostL.Roles.Impostor.Thief.StolenAbility.TryConsume(pc, "ペットの能力")) return;
        (user as RoleBase)?.MarkAbilityButtonUsed();
        try { user.OnPet(); }
        catch (Exception ex) { Logger.Exception(ex, "PetAbility"); }
    }

    public static bool IsPet(string petId)
    {
        if (string.IsNullOrEmpty(petId)) return false;
        return !petId.Equals("pet_EmptyPet", StringComparison.OrdinalIgnoreCase)
            && !petId.Equals("pet_None", StringComparison.OrdinalIgnoreCase)
            && !petId.Equals("none", StringComparison.OrdinalIgnoreCase);
    }

    public static string KeepPet(PlayerControl target, string petId)
    {
        if (IsPet(petId) || !GameStates.IsInGame || GameStates.IsLobby) return petId ?? "";
        var data = target?.Data;
        if (data == null || data.IsDead || data.Disconnected) return petId ?? "";
        return DefaultPetId;
    }

    public static void EnsurePet(PlayerControl pc)
    {
        if (!AmongUsClient.Instance.AmHost) return;
        if (!GameStates.IsInGame || GameStates.IsLobby) return;
        if (pc == null || !pc.IsAlive()) return;
        if (IsPet(pc.Data?.DefaultOutfit?.PetId)) return;
        string petId = Camouflage.PlayerSkins.TryGetValue(pc.PlayerId, out var original) && IsPet(original.PetId) ? original.PetId : DefaultPetId;
        if (SetPet(pc, petId)) Logger.Info($"{pc.Data?.PlayerName} にペットを持たせた: {petId}", "PetAbility");
    }

    public static void RemovePet(PlayerControl pc)
    {
        if (!AmongUsClient.Instance.AmHost || pc?.Data == null || (pc.IsAlive() && !pc.Data.IsDead)) return;
        if (string.IsNullOrEmpty(pc.Data.DefaultOutfit?.PetId)) return;
        if (SetPet(pc, "")) Logger.Info($"{pc.Data.PlayerName} が死んだのでペットを外した", "PetAbility");
    }

    private static bool SetPet(PlayerControl pc, string petId)
    {
        if (Camouflage.PlayerSkins.TryGetValue(pc.PlayerId, out var original)) original.PetId = petId;
        var cur = pc.Data?.DefaultOutfit;
        if (cur == null) return false;
        var outfit = new NetworkedPlayerInfo.PlayerOutfit().Set(cur.PlayerName, cur.ColorId, cur.HatId, cur.SkinId, cur.VisorId, petId, cur.NamePlateId);
        return OutfitSync.Apply(pc, outfit);
    }

    private static void EnsureAll()
    {
        foreach (var pc in Main.AllAlivePlayerControls) EnsurePet(pc);
    }


    [HarmonyPatch(typeof(PlayerControl), nameof(PlayerControl.TryPet)), PatchBundle(PatchBundles.Core)]
    private static class LocalPetPatch
    {
        public static void Prefix(PlayerControl __instance)
        {
            if (!AmongUsClient.Instance.AmHost || !__instance.AmOwner || __instance.petting) return;
            Pressed(__instance);
        }
    }

    [HarmonyPatch(typeof(PlayerPhysics), nameof(PlayerPhysics.HandleRpc)), PatchBundle(PatchBundles.Core)]
    private static class RemotePetPatch
    {
        public static void Prefix(PlayerPhysics __instance, [HarmonyArgument(0)] byte callId)
        {
            if (callId != (byte)RpcCalls.Pet || !AmongUsClient.Instance.AmHost) return;
            Pressed(__instance.myPlayer);
        }
    }

    [HarmonyPatch]
    [PatchBundle(PatchBundles.Standard)]
    private static class IntroPatch
    {
        static System.Reflection.MethodBase TargetMethod() => TownOfHostL.Platform.IntroEndTarget.Method;
        public static void Postfix()
        {
            if (AmongUsClient.Instance.AmHost) EnsureAll();
        }
    }

    [HarmonyPatch(typeof(ExileController), nameof(ExileController.WrapUp))]
    [PatchBundle(PatchBundles.Standard)]
    private static class AfterMeetingPatch
    {
        public static void Postfix()
        {
            if (AmongUsClient.Instance.AmHost) EnsureAll();
        }
    }

    [HarmonyPatch(typeof(MeetingHud), nameof(MeetingHud.Start))]
    [PatchBundle(PatchBundles.Standard)]
    private static class MeetingStartPatch
    {
        public static void Postfix()
        {
            if (!AmongUsClient.Instance.AmHost) return;
            foreach (var pc in Main.AllPlayerControls) RemovePet(pc);
        }
    }
}
