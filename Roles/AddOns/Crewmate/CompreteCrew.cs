using System;
using System.Linq;
using System.Collections.Generic;
using UnityEngine;
using TownOfHostL.Attributes;
using TownOfHostL.Roles.Core;

namespace TownOfHostL.Roles.AddOns.Crewmate
{
    public static class CompreteCrew
    {
        public static readonly AddOnInfo Info = new(
            CustomRoles.CompleteCrew,
            AddOnGroup.Crewmate,
            "#ffff00",
            setupOptions: SetupCustomOption,
            flags: RoleFlags.FirstWriteAddOn | RoleFlags.DontSelectLoyalty,
            chatCommand: "コンプリートクルー",
            prefixKey: "Complete-");

        public static List<byte> playerIdList = new();
        public static void SetupCustomOption()
        {
            Options.SetupRoleOptions(TabGroup.Addons, CustomRoles.CompleteCrew);
            Options.SetUpAddOnOptions(CustomRoles.CompleteCrew, TabGroup.Addons);
        }
        // 試合ごとに空にする (戻さないと前の試合で付いた人数が残り、2 試合目から付かなくなる)
        [GameModuleInitializer]
        public static void Init()
        {
            playerIdList = new();
        }
        public static void Add(byte playerId)
        {
            if (!playerIdList.Contains(playerId)) playerIdList.Add(playerId);
        }
        public static bool IsThisRole(byte playerId) => playerIdList.Contains(playerId);

        public static bool CanBeCompreteCrew(PlayerControl pc)
           => pc.IsAlive()
           && !IsThisRole(pc.PlayerId)
           && pc.GetPlayerTaskState().IsTaskFinished
           && pc.Is(CustomRoleTypes.Crewmate);

        public static void OnCompleteTask(PlayerControl pc)
        {
            if (!AmongUsClient.Instance.AmHost) return;
            if (!CustomRoles.CompleteCrew.IsEnable() || playerIdList.Count >= CustomRoles.CompleteCrew.GetCount()) return;
            if (!CanBeCompreteCrew(pc)) return;

            pc.RpcSetCustomRole(CustomRoles.CompleteCrew);
            if (AmongUsClient.Instance.AmHost)
            {
                if (Options.AddOnBuffAssign[CustomRoles.CompleteCrew].GetBool() || Options.AddOnDebuffAssign[CustomRoles.CompleteCrew].GetBool())
                {
                    foreach (var Addon in Enum.GetValues(typeof(CustomRoles)).Cast<CustomRoles>().Where(x => x.IsAddOn()))
                    {
                        if (RoleSet.Has(Addon) && Options.AddOnRoleOptions.TryGetValue((CustomRoles.CompleteCrew, Addon), out var option) && option.GetBool())
                        {
                            AddOnValues.NoteGranted(pc.PlayerId, Addon, pc.Is(Addon));
                            pc.RpcSetCustomRole(Addon);
                        }
                    }
                }
                Add(pc.PlayerId);
                pc.SyncSettings();
                Utils.NotifyRoles();
            }
        }

    }
}