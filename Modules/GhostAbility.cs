using System.Collections.Generic;
using AmongUs.GameOptions;

using TownOfHostL.Attributes;
using TownOfHostL.Roles.Core;
using TownOfHostL.Roles.Ghost;
using TownOfHostL.Roles.Neutral;

namespace TownOfHostL.Modules;

/// <summary>守護のボタンを能力に使う役職 (<see cref="GhostAbility.Make"/> で死んだ人に付ける)</summary>
public interface IGhostAbilityUser
{
    void UseGhostAbility(PlayerControl target);
}

/// <summary>死んだ人を守護天使にして、守護のボタンを役職の能力に使う (キョンシー・アルセーヌ・Roles/Ghost の幽霊役職)</summary>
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
    /// <summary>生き返った人を外す (使っていた人なら true)</summary>
    public static bool Forget(byte playerId) => users.Remove(playerId);

    /// <summary>死んだ人に role を付けて守護天使にする。role がふつうの役職なら役職ごと替わる (<see cref="IGhostAbilityUser"/>)</summary>
    public static void Make(PlayerControl pc, CustomRoles role)
    {
        if (!AmongUsClient.Instance.AmHost || pc == null || pc.IsAlive()) return;
        users.Add(pc.PlayerId);
        pc.RpcSetCustomRole(role);
        Logger.Info($"{pc.GetNameWithRole()} = {role}", "GhostAbility");
        // キルの演出が終わる前に役職を変えると、客の画面に幽霊の体が残る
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

    /// <summary>会議の後の役職の張り直しで、幽霊の役職に戻された人をもう一度守護天使にする</summary>
    public static void AfterMeeting()
    {
        GhostRoles.Assign();
        foreach (var id in users)
        {
            var pc = Utils.GetPlayerById(id);
            if (pc != null && !pc.IsAlive()) ToAngel(pc);
        }
    }

    /// <summary>守護のボタンを能力に使ったら true (守護はしない)</summary>
    public static bool TryUse(PlayerControl angel, PlayerControl target)
    {
        if (angel == null || !users.Contains(angel.PlayerId) || angel.IsAlive()) return false;
        if (angel.GetRoleClass() is IGhostAbilityUser user) user.UseGhostAbility(target);
        else if (angel.Is(CustomRoles.Jiangshi)) Jiangshi.UseAbility(angel, target);
        else if (angel.Is(CustomRoles.Arsene)) Arsene.UseAbility(angel, target);
        else if (target != null && target.Data != null) GhostRoles.Of(angel)?.Use(angel, target);
        return true;
    }
}
