using System;
using System.Threading.Tasks;
using HarmonyLib;
using UnityEngine;
using static TownOfHostL.Translator;

namespace TownOfHostL.Modules;

public static class UpdateNotice
{
    private const string Tag = "UpdateNotice";
    private const float Interval = 600f;

    private static float nextCheck = 60f;
    private static Task<(string Body, string Error)> task;
    private static Version announced;

    private static bool InRoom
        => AmongUsClient.Instance && AmongUsClient.Instance.AmConnected && PlayerControl.LocalPlayer != null && HudManager.InstanceExists;

    private static void Tick()
    {
#if ANDROID
        return;
#endif
        if (Main.BetaBuildURL.Value != "" || Main.IsPrivateBuild) return;

        if (task is { IsCompleted: true })
        {
            var (body, error) = task.Status == TaskStatus.RanToCompletion ? task.Result : (null, task.Exception?.ToString());
            task = null;
            if (body != null)
            {
                ModUpdater.CheckRelease(body, error, false, Constants.GetPlatformType());
                ModUpdater.ShowUpdateButton();
            }
            else Logger.Info($"最新の版を確かめられませんでした: {error}", Tag);
        }

        var now = Time.realtimeSinceStartup;
        if (task == null && now >= nextCheck)
        {
            nextCheck = now + Interval;
            task = Task.Run(() => ModUpdater.FetchRelease(ModUpdater.URL + "/releases/latest"));
        }

        if (!ModUpdater.hasUpdate || ModUpdater.latestVersion == null || !InRoom) return;
        if (announced != null && ModUpdater.latestVersion.CompareTo(announced) <= 0) return;
        announced = ModUpdater.latestVersion;
        Logger.Info($"アップデートを知らせた: v{Main.version} → v{announced}", Tag);
        HostNote.Post(string.Format(GetString("ModUpdate.ChatNotice"), $"v{announced}", $"v{Main.version}"));
    }

#if DEBUG
    public static void DebugPretend(string version)
    {
        ModUpdater.latestVersion = new(version);
        ModUpdater.latestTitle = $"v{version}";
        ModUpdater.hasUpdate = ModUpdater.latestVersion.CompareTo(Main.version) > 0;
        announced = null;
    }
#endif

    [TownOfHostL.Core.Modes.PatchBundle(TownOfHostL.Core.Modes.PatchBundles.Core)]
    [HarmonyPatch(typeof(HudManager), nameof(HudManager.Update))]
    static class HudPatch
    {
        public static void Postfix()
        {
            try { Tick(); }
            catch (Exception e) { Logger.Exception(e, Tag); }
        }
    }

    [TownOfHostL.Core.Modes.PatchBundle(TownOfHostL.Core.Modes.PatchBundles.Core)]
    [HarmonyPatch(typeof(MainMenuManager), nameof(MainMenuManager.LateUpdate))]
    static class MenuPatch
    {
        public static void Postfix()
        {
            try { Tick(); }
            catch (Exception e) { Logger.Exception(e, Tag); }
        }
    }
}
