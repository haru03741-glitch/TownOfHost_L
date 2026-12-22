using System;
using HarmonyLib;
using TownOfHostL.SettingsUI;

namespace TownOfHostL.Modules;

/// <summary>
/// ロビーの部屋情報の欄 (最大人数・プリセット・プライバシー) の「プリセット」に、本編の「カスタム」の代わりに TOHL のプリセットの名前を出す。
///   今の値と同じ保存プリセット (設定画面の「プリセット」の頁で保存した物) があればその名前を出し、無ければ本編の字のままにする。
/// 保存プリセットとの照らし合わせはファイルを読むので、欄が見えている間だけ、間を空けて行う。
/// </summary>
public static class LobbyPresetLabel
{
    static string matched;      // 今の値と同じ保存プリセット (無ければ null)
    static float nextCheck, nextScan;
    static string shown;
    static int lastState;

    static void Recheck()
    {
        float now = UnityEngine.Time.realtimeSinceStartup;
        if (now < nextCheck) return;
        nextCheck = now + 1.5f;
        // 設定も保存したプリセットも前に照らした時のままなら、ファイルを読み直さない
        int state = PresetStore.State();
        if (state == lastState && nextScan > 0f) return;
        // 前に合っていた物がまだ合っているなら、それだけ見る
        if (matched != null && PresetStore.Matches(matched)) { lastState = state; return; }
        matched = null;
        if (now < nextScan) return;
        nextScan = now + 6f;
        lastState = state;
        foreach (var n in PresetStore.Names())
            if (PresetStore.Matches(n)) { matched = n; break; }
    }

    /// <summary>プリセットを読んだ・保存した直後に呼ぶ (すぐ照らし直す)</summary>
    public static void Invalidate(string name = null)
    {
        matched = name;
        nextCheck = nextScan = 0f;
    }

    [HarmonyPatch(typeof(GameStartManager), nameof(GameStartManager.Update))]
    [TownOfHostL.Core.Modes.PatchBundle(TownOfHostL.Core.Modes.PatchBundles.Settings)]
    static class UpdatePatch
    {
        public static void Postfix(GameStartManager __instance)
        {
            try
            {
                var text = __instance ? __instance.RulesPresetText : null;
                if (!text || !text.gameObject.activeInHierarchy) return;
                if (!AmongUsClient.Instance || !AmongUsClient.Instance.AmHost) return;
                Recheck();
                string name = matched;
                if (string.IsNullOrEmpty(name)) return;
                if (shown != name || text.text != name)
                {
                    shown = name;
                    text.text = name;
                    // 名前は 30 文字まで付けられるので、枠に収まるよう縮める
                    if (!text.enableAutoSizing)
                    {
                        float size = text.fontSize;
                        text.fontSizeMax = size;
                        text.fontSizeMin = size * 0.4f;
                        text.enableAutoSizing = true;
                    }
                    text.enableWordWrapping = false;
                }
            }
            catch (Exception e) { Logger.Exception(e, nameof(LobbyPresetLabel)); }
        }
    }
}
