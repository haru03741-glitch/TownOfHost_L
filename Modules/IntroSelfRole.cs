using System;
using System.Collections.Generic;
using AmongUs.GameOptions;
using TownOfHostL.Attributes;
using TownOfHostL.Roles.Core;
using UnityEngine;

namespace TownOfHostL.Modules;

public static class IntroSelfRole
{
    private const float MinHold = 9f;
    private const float Cap = 15f;

    private static readonly HashSet<byte> pending = new();
    private static readonly HashSet<byte> crew = new();
    private static readonly HashSet<byte> cooled = new();
    private static float startedAt;

    [GameModuleInitializer]
    public static void Init()
    {
        pending.Clear();
        crew.Clear();
        cooled.Clear();
        startedAt = 0f;
    }

    public static bool AppliesTo(PlayerControl pc)
    {
        var role = pc.GetScreenRole();
        return role.GetRoleInfo()?.IsDesyncImpostor == true && (role.IsCrewmate() || role.IsMadmate())
            && RoleView.IsKillerRole(RoleView.SelfRole(pc));
    }

    public static bool IsPending(PlayerControl pc) => pc != null && pending.Contains(pc.PlayerId);

    public static bool HasOwnCooldowns(PlayerControl pc) => pc != null && (pending.Contains(pc.PlayerId) || cooled.Contains(pc.PlayerId));

    public static bool ShowsCrew(PlayerControl pc) => IsPending(pc) && crew.Contains(pc.PlayerId);

    public static void HoldForPage(PlayerControl pc)
    {
        if (!IntroRolePage.ForEveryone || !IntroRolePage.Plan(pc, keepsRole: true)) return;
        pending.Add(pc.PlayerId);
    }

    public static void Begin(PlayerControl pc)
    {
        if (crew.Count == 0)
        {
            startedAt = Time.realtimeSinceStartup;
            float mark = startedAt;
            _ = new LateTask(() =>
            {
                if (startedAt == mark && !WaitsMeeting) ReleaseAll(false);
            }, Cap, "IntroSelfRole.Cap");
        }
        pending.Add(pc.PlayerId);
        crew.Add(pc.PlayerId);
        pc.RpcSetRoleDesync(RoleTypes.Crewmate, pc.GetClientId(), transient: true);
        IntroRolePage.Plan(pc, keepsRole: false);
    }

    // 初手会議がある時は、イントロの終わり際に役職を送ると湧けずに暗転するので、会議の後の配り直しに任せる (TownOfHost-K と同じ)
    public static bool WaitsMeeting => Options.firstturnmeeting && !SuddenDeath.Active;

    public static void DeferToMeeting()
    {
        if (!WaitsMeeting) return;
        foreach (var id in new List<byte>(pending))
        {
            if (IntroRolePage.IsPlanned(id)) continue;
            pending.Remove(id);
            var pc = Utils.GetPlayerById(id);
            if (pc != null) RoleView.RestoreLiving(pc, pc, RoleView.SelfRole(pc));
        }
    }

    public static void OnHostIntroEnd()
    {
        if (pending.Count == 0 || WaitsMeeting) return;
        float wait = startedAt + MinHold - Time.realtimeSinceStartup;
        if (wait <= 0f)
        {
            ReleaseAll(true);
            return;
        }
        float mark = startedAt;
        _ = new LateTask(() =>
        {
            if (startedAt == mark) ReleaseAll(false);
        }, wait, "IntroSelfRole.Release");
    }

    public static void ReleaseAll(bool cooldownsFollow, bool withPages = false)
    {
        if (pending.Count == 0) return;
        var ids = new List<byte>();
        foreach (var id in pending)
            if (withPages || !IntroRolePage.IsPlanned(id)) ids.Add(id);
        foreach (var id in ids) pending.Remove(id);
        if (!AmongUsClient.Instance.AmHost || !GameStates.IsInGame) return;
        foreach (var id in ids)
        {
            try { Release(id, cooldownsFollow); }
            catch (Exception ex) { Logger.Exception(ex, nameof(IntroSelfRole)); }
        }
    }

    public static void ReleaseOne(byte playerId)
    {
        if (!pending.Remove(playerId)) return;
        if (!AmongUsClient.Instance.AmHost || !GameStates.IsInGame) return;
        try { Release(playerId, false); }
        catch (Exception ex) { Logger.Exception(ex, nameof(IntroSelfRole)); }
    }

    private static void Release(byte playerId, bool cooldownsFollow)
    {
        var pc = Utils.GetPlayerById(playerId);
        if (pc == null || !pc.IsAlive() || pc.GetClientId() < 0 || GameEndChecker.BlocksRoleSend)
        {
            IntroRolePage.Cancel(playerId);
            return;
        }
        var role = RoleView.SelfRole(pc);
        if (!IntroRolePage.End(pc, role))
        {
            pc.RpcSetRoleDesync(role, pc.GetClientId());
            pc.RpcSetRoleDesync(role, pc.GetClientId());
        }
        if (cooldownsFollow) return;

        TaskTurnChat.Reopen(pc);

        cooled.Add(playerId);
        if (GameMap.IsAirship && PlayerState.GetByPlayerId(pc.PlayerId)?.HasSpawned != true) return;
        pc.RpcResetAbilityCooldown(channel: ExtendedPlayerControl.IntroCooldownChannel);
        _ = new LateTask(() =>
        {
            if (pc == null || !GameStates.IsInTask || !pc.IsAlive()) return;
            InitialKillCooldown.Start(pc, 2f, ExtendedPlayerControl.IntroCooldownChannel);
        }, 2f, "IntroSelfRole.KillCooldown");
    }
}
