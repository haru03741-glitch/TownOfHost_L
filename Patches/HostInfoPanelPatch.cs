using System;
using HarmonyLib;

namespace TownOfHostL.Patches;

/// <summary>
/// ロビーの開始ボタンの上の「ホスト: 名前」の欄。TOHL のホストは名前の上にモードなどの行を足しているので、
/// そのままだと 1 行目 (モード) だけが出て名前が隠れる。この欄では 2 行目からの名前だけを出す (Mod を入れた人の画面だけ)。
/// </summary>
[HarmonyPatch(typeof(HostInfoPanel), nameof(HostInfoPanel.Update))]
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
            var lines = s.Replace("\r", "").Split('\n', StringSplitOptions.RemoveEmptyEntries);
            if (lines.Length < 2) return;
            text.text = string.Join(" ", lines[1..]);
        }
        catch (Exception e) { Logger.Exception(e, nameof(HostInfoPanelPatch)); }
    }
}
