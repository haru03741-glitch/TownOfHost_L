using System.Collections.Generic;
using UnityEngine;
using TownOfHostL.Roles.Core;
using static TownOfHostL.Options;
using TownOfHostL.Attributes;

namespace TownOfHostL.Roles.AddOns.Common;

public static class Refusing
{
    public static readonly AddOnInfo Info = new(
        CustomRoles.Refusing,
        AddOnGroup.Buff,
        "#61b26c",
        "Rf",
        setupOptions: SetupCustomOption,
        onAdd: Add,
        chatCommand: "リフュージング",
        assignAtRandom: true);

    private static List<byte> playerIdList = new();
    private static List<byte> IgnoreExiled = new();

    public static void SetupCustomOption()
    {
        SetupRoleOptions(TabGroup.Addons, CustomRoles.Refusing);
    }
    [GameModuleInitializer]
    public static void Init()
    {
        playerIdList = new();
        IgnoreExiled = new();
    }
    public static void Add(byte playerId)
    {
        if (!playerIdList.Contains(playerId))
            playerIdList.Add(playerId);
        if (!IgnoreExiled.Contains(playerId))
            IgnoreExiled.Add(playerId);
    }
    public static bool EscapesExile(NetworkedPlayerInfo exiled) => exiled != null && IgnoreExiled.Contains(exiled.PlayerId);
    public static void OnEscapedExile(NetworkedPlayerInfo exiled) => IgnoreExiled.Remove(exiled.PlayerId);

    public static bool IsEnable => playerIdList.Count > 0;
    public static bool IsThisRole(byte playerId) => playerIdList.Contains(playerId);
}