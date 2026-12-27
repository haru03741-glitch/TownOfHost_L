using System.Collections.Generic;
using System.Linq;

using TownOfHostL.Attributes;
using TownOfHostL.Core.Modes;
using TownOfHostL.Modules;
using TownOfHostL.Roles.Core;

namespace TownOfHostL.Roles.Ghost;

/// <summary>幽霊役職の一覧と、死んだ人への配り方</summary>
public static class GhostRoles
{
    public static readonly GhostRole[] All =
    {
        new GhostButtoner(), new GhostNoiseSender(), new GhostReseter(), new GhostRumour(), new GhostFloodlight(), new GhostSaboteur(),
        new GhostGuardianAngel(), new GhostInfluencer(), new AsistingAngel(),
        new DemonicTracker(), new DemonicCrusher(), new DemonicVenter(), new DemonicSupporter(),
    };

    // 配った数 (人が抜けても戻さない)
    private static readonly Dictionary<CustomRoles, int> given = new();

    public static IEnumerable<AddOnInfo> Infos => All.Select(g => g.Info);

    public static GhostRole Of(PlayerControl pc) => pc == null ? null : System.Array.Find(All, g => pc.Is(g.Role));
    public static bool IsGhostRole(CustomRoles role) => System.Array.Exists(All, g => g.Role == role);

    [GameModuleInitializer]
    public static void Init()
    {
        given.Clear();
        CustomRoleManager.OnPlayerDeadOthers.Add((_, _) => AssignSoon()); // 役職が外れても残す: 幽霊役職は試合の間ずっと見張る (次の試合の始めにまとめて消える)
        CustomRoleManager.OnPlayerRevivedOthers.Add(OnRevived); // 役職が外れても残す: 幽霊役職は試合の間ずっと見張る (次の試合の始めにまとめて消える)
        foreach (var ghost in All) ghost.Init();
    }

    private static bool Works => AmongUsClient.Instance.AmHost && ModeCatalog.Current is StandardMode;

    private static void AssignSoon()
    {
        if (!Works || !All.Any(g => g.Role.IsPresent())) return;
        // 恋人の後追いなど、同じキルで続けて死ぬ人が出そろってから配る
        _ = new LateTask(() => { if (GameStates.IsInTask && !MeetingStates.MeetingCalled) Assign(); }, 0.3f, "GhostRoles.Assign");
    }

    /// <summary>まだ配っていない幽霊役職を、死んでいる人へ配る</summary>
    public static void Assign()
    {
        if (!Works) return;
        foreach (var ghost in All)
        {
            var left = ghost.Role.GetRealCount() - given.GetValueOrDefault(ghost.Role);
            if (left <= 0) continue;
            var dead = Main.AllPlayerControls.Where(pc => CanReceive(pc) && ghost.Suits(pc)).ToList();
            while (left-- > 0 && dead.Count > 0)
            {
                var pc = dead[IRandom.Instance.Next(dead.Count)];
                dead.Remove(pc);
                given[ghost.Role] = given.GetValueOrDefault(ghost.Role) + 1;
                GhostAbility.Make(pc, ghost.Role);
                Utils.AddGameLog(ghost.Role.ToString(), string.Format(Translator.GetString("GhostRole.log"), pc.ColoredName(),
                    Utils.ColorString(Utils.GetRoleColor(ghost.Role), Utils.GetRoleName(ghost.Role))));
            }
        }
    }

    private static bool CanReceive(PlayerControl pc)
    {
        if (pc == null || pc.IsAlive() || pc.Data == null || pc.Data.Disconnected) return false;
        if (PlayerState.GetByPlayerId(pc.PlayerId) is not { } state || state.DeathReason == CustomDeathReason.Disconnected) return false;
        if (pc.GetCustomRole().IsSpectator() || pc.Is(CustomRoles.GM)) return false;
        if (GhostAbility.IsUser(pc.PlayerId) || TempGhost.IsGhost(pc)) return false;
        // 勝ちの条件が入り組む人には付けない (hamo と同じ)
        if (pc.IsLovers() || pc.Is(CustomRoles.Amanojaku)) return false;
        // 死んだ後もサボタージュを起こせる人は、守護天使にすると起こせなくなる
        return !pc.CanUseSabotageButton() || Options.DeadImpostorCannotSabotage.GetBool();
    }

    private static void OnRevived(byte playerId)
    {
        if (!GhostAbility.Forget(playerId)) return;
        var state = PlayerState.GetByPlayerId(playerId);
        foreach (var ghost in All)
        {
            if (state?.SubRoles.Contains(ghost.Role) != true) continue;
            state.RemoveSubRole(ghost.Role);
            given[ghost.Role] = given.GetValueOrDefault(ghost.Role) - 1;
            ghost.OnLost(playerId);
        }
    }

    public static void CheckWin() => System.Array.ForEach(All, g => (g as AsistingAngel)?.CheckWin());

    public static void OnMeetingStart()
    {
        if (!Works) return;
        foreach (var ghost in All)
        {
            try { ghost.OnMeetingStart(); }
            catch (System.Exception ex) { Logger.Exception(ex, "GhostRoles.OnMeetingStart"); }
        }
    }
}
