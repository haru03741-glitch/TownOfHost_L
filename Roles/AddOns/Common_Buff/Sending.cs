using System.Collections.Generic;
using UnityEngine;
using TownOfHostL.Roles.Core;

using static TownOfHostL.Options;
using static TownOfHostL.Translator;
using static TownOfHostL.Utils;
using TownOfHostL.Attributes;

namespace TownOfHostL.Roles.AddOns.Common;

public static class Sending
{
    public static readonly AddOnInfo Info = new(
        CustomRoles.Sending,
        AddOnGroup.Buff,
        "#883fd1",
        "Sd",
        setupOptions: SetupCustomOption,
        onAdd: Add,
        flags: RoleFlags.LearnsExiledTeam,
        chatCommand: "センディング",
        assignAtRandom: true);

    private static Color RoleColor => Utils.GetRoleColor(CustomRoles.Sending);
    private static List<byte> playerIdList = new();

    private static PlayerControl ExiledPlayer = null;

    public static void SetupCustomOption()
    {
        SetupRoleOptions(TabGroup.Addons, CustomRoles.Sending);
    }
    [GameModuleInitializer]
    public static void Init()
    {
        playerIdList = new();
        ExiledPlayer = null;
    }
    public static void Add(byte playerId)
    {
        if (!playerIdList.Contains(playerId))
            playerIdList.Add(playerId);
    }
    public static void OnExileWrapUp(PlayerControl exiled)
    {
        ExiledPlayer = exiled;
    }
    public static void OnStartMeeting()
    {
        ExiledPlayer = null;
    }
    /// <summary>追放された人がインポスターだったかの文 (名前の下に出す)。追放が無ければ空</summary>
    public static string ExiledTeamText()
    {
        if (ExiledPlayer == null) return string.Empty;

        var ExiledPlayerName = ExiledPlayer.GetRealName(isMeeting: true);
        if (ExiledPlayer.Is(CustomRoleTypes.Impostor))
            return ColorString(RoleColor, string.Format(GetString("isImpostor"), ExiledPlayerName));
        else
            return ColorString(RoleColor, string.Format(GetString("isNotImpostor"), ExiledPlayerName));
    }

    public static bool IsEnable => playerIdList.Count > 0;
    public static bool IsThisRole(byte playerId) => playerIdList.Contains(playerId);
}