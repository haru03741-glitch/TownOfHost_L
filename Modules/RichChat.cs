using System;
using HarmonyLib;
using Hazel;

namespace TownOfHostL.Modules;

/// <summary>
/// TOHL を入れた客のチャットに、色・太字などのタグを残して送る。
/// 本編の RpcSendChat は送る前に &lt; … &gt; を全部消すので、許すタグ (<see cref="RichText"/>) が入った文の時だけ同じ手順を自分で行う
/// (タグを消した字が空なら送らない → 自分の画面に出す → 全員へ送る)。受け取る側の本編は消さないので、Mod の無い人の画面でも色が付く。
/// ホストの送信は ChatCommandPatch.RpcSendChatPatch が置き換えている (タグはそのまま) ので、ここはホストでない時だけ
/// </summary>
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
