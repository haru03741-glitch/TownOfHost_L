using HarmonyLib;

using TownOfHostL.Modules.ClientOptions;

namespace TownOfHostL
{
    [TownOfHostL.Core.Modes.PatchBundle(TownOfHostL.Core.Modes.PatchBundles.Core)]
    [HarmonyPatch(typeof(OptionsMenuBehaviour), nameof(OptionsMenuBehaviour.Start))]
    public static class OptionsMenuBehaviourStartPatch
    {
        private static ClientActionItem ForceJapanese;
        private static ClientActionItem JapaneseRoleName;
        private static ClientActionItem UnloadMod;
        private static ClientActionItem DumpLog;
        private static ClientActionItem OpenLogFolder;
        private static ClientActionItem IsMuteLobbyBGM;
        private static ClientActionItem ModMusic;
        private static ClientActionItem OnlyTohlLobbies;
        private static ClientActionItem CrashWatchdog;
        private static ClientActionItem GuestReportHostLog;
        private static ClientActionItem CompactCrewMeter;
        private static ClientActionItem SettingDemos;
        private static ClientActionItem GuestAutoReturn;
        private static ClientActionItem HideSnow;
        private static ClientActionItem Record;
        private static ClientActionItem InstantReplay;
        private static ClientActionItem OpenRecordFolder;
        private static ClientActionItem RecordSettings;
        private static ClientOptionItem UseAddons;
        private static ClientActionItem SaveCpuInBackground;
        private static ClientActionItem TrimMemory;

        public static void Postfix(OptionsMenuBehaviour __instance)
        {
            if (__instance.DisableMouseMovement == null)
            {
                return;
            }

            if (ForceJapanese == null || ForceJapanese.ToggleButton == null)
            {
                ForceJapanese = ClientOptionItem.Create("ForceJapanese", Main.ForceJapanese, __instance);
            }
            if (JapaneseRoleName == null || JapaneseRoleName.ToggleButton == null)
            {
                JapaneseRoleName = ClientOptionItem.Create("JapaneseRoleName", Main.JapaneseRoleName, __instance);
            }
            if (UnloadMod == null || UnloadMod.ToggleButton == null)
            {
                UnloadMod = ClientActionItem.Create("UnloadMod", ModUnloaderScreen.Show, __instance);
            }
            if (DumpLog == null || DumpLog.ToggleButton == null)
            {
                DumpLog = ClientActionItem.Create("DumpLog", Utils.DumpLog, __instance);
            }
            if (OpenLogFolder == null || OpenLogFolder.ToggleButton == null)
            {
                OpenLogFolder = ClientActionItem.Create("OpenLogFolder", Utils.OpenLogFolder, __instance);
            }
            if (IsMuteLobbyBGM == null || IsMuteLobbyBGM.ToggleButton == null)
            {
                IsMuteLobbyBGM = ClientOptionItem.Create("IsMuteLobbyBGM", Main.IsMuteLobbyBGM, __instance);
            }
            if (ModMusic == null || ModMusic.ToggleButton == null)
            {
                ModMusic = ClientOptionItem.Create("ModMusic", Main.ModMusic, __instance);
            }
            if (OnlyTohlLobbies == null || OnlyTohlLobbies.ToggleButton == null)
            {
                OnlyTohlLobbies = ClientOptionItem.Create("OnlyTohlLobbies", Main.OnlyTohlLobbies, __instance);
            }
            if (CompactCrewMeter == null || CompactCrewMeter.ToggleButton == null)
            {
                CompactCrewMeter = ClientOptionItem.Create("CompactCrewMeter", Main.CompactCrewMeter, __instance, TownOfHostL.SettingsUI.RolePage.RebuildCards);
            }
            if (SettingDemos == null || SettingDemos.ToggleButton == null)
            {
                SettingDemos = ClientOptionItem.Create("SettingDemos", Main.SettingDemos, __instance);
            }
            if (GuestAutoReturn == null || GuestAutoReturn.ToggleButton == null)
            {
                GuestAutoReturn = ClientOptionItem.Create("GuestAutoReturn", Main.GuestAutoReturn, __instance);
            }
            if (UseAddons == null || UseAddons.ToggleButton == null)
            {
                UseAddons = ClientOptionItem.Create("UseAddons", Main.UseAddons, __instance, SettingsUI.AddonsPage.Show);
            }
            if (HideSnow == null || HideSnow.ToggleButton == null)
            {
                HideSnow = ClientOptionItem.Create("HideSnow", Main.HideSnow, __instance);
            }
            if (Modules.Watchdog.IsSupported && (CrashWatchdog == null || CrashWatchdog.ToggleButton == null))
            {
                CrashWatchdog = ClientOptionItem.Create("CrashWatchdog", Main.CrashWatchdog, __instance);
            }

            if (GuestReportHostLog == null || GuestReportHostLog.ToggleButton == null)
            {
                GuestReportHostLog = ClientOptionItem.Create("GuestReportHostLog", Main.GuestReportHostLog, __instance);
            }
            if (SaveCpuInBackground == null || SaveCpuInBackground.ToggleButton == null)
            {
                SaveCpuInBackground = ClientOptionItem.Create("SaveCpuInBackground", Modules.BackgroundFps.On, __instance);
            }
            if (TrimMemory == null || TrimMemory.ToggleButton == null)
            {
                TrimMemory = ClientOptionItem.Create("TrimMemory", Modules.MemoryTrim.On, __instance);
            }
            if (Modules.Recording.ScreenRecorder.IsSupported)
            {
                if (Record == null || Record.ToggleButton == null)
                {
                    Record = ClientActionItem.Create("RecordToggle", Modules.Recording.ScreenRecorder.Toggle, __instance);
                }
                if (InstantReplay == null || InstantReplay.ToggleButton == null)
                {
                    InstantReplay = ClientOptionItem.Create("InstantReplay", Modules.Recording.ScreenRecorder.ReplayOn, __instance, Modules.Recording.ScreenRecorder.OnReplayToggled);
                }
                if (OpenRecordFolder == null || OpenRecordFolder.ToggleButton == null)
                {
                    OpenRecordFolder = ClientActionItem.Create("OpenRecordFolder", Modules.Recording.ScreenRecorder.OpenFolder, __instance);
                }
                if (RecordSettings == null || RecordSettings.ToggleButton == null)
                {
                    RecordSettings = ClientActionItem.Create("RecordSettings", SettingsUI.RecorderPage.Open, __instance);
                }
            }

            if (ModUnloaderScreen.Popup == null)
            {
                ModUnloaderScreen.Init(__instance);
            }
        }
    }

    [TownOfHostL.Core.Modes.PatchBundle(TownOfHostL.Core.Modes.PatchBundles.Core)]
    [HarmonyPatch(typeof(OptionsMenuBehaviour), nameof(OptionsMenuBehaviour.Close))]
    public static class OptionsMenuBehaviourClosePatch
    {
        public static void Postfix()
        {
            if (ClientActionItem.CustomBackground != null)
            {
                ClientActionItem.CustomBackground.gameObject.SetActive(false);
            }
            ModUnloaderScreen.Hide();
        }
    }
}
