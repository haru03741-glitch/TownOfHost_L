using System;
using HarmonyLib;
using TownOfHostL.SettingsUI;

namespace TownOfHostL.Modules;

public static class LobbyPresetLabel
{
    static string matched;
    static float nextCheck, nextScan;
    static string shown;
    static int lastState;

    static void Recheck()
    {
        float now = UnityEngine.Time.realtimeSinceStartup;
        if (now < nextCheck) return;
        nextCheck = now + 1.5f;
        int state = PresetStore.State();
        if (state == lastState && nextScan > 0f) return;
        if (matched != null && PresetStore.Matches(matched)) { lastState = state; return; }
        matched = null;
        if (now < nextScan) return;
        nextScan = now + 6f;
        lastState = state;
        foreach (var n in PresetStore.Names())
            if (PresetStore.Matches(n)) { matched = n; break; }
    }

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
