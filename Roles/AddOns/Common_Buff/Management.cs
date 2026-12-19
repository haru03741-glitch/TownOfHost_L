using System.Collections.Generic;
using UnityEngine;
using TownOfHostL.Roles.Core;
using static TownOfHostL.Options;
using TownOfHostL.Attributes;

namespace TownOfHostL.Roles.AddOns.Common;

public static class Management
{
    public static readonly AddOnInfo Info = new(
        CustomRoles.Management,
        AddOnGroup.Buff,
        "#80ffdd",
        "Ｍ",
        setupOptions: SetupCustomOption,
        onAdd: Add,
        flags: RoleFlags.RefreshesNameOnMeetingStart,
        getSuffix: (seer, seen, isMeeting) => GetSuffix(seer, seen, isMeeting),
        chatCommand: "マネジメント",
        assignAtRandom: true);

    private static List<byte> playerIdList = new();

    private static OptionItem OptionSeeNowtask;
    public static bool SeeNowtask;

    public static void SetupCustomOption()
    {
        SetupRoleOptions(TabGroup.Addons, CustomRoles.Management);
        AddOnValues.SetupShared(CustomRoles.Management);
        OptionSeeNowtask = BooleanOptionItem.Create("ManagementSeeNowtask", true, TabGroup.Addons, false);
    }
    [GameModuleInitializer]
    public static void Init()
    {
        playerIdList = new();

        SeeNowtask = OptionSeeNowtask.GetBool();
    }
    public static void Add(byte playerId)
    {
        if (!playerIdList.Contains(playerId))
            playerIdList.Add(playerId);
    }

    public static string GetSuffix(PlayerControl seer, PlayerControl seen = null, bool isForMeeting = false)
    {
        //seenが省略の場合seer
        seen ??= seer;
        if (seer != seen) return "";

        // タスクステート取得
        (int completetask, int alltask) = Utils.GetTasksState();

        // 全体タスク数が見えるか
        bool Value(string name) => AddOnValues.Bool(seer, CustomRoles.Management, name);
        bool canSee = (isForMeeting || !seer.IsAlive() || SeeNowtask && !Value(AddOnValues.MeetingOnly))
            && (Value(AddOnValues.ActiveComms) || !Utils.IsActive(SystemTypes.Comms));
        if (Value(AddOnValues.Percent))
        {
            int percent = alltask <= 0 ? 0 : Mathf.RoundToInt(completetask * 100f / alltask);
            if (Value(AddOnValues.Rough)) percent = Mathf.RoundToInt(percent / 10f) * 10;
            return Utils.ColorString(Color.cyan, $"({(canSee ? percent.ToString() : "?")}%)");
        }
        // 表示する現在のタスク数
        string nowtask = canSee ? completetask.ToString() : "?";

        return Utils.ColorString(Color.cyan, $"({nowtask}/{alltask})");
    }

    public static bool IsEnable => playerIdList.Count > 0;
    public static bool IsThisRole(byte playerId) => playerIdList.Contains(playerId);
}