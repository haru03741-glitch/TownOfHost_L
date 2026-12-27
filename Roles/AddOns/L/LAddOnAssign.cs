using System;
using System.Collections.Generic;
using System.Linq;
using TownOfHostL.Roles.Core;
using TownOfHostL.Roles.Core.Interfaces;

namespace TownOfHostL.Roles.AddOns.Common;

/// <summary>
/// アンケートで作った属性 (L) を配る。付けられる役職が「ベントを使える」「サボタージュを使える」などで決まるので、
/// 役職のクラスを作った後 (CustomRoleManager.CreateInstance の後) に、本当の役職の能力を見て配る。
/// 自覚できない設定の属性は、本人の属性の一覧に入れず、属性のクラスの中だけで持つ
/// </summary>
public static class LAddOnAssign
{
    public static void AssignAll(List<PlayerControl> players)
    {
        if (players == null || players.Count == 0) return;
        try
        {
            // ミニマムはベント・サボタージュを使えなくするので、それを使う人に付く属性より先に配る
            Minimum.Assign(players);
            Locker.Assign(players);
            MechanicalDeafness.Assign(players);
            Suspect.Assign(players);
            MagicBarrier.Assign(players);
            Bipolar.Assign(players);
            Exposure.Assign(players);
            Mistletoe.Assign(players);
            // バウンティゲッサーはキルできる役職に付くので、役職のクラスを作った後に配る
            BountyGuesser.Assign(players);
            Hamo.HamoAddOns.AssignAll(players);
        }
        catch (Exception ex) { Logger.Exception(ex, nameof(LAddOnAssign)); }
    }

    /// <summary>条件に合う人から、決まった数 (配る前の抽選の数) だけ選ぶ</summary>
    public static List<PlayerControl> Pick(CustomRoles role, List<PlayerControl> players, Func<PlayerControl, bool> canHave)
    {
        var count = role.GetRealCount();
        var result = new List<PlayerControl>();
        if (count <= 0) return result;
        var list = players.Where(pc => pc != null && !pc.Is(role) && canHave(pc)).ToList();
        var rnd = IRandom.Instance;
        while (result.Count < count && list.Count > 0)
        {
            var p = list[rnd.Next(list.Count)];
            list.Remove(p);
            result.Add(p);
        }
        return result;
    }

    /// <summary>属性を付ける (見える属性なら本人の属性の一覧に入れる)</summary>
    public static void Give(PlayerControl pc, CustomRoles role, bool visible)
    {
        if (visible) PlayerState.GetByPlayerId(pc.PlayerId).SetSubRole(role);
        Logger.Info($"属性設定:{pc?.Data?.PlayerName} = {pc.GetCustomRole()} + {role}{(visible ? "" : " (自覚なし)")}", "AssignSubRoles");
    }

    /// <summary>陣営の 3 つの分け方 (クルー・インポスターとマッド・ニュートラル)</summary>
    public static int TeamOf(PlayerControl pc)
    {
        var role = pc.GetCustomRole();
        if (role.IsImpostorTeam()) return 1;
        if (role.IsNeutral()) return 2;
        return 0;
    }

    /// <summary>ベントを使える役職か (ベントに居られない役職を除く)</summary>
    public static bool CanVent(PlayerControl pc)
        => pc.CanUseImpostorVentButton() || pc.GetCustomRole().GetRoleTypes() == AmongUs.GameOptions.RoleTypes.Engineer;

    /// <summary>キルできる陣営 (インポスター・キルできるニュートラル) の役職か</summary>
    public static bool IsKillingTeam(PlayerControl pc)
    {
        if (pc.GetRoleClass() is not IKiller killer || !killer.CanKill) return false;
        return pc.Is(CustomRoleTypes.Impostor) || pc.Is(CustomRoleTypes.Neutral);
    }
}
