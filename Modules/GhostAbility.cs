using System.Collections.Generic;
using AmongUs.GameOptions;

using TownOfHostL.Attributes;
using TownOfHostL.Roles.Core;
using TownOfHostL.Roles.Ghost;
using TownOfHostL.Roles.Neutral;

namespace TownOfHostL.Modules;

public interface IGhostAbilityUser
{
    void UseGhostAbility(PlayerControl target);
}

public static class GhostAbility
{
    public static readonly AddOnInfo JiangshiInfo = new(CustomRoles.Jiangshi, AddOnGroup.None, "#7986CB",
        applyGameOptions: (_, _) => AURoleOptions.GuardianAngelCooldown = Daoshi.OptionJiangshiCooldown.GetFloat(),
        flags: RoleFlags.FirstWriteAddOn | RoleFlags.DontShowOption | RoleFlags.TasksNotCountedForWin | RoleFlags.NoTeamWin);
    public static readonly AddOnInfo ArseneInfo = new(CustomRoles.Arsene, AddOnGroup.None, "#3b5ba5",
        applyGameOptions: (_, _) => AURoleOptions.GuardianAngelCooldown = Lupin.OptionArseneCooldown.GetFloat(),
        flags: RoleFlags.FirstWriteAddOn | RoleFlags.DontShowOption | RoleFlags.TasksNotCountedForWin | RoleFlags.NoTeamWin);

    private static readonly HashSet<byte> users = new();

    [GameModuleInitializer]
    public static void Init() => users.Clear();

    public static bool IsUser(byte playerId) => users.Contains(playerId);
    public static bool Forget(byte playerId) => users.Remove(playerId);

    public static void Make(PlayerControl pc, CustomRoles role)
    {
        if (!AmongUsClient.Instance.AmHost || pc == null || pc.IsAlive()) return;
        users.Add(pc.PlayerId);
        pc.RpcSetCustomRole(role);
        Logger.Info($"{pc.GetNameWithRole()} = {role.Key()}", "GhostAbility");
        _ = new LateTask(() =>
        {
            if (!users.Contains(pc.PlayerId) || !GameStates.IsInTask || pc == null || pc.IsAlive()) return;
            ToAngel(pc);
        }, 1.4f, "GhostAbility.SetRole");
    }

    private static void ToAngel(PlayerControl pc)
    {
        var body = GhostRoles.Of(pc)?.Body ?? RoleTypes.GuardianAngel;
        pc.RpcSetRole(body, true);
        pc.MarkDirtySettings();
        if (body == RoleTypes.ImpostorGhost) return;
        _ = new LateTask(() => { if (pc != null) pc.RpcResetAbilityCooldown(); }, 0.5f, "GhostAbility.Cooldown");
    }

    public static void AfterMeeting()
    {
        GhostRoles.Assign();
        foreach (var id in users)
        {
            var pc = Utils.GetPlayerById(id);
            if (pc != null && !pc.IsAlive()) ToAngel(pc);
        }
    }

    public static bool TryUse(PlayerControl angel, PlayerControl target)
    {
        if (angel == null || !users.Contains(angel.PlayerId) || angel.IsAlive()) return false;
        if (angel.RoleAs<IGhostAbilityUser>() is IGhostAbilityUser user) user.UseGhostAbility(target);
        else if (angel.Is(CustomRoles.Jiangshi)) Jiangshi.UseAbility(angel, target);
        else if (angel.Is(CustomRoles.Arsene)) Arsene.UseAbility(angel, target);
        else if (target != null && target.Data != null) GhostRoles.Of(angel)?.Use(angel, target);
        return true;
    }
}
