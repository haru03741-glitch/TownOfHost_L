using System;
using HarmonyLib;
using Hazel;

namespace TownOfHostL.Modules;

[TownOfHostL.Core.Modes.PatchBundle(TownOfHostL.Core.Modes.PatchBundles.Core)]
[HarmonyPatch(typeof(PlayerControl), nameof(PlayerControl.RpcSendChat))]
class RichChatSendPatch
{
    public static bool Prefix(PlayerControl __instance, [HarmonyArgument(0)] string chatText, ref bool __result)
    {
        try
        {
            var client = AmongUsClient.Instance;
            if (client == null || client.AmHost || !RichText.HasTag(chatText)) return true;
            string text = RichText.Chat(chatText);
            if (string.IsNullOrWhiteSpace(RichText.Visible(text))) { __result = false; return false; }
            if (client.AmClient && DestroyableSingleton<HudManager>.InstanceExists)
                DestroyableSingleton<HudManager>.Instance.Chat.AddChat(__instance, text);
            var w = client.StartRpcImmediately(__instance.NetId, (byte)RpcCalls.SendChat, SendOption.Reliable, -1);
            w.Write(text);
            client.FinishRpcImmediately(w);
            __result = true;
            return false;
        }
        catch (Exception ex)
        {
            Logger.Warn($"タグ付きのチャットを送れなかった: {ex.Message}", nameof(RichChatSendPatch));
            return true;
        }
    }
}
