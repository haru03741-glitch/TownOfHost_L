using System.Collections.Generic;
using System.Linq;
using AmongUs.GameOptions;
using HarmonyLib;
using Hazel;
using UnityEngine;
using TownOfHostL.Attributes;
using TownOfHostL.Modules;
using TownOfHostL.Roles.Core;
using TownOfHostL.Roles.Core.Interfaces;

namespace TownOfHostL;

public static class RoleHooks
{
    static RoleBase[] AllRoles => RoleMerge.All;

    public static void ForEachRole(System.Action<RoleBase> action, string tag)
    {
        foreach (var role in AllRoles)
        {
            try { action(role); }
            catch (System.Exception ex) { Logger.Exception(ex, tag); }
        }
    }

    public static bool InClearAndExile;
    public static readonly Dictionary<byte, byte> NowVentId = new();
    public static readonly List<(byte sendTo, string text, string title)> MeetingStartMessages = new();

    [GameModuleInitializer]
    public static void Init()
    {
        Main.IsActiveSabotage = false;
        Main.SabotageType = SystemTypes.Hallway;
        Main.LastSab = byte.MaxValue;
        Main.SabotageActivetimer = 0;
        InClearAndExile = false;
        NowVentId.Clear();
        MeetingStartMessages.Clear();
        IUsePhantomButton.IPPlayerKillCooldown.Clear();
    }

    public static void OnIntroEnd()
    {
        if (!AmongUsClient.Instance.AmHost) return;
        _ = new LateTask(() =>
        {
            ForEachRole(r => r.OnIntroEnd(), "OnIntroEnd");
            Roles.Core.PortedRole.RefreshColors();
            Modules.AddonRules.OnGameStart();
            foreach (var pc in Main.AllPlayerControls)
            {
                try
                {
                    (pc.RoleAs<IUsePhantomButton>())?.Init(pc);
                    if (!GameMap.IsAirship) { pc.GetRoleClass()?.OnSpawn(true); pc.Extra()?.OnSpawn(true); }
                }
                catch (System.Exception ex) { Logger.Exception(ex, "OnIntroEnd.OnSpawn"); }
            }
        }, 0.5f, "RoleHooks.OnIntroEnd");
    }

    public static void OnExileWrapUp(bool airship)
    {
        if (!AmongUsClient.Instance.AmHost) return;
        if (!airship)
        {
            foreach (var pc in Main.AllPlayerControls)
            {
                try { pc.GetRoleClass()?.OnSpawn(); pc.Extra()?.OnSpawn(); }
                catch (System.Exception ex) { Logger.Exception(ex, "OnExileWrapUp.OnSpawn"); }
            }
        }
        // 追放の演出の後、暗転対策の身代わりを戻してから送る (客の演出の締めより前に本人の画面のキル役を増やすと、AntiBlackout の見積もりが外れる)
        _ = new LateTask(() => AntiBlackout.RunAfterRevert(ApplyAfterMeetingRoles), airship ? 0.5f : 1.0f, "RoleHooks.AfterMeetingRole");
    }

    static void ApplyAfterMeetingRoles()
    {
        if (!AmongUsClient.Instance.AmHost || GameStates.IsMeeting || !GameStates.IsInGame) return;
        try { TownOfHostL.Roles.Impostor.Assassin.RestoreHostView(); }
        catch (System.Exception ex) { Logger.Exception(ex, "Assassin.RestoreHostView"); }
        foreach (var pc in Main.AllPlayerControls)
        {
            if (!pc.IsAlive()) continue;
            try
            {
                if (pc.GetRoleClass()?.AfterMeetingRole is not RoleTypes role)
                {
                    GavelAbility.AfterMeeting(pc);
                    continue;
                }
                if ((pc.RoleAs<IUsePhantomButton>())?.IsPhantomRole is false && role is RoleTypes.Phantom) role = RoleTypes.Impostor;
                RoleView.SendIfChanged(pc, pc, role);
            }
            catch (System.Exception ex) { Logger.Exception(ex, "AfterMeetingRole"); }
        }
    }

    public static void OnAirshipSpawn(PlayerControl player)
    {
        if (!AmongUsClient.Instance.AmHost || player == null) return;
        player.GetRoleClass()?.OnSpawn(MeetingStates.FirstMeeting);
        player.Extra()?.OnSpawn(MeetingStates.FirstMeeting);
        _ = new LateTask(() => Roles.AddOns.Hamo.HamoAddOns.AntiTeleporter.Return(player.PlayerId), 0.8f, "AntiTeleporter.Airship");
    }

    public static void CompleteSabotage()
    {
        if (!AmongUsClient.Instance.AmHost) return;
        if (Main.SabotageType is SystemTypes.Hallway) return;
        if (!Main.IsActiveSabotage) return;
        GameLog.OnSabotageFixed(Main.SabotageType);
        Main.IsActiveSabotage = false;
        Main.SabotageActivetimer = 0;
        ForEachRole(r => r.AfterSabotage(Main.SabotageType), "AfterSabotage");
    }

    public static void OnFixSabotage(PlayerControl player, byte amount)
    {
        if (!AmongUsClient.Instance.AmHost || player == null) return;
        ForEachRole(r => r.OnFixSabotage(player, Main.SabotageType, amount), "OnFixSabotage");
    }

    public static byte PeekByte(MessageReader msgReader)
    {
        var r = MessageReader.Get(msgReader);
        try { return r.ReadByte(); }
        finally { r.Recycle(); }
    }

    public static bool CanVentMoving(PlayerPhysics physics, int ventId)
        => !TownOfHostL.Roles.AddOns.Common.Locker.Has(physics?.myPlayer)
           && (physics?.myPlayer?.GetRoleClass()?.CanVentMoving(physics, ventId) ?? true)
           && (physics?.myPlayer?.Extra()?.CanVentMoving(physics, ventId) ?? true);

    public static bool CheckAnyVote(byte srcPlayerId, byte suspectPlayerId, PlayerControl voter)
    {
        var balancer = Roles.Crewmate.Balancer.Id;
        foreach (var pc in Main.AllPlayerControls)
        {
            if (pc.GetRoleClass() is not RoleBase role) continue;
            if (balancer != 255
                && !(suspectPlayerId == srcPlayerId || suspectPlayerId == Roles.Crewmate.Balancer.target1 || suspectPlayerId == Roles.Crewmate.Balancer.target2)
                && !pc.Is(CustomRoles.Balancer)
                && Roles.Crewmate.Balancer.OptionCanMeetingAbility.GetBool()) continue;
            if (GavelAbility.ReplacesVote(role, voter)) continue;
            try { if (!role.CheckAnyVote(suspectPlayerId, voter)) return false; }
            catch (System.Exception ex) { Logger.Exception(ex, "CheckAnyVote"); }
        }
        return true;
    }

    public static bool VotingResults(ref NetworkedPlayerInfo exiled, ref bool isTie, Dictionary<byte, int> votedCounts, byte[] mostVotedPlayers)
    {
        var skip = false;
        foreach (var role in AllRoles)
        {
            try
            {
                if (role.VotingResults(ref exiled, ref isTie, votedCounts, mostVotedPlayers, InClearAndExile))
                    skip = true;
            }
            catch (System.Exception ex) { Logger.Exception(ex, "VotingResults"); }
        }
        return skip;
    }

    public static void OnMeetingStart()
    {
        if (!AmongUsClient.Instance.AmHost) return;
        Roles.Ghost.GhostRoles.OnMeetingStart();
        Roles.AddOns.Hamo.HamoAddOns.OnMeetingStart();
        var sends = MeetingStartMessages.ToArray();
        MeetingStartMessages.Clear();
        var messages = new List<string>();
        ForEachRole(r =>
        {
            var m = r.MeetingAddMessage();
            if (!string.IsNullOrEmpty(m)) messages.Add(m);
        }, "MeetingAddMessage");
        if (!string.IsNullOrEmpty(MeetingVoteManager.Voteresult))
        {
            messages.Add(MeetingVoteManager.Voteresult);
            MeetingVoteManager.Voteresult = "";
        }
        if (sends.Length == 0 && messages.Count == 0) return;
        _ = new LateTask(() =>
        {
            foreach (var (sendTo, text, title) in sends) Utils.SendMessage(text, sendTo, title);
            foreach (var m in messages) Utils.SendMessage(m);
        }, 3.5f, "RoleHooks.MeetingStartMessages");
    }
}

public partial class Main
{
    public static bool IsActiveSabotage;
    public static SystemTypes SabotageType;
    public static byte LastSab = byte.MaxValue;
    public static float SabotageActivetimer;
}

[HarmonyPatch(typeof(PlayerPhysics), nameof(PlayerPhysics.CoExitVent))]
[TownOfHostL.Core.Modes.PatchBundle(TownOfHostL.Core.Modes.PatchBundles.Standard)]
static class ExitVentHookPatch
{
    public static void Prefix(PlayerPhysics __instance)
    {
        if (__instance?.myPlayer == null) return;
        RoleHooks.NowVentId.Remove(__instance.myPlayer.PlayerId);
        if (AmongUsClient.Instance.AmHost)
        {
            Modules.VentCage.OnExitVent(__instance);
            Modules.AbilityCooldownClock.OnExitVent(__instance.myPlayer);
        }
    }
}

[HarmonyPatch(typeof(SabotageSystemType), nameof(SabotageSystemType.UpdateSystem))]
[TownOfHostL.Core.Modes.PatchBundle(TownOfHostL.Core.Modes.PatchBundles.Standard)]
static class SabotageStartHookPatch
{
    [HarmonyPriority(Priority.First)]
    public static void Prefix([HarmonyArgument(1)] MessageReader msgReader, out (byte type, bool wasActive) __state)
    {
        var type = RoleHooks.PeekByte(msgReader);
        __state = (type, Utils.IsActive((SystemTypes)type));
    }
    public static void Postfix([HarmonyArgument(0)] PlayerControl player, (byte type, bool wasActive) __state, bool __runOriginal)
    {
        if (!__runOriginal || !AmongUsClient.Instance.AmHost || player == null) return;
        if (__state.wasActive || !Utils.IsActive((SystemTypes)__state.type)) return;
        if (!Main.IsActiveSabotage) GameLog.OnSabotage(player, (SystemTypes)__state.type);
        Main.SabotageType = (SystemTypes)__state.type;
        Main.IsActiveSabotage = true;
        Main.LastSab = player.PlayerId;
        Main.SabotageActivetimer = 0;
    }
}
[HarmonyPatch(typeof(ShipStatus), nameof(ShipStatus.FixedUpdate))]
[TownOfHostL.Core.Modes.PatchBundle(TownOfHostL.Core.Modes.PatchBundles.Standard)]
static class SabotageTimerHookPatch
{
    public static void Postfix()
    {
        if (Main.IsActiveSabotage && GameStates.IsInTask) Main.SabotageActivetimer += Time.fixedDeltaTime;
    }
}
[HarmonyPatch]
[TownOfHostL.Core.Modes.PatchBundle(TownOfHostL.Core.Modes.PatchBundles.Standard)]
static class FixSabotageHookPatch
{
    static IEnumerable<System.Reflection.MethodBase> TargetMethods()
    {
        yield return AccessTools.Method(typeof(ReactorSystemType), nameof(ReactorSystemType.UpdateSystem));
        yield return AccessTools.Method(typeof(SwitchSystem), nameof(SwitchSystem.UpdateSystem));
        yield return AccessTools.Method(typeof(HqHudSystemType), nameof(HqHudSystemType.UpdateSystem));
        yield return AccessTools.Method(typeof(HudOverrideSystemType), nameof(HudOverrideSystemType.UpdateSystem));
        yield return AccessTools.Method(typeof(LifeSuppSystemType), nameof(LifeSuppSystemType.UpdateSystem));
        yield return AccessTools.Method(typeof(HeliSabotageSystem), nameof(HeliSabotageSystem.UpdateSystem));
    }
    [HarmonyPriority(Priority.First)]
    public static void Prefix([HarmonyArgument(1)] MessageReader msgReader, out byte __state)
        => __state = RoleHooks.PeekByte(msgReader);
    public static void Postfix([HarmonyArgument(0)] PlayerControl player, byte __state, bool __runOriginal)
    {
        if (!__runOriginal) return;
        RoleHooks.OnFixSabotage(player, __state);
        if (AmongUsClient.Instance.AmHost && Main.IsActiveSabotage && !Utils.IsActive(Main.SabotageType)) RoleHooks.CompleteSabotage();
    }
}
[HarmonyPatch]
[TownOfHostL.Core.Modes.PatchBundle(TownOfHostL.Core.Modes.PatchBundles.Standard)]
static class SabotageCompleteHookPatch
{
    static IEnumerable<System.Reflection.MethodBase> TargetMethods()
    {
        yield return AccessTools.Method(typeof(ElectricTask), nameof(ElectricTask.Complete));
        yield return AccessTools.Method(typeof(HeliCharlesTask), nameof(HeliCharlesTask.Complete));
        yield return AccessTools.Method(typeof(HqHudOverrideTask), nameof(HqHudOverrideTask.Complete));
        yield return AccessTools.Method(typeof(MushroomMixupSabotageTask), nameof(MushroomMixupSabotageTask.Complete));
        yield return AccessTools.Method(typeof(NoOxyTask), nameof(NoOxyTask.Complete));
        yield return AccessTools.Method(typeof(ReactorTask), nameof(ReactorTask.Complete));
        yield return AccessTools.Method(typeof(HudOverrideTask), nameof(HudOverrideTask.Complete));
    }
    public static void Postfix() => RoleHooks.CompleteSabotage();
}

[HarmonyPatch(typeof(VentilationSystem), nameof(VentilationSystem.UpdateSystem))]
[TownOfHostL.Core.Modes.PatchBundle(TownOfHostL.Core.Modes.PatchBundles.EveryMode)]
static class VentilationSystemHookPatch
{
    public static void Prefix([HarmonyArgument(0)] PlayerControl player, [HarmonyArgument(1)] MessageReader msgReader)
    {
        if (!AmongUsClient.Instance.AmHost || player == null) return;
        VentilationSystem.Operation op;
        byte ventId;
        {
            var r = MessageReader.Get(msgReader);
            r.ReadUInt16();
            op = (VentilationSystem.Operation)r.ReadByte();
            ventId = r.ReadByte();
            r.Recycle();
        }
        RoleHooks.NowVentId[player.PlayerId] = ventId;
        VentRewire.OnOperation(player, op, ventId);
        RoleHooks.ForEachRole(r => r.OnVentilationSystemUpdate(player, op, ventId), "OnVentilationSystemUpdate");
    }
}
[HarmonyPatch(typeof(Vent), nameof(Vent.TryMoveToVent))]
[TownOfHostL.Core.Modes.PatchBundle(TownOfHostL.Core.Modes.PatchBundles.Standard)]
static class TryMoveToVentHookPatch
{
    public static bool Prefix(Vent __instance, ref bool __result)
    {
        if (!AmongUsClient.Instance.AmHost) return true;
        var pc = PlayerControl.LocalPlayer;
        if (pc == null || RoleHooks.CanVentMoving(pc.MyPhysics, __instance.Id)) return true;
        __result = false;
        return false;
    }
}
