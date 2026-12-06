using System;
using HarmonyLib;

namespace TownOfHostL.Patches;

/// <summary>
/// ロビーの開始ボタンの上の「ホスト: 名前」の欄。TOHL のホストは名前の下にモードなどの行を足している
/// (開発者は上に印の行もある) ので、そのままだとモードだけが出て名前が隠れる。この欄では名前の行だけを出す (Mod を入れた人の画面だけ)。
/// </summary>
[HarmonyPatch(typeof(HostInfoPanel), nameof(HostInfoPanel.Update))]
[TownOfHostL.Core.Modes.PatchBundle(TownOfHostL.Core.Modes.PatchBundles.Standard)]
static class HostInfoPanelPatch
{
    public static void Postfix(HostInfoPanel __instance)
    {
        try
        {
            var text = __instance?.playerName;
            if (text == null) return;
            var s = text.text;
            if (string.IsNullOrEmpty(s) || !s.Contains('\n')) return;
            var name = Utils.LobbyChatName(s);
            if (!string.IsNullOrEmpty(name) && name != s) text.text = name;
        }
        catch (Exception e) { Logger.Exception(e, nameof(HostInfoPanelPatch)); }
    }
}
