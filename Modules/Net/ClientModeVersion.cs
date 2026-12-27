using System;
using HarmonyLib;
using Hazel;
using TownOfHostL.Core.Modes;

namespace TownOfHostL.Modules.Net;

[HarmonyPatch, PatchBundle(PatchBundles.Core)]
public static class ClientModeVersion
{
    [HarmonyPatch(typeof(PlayerControl), nameof(PlayerControl.HandleRpc)), HarmonyPrefix]
    public static bool Prefix(PlayerControl __instance, [HarmonyArgument(0)] byte callId, [HarmonyArgument(1)] MessageReader reader)
    {
        if (callId == (byte)CustomRPC.ModClientError)
        {
            ClientErrorReport.Receive(__instance, reader);
            return false;
        }
        if (callId == (byte)CustomRPC.VoiceToolNote)
        {
            VoiceChatTools.Receive(__instance, reader);
            return false;
        }
        if (callId == (byte)CustomRPC.GuessSightShot)
        {
            GuessSight.Receive(__instance, reader);
            return false;
        }
        if (callId == (byte)CustomRPC.AbilityKey)
        {
            AbilityTrigger.Receive(__instance, reader);
            return false;
        }
        if (callId == (byte)CustomRPC.SettingsEdit)
        {
            RemoteSettings.Receive(__instance, reader);
            return false;
        }
        if (callId == (byte)CustomRPC.PackNotice)
        {
            PackNotice.Receive(__instance, reader);
            return false;
        }
        if (callId == (byte)CustomRPC.TitleTradeNote)
        {
            TitleSystem.ReceiveTradeNote(__instance, reader);
            return false;
        }
        if (!TownOfHostL.Core.VanillaHideAndSeek.IsClientMode) return true;
        if (callId == (byte)CustomRPC.RequestRetryVersionCheck) return false;
        var client = AmongUsClient.Instance;
        if (ModClientSync.IsSyncCall(callId))
        {
            if (client != null && __instance != null && __instance.OwnerId == client.HostId)
                ModClientSync.Receive((CustomRPC)callId, reader);
            return false;
        }
        if (callId != (byte)CustomRPC.VersionCheck) return true;
        if (client == null || __instance == null || __instance.OwnerId != client.HostId) return false;
        try
        {
            var sub = MessageReader.Get(reader);
            var version = Version.Parse(sub.ReadString());
            var tag = sub.ReadString();
            var forkId = sub.BytesRemaining > 0 ? sub.ReadString() : Main.OriginalForkId;
            sub.Recycle();
            var pv = new PlayerVersion(version, tag, forkId);
            Main.playerVersion[__instance.PlayerId] = pv;
            ModClientSync.OnHostVersion(pv);
        }
        catch (Exception ex)
        {
            Logger.Warn($"ホストの版を読めませんでした: {ex.Message}", "ClientMode");
        }
        return false;
    }
}
