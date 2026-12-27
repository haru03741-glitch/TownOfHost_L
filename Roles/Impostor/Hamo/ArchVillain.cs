using System.Collections.Generic;
using System.Linq;
using AmongUs.GameOptions;
using Hazel;
using UnityEngine;
using TownOfHostL.Roles.Core;
using TownOfHostL.Roles.Core.Interfaces;

namespace TownOfHostL.Roles.Impostor;

public sealed class ArchVillain : PortedRole, IImpostor
{
    public static readonly SimpleRoleInfo RoleInfo =
        SimpleRoleInfo.Create(
            typeof(ArchVillain),
            player => new ArchVillain(player),
            CustomRoles.ArchVillain,
            () => RoleTypes.Impostor,
            CustomRoleTypes.Impostor,
            (int)Options.offsetId.Hamo + 92500,
            SetupOptionItem,
            "avi",
            "#FF0000"
        );

    static OptionItem OptionKillCooldown;
    static OptionItem OptionRevealToMadmate;
    static OptionItem OptionRevealOnGuard;
    enum OptionName { ArchVillainRevealToMadmate, ArchVillainRevealOnGuard }

    static void SetupOptionItem()
    {
        OptionKillCooldown = FloatOptionItem.Create(RoleInfo, GeneralOption.KillCooldown, new(0.5f, 180f, 0.5f), 29.5f, false).SetValueFormat(OptionFormat.Seconds);
        OptionRevealToMadmate = BooleanOptionItem.Create(RoleInfo, OptionName.ArchVillainRevealToMadmate, true, false);
        OptionRevealOnGuard = BooleanOptionItem.Create(RoleInfo, OptionName.ArchVillainRevealOnGuard, true, false);
    }

    public ArchVillain(PlayerControl player) : base(RoleInfo, player)
    {
        cantKillDay = -1;
    }

    public bool CanBeLastImpostor { get; } = false;
    int cantKillDay;
    bool nullifiedThisTurn;
    bool hadPartner;

    public float CalculateKillCooldown() => OptionKillCooldown.GetFloat();
    public bool CanUseKillButton() => Player.IsAlive() && cantKillDay != MeetingStates.Day;

    static bool IsAllowedDeath(CustomDeathReason r) => r is CustomDeathReason.Misfire or CustomDeathReason.Revenge or CustomDeathReason.FollowingSuicide;

    public override void OnIntroEnd()
    {
        if (!AmongUsClient.Instance.AmHost) return;
        // インポスターが自分だけなら、通常のインポスターになる
        var others = Main.AllPlayerControls.Any(p => p.PlayerId != Player.PlayerId && p.GetCustomRole().IsImpostor());
        if (!others)
        {
            Logger.Info("ヴィラン以外のインポスターがいないため、インポスターに置き換え", "ArchVillain");
            Player.RpcChangeRole(CustomRoles.Impostor);
        }
    }

    public override bool OnCheckMurderAsTarget(MurderInfo info)
    {
        if (IsAllowedDeath(info.DeathReason) || info.IsSuicide) return true;
        var killer = info.AttemptKiller;
        nullifiedThisTurn = true;
        killer?.SetKillCooldown();
        if (killer != null && OptionRevealOnGuard.GetBool())
            Utils.SendMessage(string.Format(GetString("ArchVillainRevealed"), Player.Data?.PlayerName), killer.PlayerId, Utils.ColorString(RoleInfo.RoleColor, GetString("ArchVillain")));
        return false;
    }

    public override bool VotingResults(ref NetworkedPlayerInfo Exiled, ref bool IsTie, Dictionary<byte, int> vote, byte[] mostVotedPlayers, bool ClearAndExile)
    {
        if (Exiled == null || Exiled.PlayerId != Player.PlayerId) return false;
        Exiled = null;
        IsTie = false;
        nullifiedThisTurn = true;
        return true;
    }

    public override void AfterMeetingTasks()
    {
        // 無効化した次のターンはキルできない
        // (この処理は日付が進む前に呼ばれるので、次の日 = day + 1。初手会議の直後だけは日付が進まない)
        var dayAdvances = !Options.firstturnmeeting || !MeetingStates.First;
        if (nullifiedThisTurn) cantKillDay = MeetingStates.Day + (dayAdvances ? 1 : 0);
        nullifiedThisTurn = false;
    }

    protected override void OnTick(float seconds)
    {
        if (!Player.IsAlive()) return;
        // 役職を配った直後(他の人の役職がまだ決まる前)や、試合が始まる前・会議中は判定しない。
        // (以前はここで「仲間がいない」と判定され、試合が始まる前に死んでいた)
        if (!GameStates.IsInTask || GameStates.Intro || GameStates.CalledMeeting) return;
        if (Main.AllAlivePlayerControls.Any(p => p.PlayerId != Player.PlayerId && p.GetCustomRole().IsImpostor()))
        {
            hadPartner = true; // 仲間がいたことを覚えておく(仲間が全滅した時だけ後追いする)
            return;
        }
        if (!hadPartner) return;
        var state = PlayerState.GetByPlayerId(Player.PlayerId);
        if (state != null) state.DeathReason = CustomDeathReason.FollowingSuicide;
        Kill.Suicide(Player);
    }

    protected override void RoleNameAsSeen(PlayerControl seer, ref bool enabled, ref Color roleColor, ref string roleText, ref bool addon)
    {
        if (seer == null) return;
        var r = seer.GetCustomRole();
        if (r.IsImpostor() && !r.HasRoleFlag(RoleFlags.LoneImpostor)) enabled = true;
        else if (r.IsMadmate() && OptionRevealToMadmate.GetBool()) enabled = true;
    }

    public override string GetProgressText(bool comms = false)
        => cantKillDay == MeetingStates.Day ? Utils.ColorString(StringHelper.CodeColor("#cccccc"), "×") : "";

}
