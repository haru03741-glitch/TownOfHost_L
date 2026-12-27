using System.Linq;
using AmongUs.GameOptions;
using Hazel;
using UnityEngine;

using TownOfHostL.Core;
using TownOfHostL.Modules;
using TownOfHostL.Roles.AddOns;

namespace TownOfHostL.Roles.Core;

/// <summary>TownOfHost-hamo から移した役職が使う小さな道具</summary>
public static class PortedHelpers
{
    public static PlayerState GetPlayerState(this PlayerControl player) => player == null ? null : PlayerState.GetByPlayerId(player.PlayerId);
    public static PlayerState GetPlayerState(this byte playerId) => PlayerState.GetByPlayerId(playerId);

    public static bool IsLovers(this CustomRoles role) => role is CustomRoles.Lovers or CustomRoles.MadonnaLovers or CustomRoles.CupidLovers || role is >= CustomRoles.RedLovers and <= CustomRoles.OneLove;
    public static bool IsLovers(this PlayerControl player) => player != null && player.GetCustomSubRoles().Any(IsLovers);

    /// <summary>付いている恋人の属性 (いなければ NotAssigned)</summary>
    public static CustomRoles GetLoverRole(this PlayerControl player)
        => player == null ? CustomRoles.NotAssigned : player.GetCustomSubRoles().Where(IsLovers).DefaultIfEmpty(CustomRoles.NotAssigned).First();

    public static bool IsBuffAddon(this CustomRoles role) => AddOnList.Get(role)?.Group == AddOnGroup.Buff;
    public static bool IsDebuffAddon(this CustomRoles role) => AddOnList.Get(role)?.Group == AddOnGroup.Debuff;

    /// <summary>役職の能力で配れる属性 (バフとデバフ)。role の人に付けられない物は除く</summary>
    public static CustomRoles[] GivableAddons(this PlayerControl player)
        => AddOnList.All.Where(info => info.Group is AddOnGroup.Buff or AddOnGroup.Debuff && RoleSet.Has(info.Role) && !player.Is(info.Role)
            && !(info.Role == CustomRoles.Loyalty && player.GetCustomRole().HasRoleFlag(RoleFlags.DontSelectLoyalty)))
            .Select(info => info.Role).ToArray();

    /// <summary>属性を 1 つ足す。remove なら外す</summary>
    public static void RpcReplaceSubRole(this PlayerControl player, CustomRoles role, bool remove = false)
    {
        if (!AmongUsClient.Instance.AmHost || player == null || role < CustomRoles.StartAddon) return;
        if (remove) PlayerState.GetByPlayerId(player.PlayerId)?.RemoveSubRole(role);
        else if (!player.Is(role)) player.RpcSetCustomRole(role);
    }

    /// <summary>今の役職のタスク数でタスクを配り直し、進み具合を 0 に戻す (ホスト)</summary>
    public static void GiveNewTasks(this PlayerControl player)
    {
        if (!AmongUsClient.Instance.AmHost || player == null || player.Data == null || player.Data.Disconnected) return;
        var state = player.GetPlayerTaskState();
        state.CompletedTasksCount = 0;
        player.Data.RpcSetTasks(System.Array.Empty<byte>());
        state.AllTasksCount = player.Data.Tasks.Count;
        state.hasTasks = true;
        player.SyncSettings();
        Utils.NotifyRoles();
    }

    /// <summary>これからキルされる target の死体から、seer の画面でだけノイズメーカーの音を鳴らす (BeforeMurderOthers から呼ぶ)</summary>
    public static void SoundDeathTo(this PlayerControl target, PlayerControl seer)
    {
        if (!AmongUsClient.Instance.AmHost || target == null || seer == null || seer.PlayerId == target.PlayerId || seer.GetClientId() < 0) return;
        target.RpcSetRoleDesync(RoleTypes.Noisemaker, seer.GetClientId(), transient: true);
    }

    /// <summary>seer の画面でだけ、player を position に居るように見せる (ホストの手元の位置は動かさない)</summary>
    public static void ShowAt(this PlayerControl player, PlayerControl seer, Vector2 position)
    {
        if (!CanDressFor(player, seer)) return;
        var net = player.NetTransform;
        ushort sid = (ushort)(net.lastSequenceId + 32);
        if (seer.AmOwner)
        {
            net.SnapTo(position, sid);
            return;
        }
        var writer = AmongUsClient.Instance.StartRpcImmediately(net.NetId, (byte)RpcCalls.SnapTo, SendOption.Reliable, seer.GetClientId());
        NetHelpers.WriteVector2(position, writer);
        writer.Write(sid);
        AmongUsClient.Instance.FinishRpcImmediately(writer);
    }

    /// <summary>seer の画面でだけ、player の体の色を変える</summary>
    public static void ShowColorTo(this PlayerControl player, PlayerControl seer, byte color)
    {
        if (!CanDressFor(player, seer)) return;
        if (seer.AmOwner)
        {
            player.RawSetColor(color);
            return;
        }
        var writer = AmongUsClient.Instance.StartRpcImmediately(player.NetId, (byte)RpcCalls.SetColor, SendOption.Reliable, seer.GetClientId());
        writer.Write(player.Data.NetId);
        writer.Write(color);
        AmongUsClient.Instance.FinishRpcImmediately(writer);
    }

    /// <summary>seer の画面でだけ、player の帽子・服・バイザー・ペットを隠す</summary>
    public static void HideCosmeticsFrom(this PlayerControl player, PlayerControl seer)
    {
        if (!CanDressFor(player, seer)) return;
        int color = player.CurrentOutfit.ColorId;
        if (seer.AmOwner)
        {
            player.RawSetHat("", color);
            player.RawSetSkin("", color);
            player.RawSetVisor("", color);
            player.RawSetPet("", color);
            return;
        }
        foreach (var call in new[] { RpcCalls.SetHatStr, RpcCalls.SetSkinStr, RpcCalls.SetVisorStr, RpcCalls.SetPetStr })
        {
            var writer = AmongUsClient.Instance.StartRpcImmediately(player.NetId, (byte)call, SendOption.Reliable, seer.GetClientId());
            writer.Write("");
            writer.Write(player.GetNextRpcSequenceId(call));
            AmongUsClient.Instance.FinishRpcImmediately(writer);
        }
    }

    // 宛先が分からない時に送ると、全員に届いてしまう
    private static bool CanDressFor(PlayerControl player, PlayerControl seer)
        => AmongUsClient.Instance.AmHost && GameStates.IsInGame && player != null && player.Data != null && seer != null && !CustomNetObject.Is(player)
            && (seer.AmOwner || seer.GetClientId() != -1);
}
