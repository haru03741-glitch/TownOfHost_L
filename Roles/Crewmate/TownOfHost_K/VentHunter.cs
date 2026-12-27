using AmongUs.GameOptions;
using Hazel;
using System.Linq;
using System.Collections.Generic;
using UnityEngine;

using TownOfHostL.Roles.Core;
using TownOfHostL.Roles.Core.Interfaces;

namespace TownOfHostL.Roles.Crewmate;

public sealed class VentHunter : PortedRole
{
    public static readonly SimpleRoleInfo RoleInfo =
        SimpleRoleInfo.Create(
            typeof(VentHunter),
            player => new VentHunter(player),
            CustomRoles.VentHunter,
            () => RoleTypes.Engineer,
            CustomRoleTypes.Crewmate,
            (int)Options.offsetId.Hamo + 36400,
            SetupOptionItem,
            "vh",
            "#83FFF2",
            introSound: () => PlayerControl.LocalPlayer.KillSfx
        );
    public VentHunter(PlayerControl player)
    : base(
        RoleInfo,
        player
    )
    {
        count = OptionCount.GetInt();
        cooldown = OptionCooldown.GetInt();
        trapDisappearTime = OptionDisappearTime.GetFloat();
        task = OptionTask.GetFloat();
        Isinfinity = count is 0;
        TrapVents = new();
        Vent = new();
        turnkillcount = 0;
        Holdings.SubscribeShared(CustomRoleManager.OnEnterVentOthers, OnEnterVentOthers);
    }

    private static OptionItem OptionCount;
    private static OptionItem OptionCooldown;
    private static OptionItem OptionDisappearTime;
    private static OptionItem OptionTask;
    static int cooldown;
    static float trapDisappearTime;
    static float task;
    static bool Isinfinity;
    int count;
    int turnkillcount;

    Dictionary<int, float> TrapVents;
    static Dictionary<byte, int> Vent;

    enum OptionName
    {
        VentHunterCount,
        VentHunterTime,
        Cooldown,
        cantaskcount
    }

    private static void SetupOptionItem()
    {
        OptionCount = IntegerOptionItem.Create(RoleInfo, OptionName.VentHunterCount, new(0, 99, 1), 2, false).SetZeroNotation(OptionZeroNotation.Infinity);
        OptionCooldown = IntegerOptionItem.Create(RoleInfo, OptionName.Cooldown, new(0, 120, 1), 30, false);
        OptionDisappearTime = FloatOptionItem.Create(RoleInfo, OptionName.VentHunterTime, new(0, 30, 2.5f), 10, false);
        OptionTask = IntegerOptionItem.Create(RoleInfo, OptionName.cantaskcount, new(0, 99, 1), 5, false);
    }

    public override bool OnEnterVent(PlayerPhysics physics, int ventId)
    {
        if (!CanUseAbility || TrapVents.ContainsKey(ventId)) return false;

        count--;
        var players = Vent.Where(x => x.Value == ventId).Select(x => Utils.GetPlayerById(x.Key));
        var checkKiller = players.Any(x => x.GetRoleClass() is IKiller { CanKill: true });

        if (checkKiller)
        {
            var state = PlayerState.GetByPlayerId(Player.PlayerId);
            state.DeathReason = CustomDeathReason.Counter;
            Kill.Suicide(Player);
            state.SetDead(CustomDeathReason.etc, keepExisting: true);
            Utils.NotifyRoles(SpecifySeer: Player);
            return false;
        }

        TrapVents.Add(ventId, 0f);
        Player.RpcProtectedMurderPlayer();
        Utils.NotifyRoles(SpecifySeer: Player);

        foreach (var pc in players)
            TrapKill(pc);

        if (players.Any())
            Player.RpcProtectedMurderPlayer(Player);

        return false;
    }
    public static bool OnEnterVentOthers(PlayerPhysics physics, int ventId)
    {
        Vent[physics.myPlayer.PlayerId] = ventId;
        return true;
    }
    public override void OnVentilationSystemUpdate(PlayerControl user, VentilationSystem.Operation Operation, int ventId)
    {
        if (!AmongUsClient.Instance.AmHost || Is(user)) return;
        if (Operation is VentilationSystem.Operation.Move)
            Vent[user.PlayerId] = ventId;
        if (Operation is VentilationSystem.Operation.Exit or VentilationSystem.Operation.BootImpostors)
            Vent.Remove(user.PlayerId);

        if (Operation is VentilationSystem.Operation.Enter or VentilationSystem.Operation.Move or VentilationSystem.Operation.Exit)
        {
            if (TrapVents.ContainsKey(ventId))
            {
                TrapKill(user);
            }
        }
    }

    public override bool CanVentMoving(PlayerPhysics physics, int ventId) => false;
    public override string GetProgressText(bool comms = false) => Isinfinity ? "" : Utils.ColorString(CanUseAbility ? RoleInfo.RoleColor : IsTaskCompleted ? Color.red : Color.gray, $"({count})");
    public bool CanUseAbility => (Isinfinity || count > 0) && IsTaskCompleted;
    public bool IsTaskCompleted => MyTaskState.HasCompletedEnoughCountOfTasks((int)task);
    public override bool CanClickUseVentButton => CanUseAbility;

    public void TrapKill(PlayerControl pc)
    {
        if (!pc.IsAlive()) return;
        if (CustomRoleManager.OnCheckMurder(Player, pc, pc, pc, true, false, deathReason: CustomDeathReason.Trap))
            turnkillcount++;
    }

    public override void OnReportDeadBody(PlayerControl reporter, NetworkedPlayerInfo target)
    {
        turnkillcount = 0;
        TrapVents.Clear();
        Vent.Clear();
    }
    public override void OnFixedUpdate(PlayerControl player)
    {
        if (trapDisappearTime == 0) return;
        foreach (var (ventid, time) in TrapVents)
        {
            if (time >= trapDisappearTime)
                TrapVents.Remove(ventid);
            else
                TrapVents[ventid] += Time.fixedDeltaTime;
        }
    }
    public override void ApplyGameOptions(IGameOptions opt)
    {
        AURoleOptions.EngineerCooldown = cooldown;
        AURoleOptions.EngineerInVentMaxTime = 1;
    }
    public override string GetAbilityButtonText() => GetString("VentHunterAbility");
}
