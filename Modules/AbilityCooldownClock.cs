using System.Collections.Generic;
using AmongUs.GameOptions;
using UnityEngine;
using TownOfHostL.Attributes;

namespace TownOfHostL.Modules;

public static class AbilityCooldownClock
{
    private const float ExitVentTime = 0.5f;

    private static readonly Dictionary<byte, float> readyAt = new();

    [GameModuleInitializer]
    public static void Init() => readyAt.Clear();

    public static bool Tracks(RoleTypes role)
        => role is RoleTypes.Engineer or RoleTypes.Shapeshifter or RoleTypes.Phantom;

    public static FloatOptionNames OptionOf(RoleTypes role) => role switch
    {
        RoleTypes.Engineer => FloatOptionNames.EngineerCooldown,
        RoleTypes.Shapeshifter => FloatOptionNames.ShapeshifterCooldown,
        _ => FloatOptionNames.PhantomCooldown,
    };

    public static float Remaining(byte playerId)
        => readyAt.TryGetValue(playerId, out float at) ? Mathf.Max(0f, at - Time.realtimeSinceStartup) : 0f;

    public static void Clear(byte playerId) => readyAt.Remove(playerId);

    public static void ClearAll() => readyAt.Clear();

    public static void Restart(PlayerControl pc, float delay = 0f)
    {
        if (pc == null || pc.AmOwner || !AmongUsClient.Instance.AmHost) return;
        var role = RoleView.Living(pc, pc);
        if (!Tracks(role)) return;
        if (role == RoleTypes.Shapeshifter && Utils.IsActive(SystemTypes.MushroomMixupSabotage))
        {
            readyAt.Remove(pc.PlayerId);
            return;
        }
        float cooldown = PlayerGameOptionsSender.Of(pc.PlayerId)?.SentAbilityCooldown(role) ?? 0f;
        if (cooldown <= 0f) readyAt.Remove(pc.PlayerId);
        else readyAt[pc.PlayerId] = Time.realtimeSinceStartup + delay + cooldown;
    }

    public static void OnExitVent(PlayerControl pc)
    {
        if (pc == null || pc.AmOwner || RoleView.Living(pc, pc) != RoleTypes.Engineer) return;
        Restart(pc, ExitVentTime);
    }

    public static void OnRevertShapeshift(PlayerControl pc)
    {
        if (pc == null || pc.AmOwner || RoleView.Living(pc, pc) != RoleTypes.Shapeshifter) return;
        Restart(pc);
    }

    public static void OnAppear(PlayerControl pc)
    {
        if (pc == null || pc.AmOwner || RoleView.Living(pc, pc) != RoleTypes.Phantom) return;
        Restart(pc);
    }

    public static void OnMushroomMixup()
    {
        foreach (var pc in Main.AllPlayerControls)
            if (pc && !pc.AmOwner && RoleView.Living(pc, pc) == RoleTypes.Shapeshifter) readyAt.Remove(pc.PlayerId);
    }
}
