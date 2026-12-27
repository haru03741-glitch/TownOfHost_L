using System.Collections.Generic;
using System.Linq;
using AmongUs.GameOptions;
using HarmonyLib;
using Hazel;
using TownOfHostL.Roles.Core;
using UnityEngine;

namespace TownOfHostL.Roles.Crewmate;

public sealed class Locksmith : PortedRole
{
    public static readonly SimpleRoleInfo RoleInfo =
        SimpleRoleInfo.Create(
            typeof(Locksmith),
            player => new Locksmith(player),
            CustomRoles.Locksmith,
            () => RoleTypes.Engineer,
            CustomRoleTypes.Crewmate,
            (int)Options.offsetId.Hamo + 12933,
            SetupOptionItem,
            "ls",
            "#DAA520",
            introSound: () => GetIntroSound(RoleTypes.Engineer)
        );

    public Locksmith(PlayerControl player)
    : base(
        RoleInfo,
        player
    )
    {
        count = OptionCount.GetInt();
        cooldown = OptionCooldown.GetFloat();
        canOpenDoor = OptionCanOpenDoor.GetBool();
        IsInfinity = count is 0;

        sealedVents = new List<int>();
        banishedPlayers = new Dictionary<byte, float>();
        isBooting = false;
        cooldownTimer = 0f;
    }

    private static OptionItem OptionCount;
    private static OptionItem OptionCooldown;
    private static OptionItem OptionCanOpenDoor;

    private float cooldown;
    private float cooldownTimer;
    static bool canOpenDoor;
    static bool IsInfinity;
    int count;

    public static List<int> SealedVentsStatic = new List<int>();
    private List<int> sealedVents;
    private Dictionary<byte, float> banishedPlayers;
    private bool isBooting;

    enum OptionName
    {
        OptionCount,
        Cooldown,
        LocksmithCanOpenDoor
    }

    private static void SetupOptionItem()
    {
        OptionCount = IntegerOptionItem.Create(
            RoleInfo, OptionName.OptionCount,
            new(0, 5, 1), 2, false)
            .SetZeroNotation(OptionZeroNotation.Infinity);

        OptionCooldown = IntegerOptionItem.Create(
            RoleInfo, OptionName.Cooldown,
            new(0, 180, 1), 30, false);

        OptionCanOpenDoor = BooleanOptionItem.Create(
            RoleInfo, OptionName.LocksmithCanOpenDoor,
            true, false);
    }

    public override bool OnEnterVent(PlayerPhysics physics, int ventId)
    {
        if (!CanUseAbility || cooldownTimer > 0f) return false;
        if (sealedVents.Contains(ventId)) return false;

        if (AmongUsClient.Instance.AmHost && !GameStates.CalledMeeting)
        {
            foreach (var p in PlayerControl.AllPlayerControls)
            {
                if (p == null || p.PlayerId == Player.PlayerId || p.Data.IsDead || p.MyPhysics == null) continue;
                var atThisVent = RoleHooks.NowVentId.TryGetValue(p.PlayerId, out var nowVent) && nowVent == ventId;
                if (!atThisVent || (!p.inVent && !RoleHooks.NowVentId.ContainsKey(p.PlayerId))) continue;
                banishedPlayers[p.PlayerId] = 1.5f;
                BootSafely(p, ventId);
            }
        }
        sealedVents.Add(ventId);
        if (!SealedVentsStatic.Contains(ventId))
        {
            SealedVentsStatic.Add(ventId);
        }

        if (!IsInfinity)
            count--;

        cooldownTimer = cooldown;

        Player.KillFlash();

        if (physics != null)
        {
            Player.inVent = false;
            physics.RpcExitVent(ventId);
        }

        return false;
    }

    /// <summary>塞いだベントに入った人を追い出す (ベントの出入りが客に伝わってから)</summary>
    private static bool OnEnterVentOthersHook(PlayerPhysics physics, int ventId)
    {
        if (AmongUsClient.Instance.AmHost && physics != null && IsSealedFor(physics.myPlayer, ventId))
        {
            var user = physics.myPlayer;
            _ = new LateTask(() => { if (user != null && user.IsAlive() && GameStates.IsInTask) BootSafely(user, ventId); }, 0.5f, "Locksmith.Boot");
            {

            }
            return false;
        }
        return true;
    }

    private static bool IsSealedFor(PlayerControl user, int ventId)
        => SealedVentsStatic.Contains(ventId) && user != null && !user.Is(CustomRoles.Locksmith);

    static void BootSafely(PlayerControl p, int ventId)
    {
        p.MyPhysics.RpcBootFromVent(ventId);
        _ = new LateTask(() =>
        {
            if (p == null || p.MyPhysics == null || p.Data == null || p.Data.IsDead || !GameStates.IsInTask) return;
            if (!p.inVent) return;
            Logger.Info($"{p.Data.PlainName()} がまだベントの中にいるので、もう一度追い出します", "Locksmith");
            p.MyPhysics.RpcBootFromVent(ventId);
        }, 0.6f, "Locksmith.BootAgain", true);
    }
    public override void OnVentilationSystemUpdate(
        PlayerControl user, VentilationSystem.Operation Operation,
        int ventId)
    {
        return;

        if (!AmongUsClient.Instance.AmHost || isBooting) return;
        if (user == null || Is(user)) return;

        if (sealedVents.Contains(ventId))
        {
            if (banishedPlayers.ContainsKey(user.PlayerId) &&
                banishedPlayers[user.PlayerId] > 0f)
            {
                if (user.MyPhysics != null) BootSafely(user, ventId);
                return;
            }

            if (user.MyPhysics != null)
            {
                isBooting = true;
                banishedPlayers[user.PlayerId] = 1.5f;
                BootSafely(user, ventId);
                isBooting = false;
            }
        }
    }
    public override void OnReportDeadBody(PlayerControl reporter, NetworkedPlayerInfo target)
    {
        banishedPlayers.Clear();
    }

    public override void OnFixedUpdate(PlayerControl player)
    {
        if (cooldownTimer > 0f)
            cooldownTimer = Mathf.Max(0f, cooldownTimer - Time.fixedDeltaTime);

        if (GameStates.IsInTask && AmongUsClient.Instance.AmHost &&
            banishedPlayers.Count > 0)
        {
            var keys = banishedPlayers.Keys.ToList();
            foreach (var key in keys)
            {
                if (banishedPlayers[key] > 0f)
                {
                    banishedPlayers[key] -= Time.fixedDeltaTime;
                }
            }
        }

        if (!canOpenDoor || !AmongUsClient.Instance.AmHost ||
            !GameStates.IsInTask || Player == null) return;

        var shipStatus = ShipStatus.Instance;
        DoorsSystemType doorsSystem = null;
        if (shipStatus?.Systems.TryGetValue(
            SystemTypes.Doors, out var system) == true)
        {
            doorsSystem = system.TryCast<DoorsSystemType>();
        }

        if (shipStatus != null && shipStatus.AllDoors != null)
        {
            bool openedDoor = false;

            foreach (var door in shipStatus.AllDoors)
            {
                if (door == null) continue;

                if (!door.IsOpen && Vector2.Distance(
                    Player.transform.position,
                    door.transform.position) < 2.0f)
                {
                    door.SetDoorway(true);
                    openedDoor = true;
                    Logger.Info(
                        $"ドアを自動解錠: {door.Room}",
                        "Locksmith");
                }
            }

            // SetDoorway changes the local door state. Marking the doors
            // system dirty makes the host replicate that state to clients.
            if (openedDoor && doorsSystem != null)
                doorsSystem.IsDirty = true;
        }
    }

    public override bool CanVentMoving(PlayerPhysics physics, int ventId) => false;

    public override string GetProgressText(bool comms = false) =>
        IsInfinity ? "" : Utils.ColorString(
            CanUseAbility ? RoleInfo.RoleColor : Color.gray,
            $"({count})"
        );

    public bool CanUseAbility => IsInfinity || count > 0;
    public override bool CanClickUseVentButton =>
        CanUseAbility && cooldownTimer <= 0f;

    public override string GetAbilityButtonText() =>
        CanUseAbility ? GetString("LocksmithAbility") : "";

    [Attributes.GameModuleInitializer]
    public static void Init() => SealedVentsStatic.Clear();

}
