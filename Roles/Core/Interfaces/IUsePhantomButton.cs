using TownOfHostL.Modules;
using AmongUs.GameOptions;
using HarmonyLib;
using Hazel;
using System.Collections.Generic;
using UnityEngine;

namespace TownOfHostL.Roles.Core.Interfaces;

public interface IUsePhantomButton
{
    public static Dictionary<byte, float> IPPlayerKillCooldown = new();
    public void Init(PlayerControl player)
    {
        if (!IPPlayerKillCooldown.TryAdd(player.PlayerId, 0))
        {
            IPPlayerKillCooldown[player.PlayerId] = 0;
            return;
        }
        Logger.Info($"{player.Data?.PlayerName}:ファントムワンクリに追加", "IusePhantomButton");
    }
    public void FixedUpdate(PlayerControl player)
    {
        if (!player.IsAlive()) return;
        if (player.RoleAs<IUsePhantomButton>() is IUsePhantomButton)
            if (!GameStates.Intro && GameStates.InGame && GameStates.IsInTask && !GameStates.IsMeeting)
            {
                if (player.inVent) return;
                if (IPPlayerKillCooldown.TryGetValue(player.PlayerId, out var now))
                {
                    var killcool = now + Time.fixedDeltaTime;
                    IPPlayerKillCooldown[player.PlayerId] = killcool;
                }
                else Init(player);
            }
    }

    public static float GetRemainingKillCooldown(PlayerControl player)
    {
        IPPlayerKillCooldown.TryGetValue(player.PlayerId, out var turnTimer);
        Main.AllPlayerKillCooldown.TryGetValue(player.PlayerId, out var killCooldown);

        if (MeetingStates.FirstMeeting && PlayerState.GetByPlayerId(player.PlayerId) is { FirstKillCooldown: > 0f } first)
            killCooldown = first.FirstKillCooldown;
        else if (MeetingStates.FirstMeeting
            && !Options.FixFirstKillCooldown.GetBool()
            && killCooldown > 10f
            && PlayerState.GetByPlayerId(player.PlayerId)?.Is10secKillButton == true)
            killCooldown = 10f;

        var cooldown = killCooldown - turnTimer;
        return cooldown <= 1f ? 0.005f : cooldown;
    }

    public void CheckOnClick(ref bool AdjustKillCooldown, ref bool? ResetCooldown)
    {
        if (!UseOneclickButton)
        {
            AdjustKillCooldown = true;
            return;
        }
        (this as RoleBase)?.MarkAbilityButtonUsed();
        OnClick(ref AdjustKillCooldown, ref ResetCooldown);
    }
    public abstract void OnClick(ref bool AdjustKillCooldown, ref bool? ResetCooldown);
    public bool UseOneclickButton => true;
    public bool IsPhantomRole => true;

    public bool IsresetAfterKill => true;

    public bool SyncAbilityCooldownWithKillCooldown => false;

    public void SetSyncedAbilityCooldown(float cooldown) { }
}

public static class PhantomButton
{
    public static bool CheckVanish(PlayerControl player, IUsePhantomButton pb)
    {
        if (player.PlayerId == PlayerControl.LocalPlayer.PlayerId) return false;
        var AdjustKillCooldown = true;
        bool? ResetCooldown = true;
        pb.CheckOnClick(ref AdjustKillCooldown, ref ResetCooldown);

        float cooldown = IUsePhantomButton.GetRemainingKillCooldown(player);
        if (pb.SyncAbilityCooldownWithKillCooldown) pb.SetSyncedAbilityCooldown(cooldown);
        Logger.Info($"Use:{player.GetNameWithRole()}", "PhantomButton");
        if (AdjustKillCooldown)
        {
            Main.AllPlayerKillCooldown[player.PlayerId] = cooldown < 10 ? cooldown : cooldown * 2;
            player.SyncSettings();
        }
        if (player.LacksClient("Phantom OneClick")) return false;
        var writer = CustomRpcSender.Create("Phantom OneClick", SendOption.None);
        writer.StartMessage(player.GetClientId());
        if (ResetCooldown is not null)
        {
            writer.StartRpc(player.NetId, (byte)RpcCalls.SetRole) // 画面の表は送った後で覚える (下の Record)
                .Write((ushort)RoleTypes.Impostor)
                .Write(true)
                .EndRpc();
            if (pb.IsPhantomRole)
            {
                writer.StartRpc(player.NetId, (byte)RpcCalls.SetRole) // 画面の表は送った後で覚える (下の Record)
                    .Write((ushort)RoleTypes.Phantom)
                    .Write(true)
                    .EndRpc();
            }
        }
        if (AdjustKillCooldown && 10 < cooldown)
        {
            writer.StartRpc(player.NetId, (byte)RpcCalls.MurderPlayer)
                .WriteNetObject(player)
                .Write((int)MurderResultFlags.FailedProtected)
                .EndRpc();
        }
        if (ResetCooldown is true && pb.IsPhantomRole)
        {
            writer.StartRpc(player.NetId, (byte)RpcCalls.ProtectPlayer)
                .WriteNetObject(player)
                .Write(0)
                .EndRpc();
        }
        writer.EndMessage();
        writer.SendMessage();
        if (ResetCooldown is not null) Modules.RoleView.Record(player, player, pb.IsPhantomRole ? RoleTypes.Phantom : RoleTypes.Impostor);
        if (ResetCooldown is true && pb.IsPhantomRole) Modules.AbilityCooldownClock.Restart(player);
        player.ResetKillCooldown();
        if (AdjustKillCooldown)
        {
            Main.AllPlayerKillCooldown[player.PlayerId] = cooldown;
            IUsePhantomButton.IPPlayerKillCooldown[player.PlayerId] = 0f;
            if (PlayerState.GetByPlayerId(player.PlayerId) is { } state) state.FirstKillCooldown = 0f;
        }
        return false;
    }

    public static void OnKill(PlayerControl killer)
    {
        if (killer == null) return;
        if (IUsePhantomButton.IPPlayerKillCooldown.ContainsKey(killer.PlayerId)) IUsePhantomButton.IPPlayerKillCooldown[killer.PlayerId] = 0f;
        if (PlayerState.GetByPlayerId(killer.PlayerId) is not { } state) return;
        state.Is10secKillButton = false;
        state.FirstKillCooldown = 0f;
    }

    public static void OnStartMeeting()
    {
        if (!AmongUsClient.Instance.AmHost) return;
        foreach (var pc in Main.AllAlivePlayerControls)
        {
            if (pc.RoleAs<IUsePhantomButton>() is not IUsePhantomButton) continue;
            Main.AllPlayerKillCooldown.TryGetValue(pc.PlayerId, out var before);
            pc.ResetKillCooldown();
            if (Main.AllPlayerKillCooldown.TryGetValue(pc.PlayerId, out var after) && after != before) pc.SyncSettings();
        }
    }

    public static void HandlePhantomClick(PlayerControl player, IUsePhantomButton pb)
    {
        bool AdjustKillCooldown = true;
        bool? ResetCooldown = true;
        pb.CheckOnClick(ref AdjustKillCooldown, ref ResetCooldown);
        float cooldown = IUsePhantomButton.GetRemainingKillCooldown(player);
        if (pb.SyncAbilityCooldownWithKillCooldown) pb.SetSyncedAbilityCooldown(cooldown);
        if (AdjustKillCooldown)
        {
            Main.AllPlayerKillCooldown[player.PlayerId] = cooldown;
            IUsePhantomButton.IPPlayerKillCooldown[player.PlayerId] = 0f;
            if (PlayerState.GetByPlayerId(player.PlayerId) is { } state) state.FirstKillCooldown = 0f;
            player.SetKillTimer(cooldown);
            player.SyncSettings();
        }
        if (ResetCooldown == true) player.Data.Role.SetCooldown();
    }
}

[HarmonyPatch(typeof(AbilityButton), nameof(AbilityButton.DoClick))]
[TownOfHostL.Core.Modes.PatchBundle(TownOfHostL.Core.Modes.PatchBundles.Standard)]
static class PhantomButtonDoClickPatch
{
    public static bool Prefix(AbilityButton __instance)
    {
        if (!AmongUsClient.Instance.AmHost) return true;
        var player = PlayerControl.LocalPlayer;
        if (player == null || HudManager._instance.AbilityButton.isCoolingDown
            || !player.CanMove || !player.IsAlive()) return true;
        if (player.RoleAs<IUsePhantomButton>() is not IUsePhantomButton pb || !pb.UseOneclickButton) return true;

        __instance.OverrideColor(Palette.DisabledGrey);
        _ = new LateTask(() => __instance.OverrideColor(Palette.EnabledColor), 0.07f, "");
        PhantomButton.HandlePhantomClick(player, pb);
        return false;
    }
}
