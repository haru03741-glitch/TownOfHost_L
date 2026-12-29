using System;
using System.Collections.Generic;
using AmongUs.GameOptions;
using HarmonyLib;
using TownOfHostL.Attributes;
using TownOfHostL.Modules.SpawnEditor;
using TownOfHostL.Roles.Core;
using UnityEngine;

namespace TownOfHostL.Modules;

public static class FreePlayRole
{
    private static bool ready;

    public static bool Available =>
        GameStates.IsFreePlay && PlayerControl.LocalPlayer && ShipStatus.Instance && !MeetingHud.Instance;

    public static void Prepare()
    {
        if (!Available) return;
        EnsureInit();
        AddMissingPlayers();
    }

    private static void AddMissingPlayers()
    {
        foreach (var pc in Main.AllPlayerControls)
        {
            if (PlayerState.GetByPlayerId(pc.PlayerId) != null) continue;
            AddPlayer(pc);
            pc.ResetKillCooldown();
        }
    }

    private static void AddPlayer(PlayerControl pc)
    {
        int colorId = pc.Data.DefaultOutfit.ColorId;
        PlayerState.Create(pc.PlayerId);
        Main.AllPlayerNames[pc.PlayerId] = pc.Data.PlayerName;
        Main.PlayerColors[pc.PlayerId] = Palette.PlayerColors[Mathf.Clamp(colorId, 0, Palette.PlayerColors.Length - 1)];
        ReportDeadBodyPatch.WaitReport[pc.PlayerId] = new();
        RandomSpawn.CustomNetworkTransformPatch.FirstTP[pc.PlayerId] = false;
        var outfit = pc.Data.DefaultOutfit;
        Camouflage.PlayerSkins[pc.PlayerId] = new NetworkedPlayerInfo.PlayerOutfit().Set(outfit.PlayerName, outfit.ColorId, outfit.HatId, outfit.SkinId, outfit.VisorId, outfit.PetId, outfit.NamePlateId);
        Main.clientIdList.Add(pc.GetClientId());
        bool imp = pc.Data.Role && pc.Data.Role.IsImpostor;
        PlayerState.GetByPlayerId(pc.PlayerId).SetMainRole(imp ? CustomRoles.Impostor : CustomRoles.Crewmate);
    }

    private static void EnsureInit()
    {
        if (ready) return;
        Main.AllPlayerKillCooldown = new Dictionary<byte, float>();
        Main.AfterMeetingDeathPlayers = new();
        Main.clientIdList = new();
        Main.CheckShapeshift = new();
        Main.ShapeshiftTarget = new();
        Main.ShowRoleInfoAtMeeting = new();
        ReportDeadBodyPatch.CannotReportList = new();
        ReportDeadBodyPatch.CannotReportByDeadBodyList = new();
        ReportDeadBodyPatch.DontReportMarkList = new();
        MeetingHudPatch.RevengeTargetPlayer = new();
        RoomOptions.Capture();
        Main.DefaultCrewmateVision = Main.RealOptionsData.GetFloat(FloatOptionNames.CrewLightMod);
        Main.DefaultImpostorVision = Main.RealOptionsData.GetFloat(FloatOptionNames.ImpostorLightMod);
        Main.LastNotifyNames = new();
        Main.PlayerColors = new();
        Main.AllPlayerNames = new();
        RandomSpawn.CustomNetworkTransformPatch.FirstTP = new();

        GameModuleInitializerAttribute.InitializeAll();

        foreach (var pc in Main.AllPlayerControls) AddPlayer(pc);

        MeetingStates.FirstMeeting = true;
        Options.firstturnmeeting = false;
        GameStates.AlreadyDied = false;
        Main.introDestroyed = true;
        Main.IsSetRoleFinished = true;
        GameStates.InGame = true;
        CustomRoleManager.CreateInstance();
        foreach (var pc in Main.AllPlayerControls) pc.ResetKillCooldown();
        ready = true;
    }

    public static bool Become(CustomRoles role, PlayerControl target = null)
    {
        if (!Available || role is CustomRoles.NotAssigned || role.GetRoleInfo() == null && role is not (CustomRoles.Crewmate or CustomRoles.Impostor)) return false;
        try
        {
            EnsureInit();
            var pc = target ? target : PlayerControl.LocalPlayer;
            pc.GetRoleClass()?.Dispose();
            PlayerState.GetByPlayerId(pc.PlayerId).SetMainRole(role);
            RoleManager.Instance.SetRole(pc, role.GetRoleTypes());
            CustomRoleManager.CreateInstance(role, pc);
            pc.GetRoleClass()?.OnSpawn(true);
            pc.ResetKillCooldown();
            pc.SetKillCooldown(1f);
            Utils.SyncAllSettings();
            Utils.NotifyRoles(ForceLoop: true);
            if (pc.AmOwner) RPC.PlaySound(pc.PlayerId, Sounds.TaskComplete);
            Logger.Info($"フリープレイの役職: {pc.PlayerId} → {role.Key()}", "FreePlayRole");
            return true;
        }
        catch (Exception ex)
        {
            Logger.Error($"フリープレイで役職を付けられませんでした: {ex}", "FreePlayRole");
            return false;
        }
    }

    public static void Reset()
    {
        if (!ready) return;
        ready = false;
        GameStates.InGame = false;
    }

    [HarmonyPatch(typeof(ShipStatus), nameof(ShipStatus.Begin))]
    [TownOfHostL.Core.Modes.PatchBundle(TownOfHostL.Core.Modes.PatchBundles.Standard)]
    private static class BeginPatch
    {
        public static void Postfix()
        {
            if (!GameStates.IsFreePlay) return;
            _ = new LateTask(Prepare, 0.5f, "FreePlayRole.Prepare");
        }
    }

    [HarmonyPatch(typeof(InnerNet.InnerNetClient), nameof(InnerNet.InnerNetClient.DisconnectInternal))]
    [TownOfHostL.Core.Modes.PatchBundle(TownOfHostL.Core.Modes.PatchBundles.Standard)]
    private static class DisconnectPatch
    {
        public static void Prefix()
        {
            if (GameStates.IsFreePlay) Reset();
        }
    }
}
