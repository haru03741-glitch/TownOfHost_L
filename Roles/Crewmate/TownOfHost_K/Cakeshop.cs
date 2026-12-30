using System;
using System.Linq;
using System.Collections.Generic;
using HarmonyLib;
using AmongUs.GameOptions;

using TownOfHostL.Roles.Core;
using TownOfHostL.Roles.Core.Interfaces;
using TownOfHostL.Roles.AddOns.Common;
using Hazel;

namespace TownOfHostL.Roles.Crewmate;

public sealed class Cakeshop : PortedRole, INekomata
{
    public static readonly SimpleRoleInfo RoleInfo =
        SimpleRoleInfo.Create(
            typeof(Cakeshop),
            player => new Cakeshop(player),
            CustomRoles.Cakeshop,
            () => RoleTypes.Crewmate,
            CustomRoleTypes.Crewmate,
            (int)Options.offsetId.Hamo + 30800,
            null,
            "cs",
            "#aacbff",
            introSound: () => GetIntroSound(RoleTypes.Crewmate)
        );
    public Cakeshop(PlayerControl player)
    : base(
        RoleInfo,
        player
    )
    {
        Addedaddons.Clear();
        Holdings.Subscribe(CustomRoleManager.LowerOthers, GetLowerTextOthers);
    }

    public Dictionary<byte, CustomRoles> Addedaddons = new();

    public override void AfterMeetingTasks()
    {
        if (!AmongUsClient.Instance.AmHost) return;
        // 役職が外れても走らせる (配った属性を必ず外す)
        _ = new LateTask(() =>
        {
            Logger.Info("あっ、ケーキの効果が切れちゃった!!", nameof(Cakeshop));
            PlayerState.AllPlayerStates.DoIf(
                x => Addedaddons.ContainsKey(x.Key),
                state => Utils.GetPlayerById(state.Key).RpcReplaceSubRole(Addedaddons[state.Key], true));

            if (!Player.IsAlive())
            {
                Addedaddons.Clear();
                return;
            }
            Logger.Info("ケーキちょうど焼けたからあげる!!", nameof(Cakeshop));
            Main.AllAlivePlayerControls.Do(pc =>
            {
                if (pc == null) return;
                var addons = pc.GivableAddons();
                if (addons.Length == 0) return;
                var addon = addons[IRandom.Instance.Next(addons.Length)];
                Addedaddons[pc.PlayerId] = addon;

                pc.RpcChangeRole(addon);
            });
            Utils.NotifyRoles();
        }, 5f, "CakeshopAssign", true);
    }

    public string GetLowerTextOthers(PlayerControl seer, PlayerControl seen = null, bool isForMeeting = false, bool isForHud = false)
    {
        seen ??= seer;
        if (!Player.IsAlive()) return "";
        if (seen != seer) return "";
        if (isForMeeting) return "";
        return Addedaddons.TryGetValue(seen.PlayerId, out var role) ? $"<size=50%>{Utils.ColorString(Utils.GetRoleColor(role), GetString($"{role.Key()}Info"))}</size>" : "";
    }

    public bool DoRevenge(CustomDeathReason deathReason)
        => true;

    public bool IsCandidate(PlayerControl player)
        => true;

    public override void OnDestroy()
    {
        if (CustomWinnerHolder.WinnerTeam is not CustomWinner.Default) return;

        AfterMeetingTasks();
    }

}
