using System.Collections.Generic;
using UnityEngine;

using TownOfHostL.Roles.Core;
using TownOfHostL.Attributes;
using static TownOfHostL.Options;

namespace TownOfHostL.Roles.AddOns.Common;

public static class Guarding
{
    public static readonly AddOnInfo Info = new(
        CustomRoles.Guarding,
        AddOnGroup.Buff,
        "#8cffff",
        "Ｇ",
        setupOptions: SetupCustomOption,
        onAdd: Add,
        chatCommand: "ガーディング",
        assignAtRandom: true);

    private static List<byte> playerIdList = new();

    // 使ったガードの数
    private static readonly Dictionary<byte, int> used = new();

    public static void SetupCustomOption()
    {
        SetupRoleOptions(TabGroup.Addons, CustomRoles.Guarding);
        AddOnValues.SetupShared(CustomRoles.Guarding);
    }
    [GameModuleInitializer]
    public static void Init()
    {
        playerIdList = new();
        used.Clear();
    }
    public static void Add(byte playerId)
    {
        if (!playerIdList.Contains(playerId))
            playerIdList.Add(playerId);
        CustomRoleManager.AddKillGuard(100, OnCheckMurder);
    }

    /// <summary>残りのガードの回数</summary>
    private static int Left(PlayerControl pc) => playerIdList.Contains(pc.PlayerId)
        ? AddOnValues.Total(pc, CustomRoles.Guarding, AddOnValues.Guards) - used.GetValueOrDefault(pc.PlayerId) : 0;

    /// <summary>
    /// 使用する時true
    /// </summary>
    public static bool OnCheckMurder(MurderInfo info)
    {
        (var killer, var target) = info.AttemptTuple;
        if (Left(target) <= 0) return false;
        // 直接キル出来る役職チェック
        if (killer.GetCustomRole().IsDirectKillRole()) return false;

        killer.RpcProtectedMurderPlayer(target);
        info.CanKill = false;

        used[target.PlayerId] = used.GetValueOrDefault(target.PlayerId) + 1;
        Logger.Info($"{killer.GetNameWithRole()}->{target.GetNameWithRole()}:ガード (残り {Left(target)})", "Guarding");

        return true;
    }
    public static bool IsEnable => playerIdList.Count > 0;
    public static bool IsThisRole(byte playerId) => playerIdList.Contains(playerId);
}