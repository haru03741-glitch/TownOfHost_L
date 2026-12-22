using System;
using System.Collections.Generic;
using UnityEngine;

using TownOfHostL.Attributes;
using TownOfHostL.Roles.Core;
using static TownOfHostL.Options;

namespace TownOfHostL.Roles.AddOns.Crewmate
{
    public static class Workhorse
    {
        public static readonly AddOnInfo Info = new(
            CustomRoles.Workhorse,
            AddOnGroup.Crewmate,
            "#00ffff",
            setupOptions: SetupCustomOption,
            flags: RoleFlags.FirstWriteAddOn,
            chatCommand: "ワークホース");

        public static Color RoleColor => Utils.GetRoleColor(CustomRoles.Workhorse);
        public static List<byte> playerIdList = new();
        private static OptionItem OptionAssignOnlyToCrewmate;
        private static OptionItem OptionNumLongTasks;
        private static OptionItem OptionNumShortTasks;
        public static bool AssignOnlyToCrewmate;
        public static int NumLongTasks;
        public static int NumShortTasks;
        public static void SetupCustomOption()
        {
            SetupRoleOptions(TabGroup.Addons, CustomRoles.Workhorse);
            OptionAssignOnlyToCrewmate = BooleanOptionItem.Create("AssignOnlyTo%role%", true, TabGroup.Addons, false).SetParent(CustomRoleSpawnChances[CustomRoles.Workhorse]);
            OptionAssignOnlyToCrewmate.ReplacementDictionary = new Dictionary<string, string> { { "%role%", Utils.ColorString(Palette.CrewmateBlue, Utils.GetRoleName(CustomRoles.Crewmate)) } };
            OptionNumLongTasks = IntegerOptionItem.Create("WorkhorseNumLongTasks", new(0, 5, 1), 1, TabGroup.Addons, false).KeepRule().SetParent(CustomRoleSpawnChances[CustomRoles.Workhorse])
                .SetValueFormat(OptionFormat.Pieces);
            OptionNumShortTasks = IntegerOptionItem.Create("WorkhorseNumShortTasks", new(0, 5, 1), 1, TabGroup.Addons, false).KeepRule().SetParent(CustomRoleSpawnChances[CustomRoles.Workhorse])
                .SetValueFormat(OptionFormat.Pieces);
        }
        [GameModuleInitializer]
        public static void Init()
        {
            playerIdList = new();

            AssignOnlyToCrewmate = OptionAssignOnlyToCrewmate.GetBool();
            NumLongTasks = OptionNumLongTasks.GetInt();
            NumShortTasks = OptionNumShortTasks.GetInt();
        }
        public static void Add(byte playerId)
        {
            playerIdList.Add(playerId);
        }
        public static bool IsEnable => playerIdList.Count > 0;
        public static bool IsThisRole(byte playerId) => playerIdList.Contains(playerId);
        public static (bool, int, int) TaskData => (false, NumLongTasks, NumShortTasks);
        private static bool IsAssignTarget(PlayerControl pc)
        {
            if (!pc.IsAlive() || IsThisRole(pc.PlayerId)) return false;
            var taskState = pc.GetPlayerTaskState();
            if (taskState.CompletedTasksCount < taskState.AllTasksCount) return false;
            if (!Utils.HasTasks(pc.Data)) return false;
            if (AssignOnlyToCrewmate) //クルーメイトのみ
                return pc.Is(CustomRoles.Crewmate);
            //タスク上書きオプションが無く、タスクを終えて能力が開く役職でもない (足すと「全部終えた」が取り消される)
            return !OverrideTasksData.AllData.ContainsKey(pc.GetCustomRole())
                && pc.GetCustomRole() is not (CustomRoles.Notary or CustomRoles.Waymarker or CustomRoles.Witness or CustomRoles.Repeater);
        }
        public static bool OnCompleteTask(PlayerControl pc)
        {
            if (!CustomRoles.Workhorse.IsPresent() || playerIdList.Count >= CustomRoles.Workhorse.GetRealCount()) return true;
            if (!IsAssignTarget(pc)) return true;

            pc.RpcSetCustomRole(CustomRoles.Workhorse);
            var taskState = pc.GetPlayerTaskState();
            taskState.AllTasksCount += NumLongTasks + NumShortTasks;

            if (AmongUsClient.Instance.AmHost)
            {
                Add(pc.PlayerId);
                pc.Data.RpcSetTasks(Array.Empty<byte>()); //タスクを再配布
                pc.SyncSettings();
                Utils.NotifyRoles();
            }

            return false;
        }
    }
}