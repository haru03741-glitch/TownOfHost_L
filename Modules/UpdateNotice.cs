using System;
using System.Threading.Tasks;
using HarmonyLib;
using UnityEngine;
using static TownOfHostL.Translator;

namespace TownOfHostL.Modules;

/// <summary>
/// 新しい版が出たら、部屋にいる間にチャットへ自分だけのシステムメッセージで知らせる。
/// ・メニューを開いた時の確かめ (ModUpdater) に加えて、起動している間は 10 分ごとに GitHub の最新の版を確かめる
/// ・知らせるのは 1 つの版につき 1 回 (次に新しい版が出たら、また知らせる)
/// ・試験版の URL (BetaBuildURL) を使っている時は確かめない
/// </summary>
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
        return; // スマホではランチャーが目録から新しい版を入れる (ここで知らせると PC 用の更新のボタンが出る)
#endif
        if (Main.BetaBuildURL.Value != "" || Main.IsPrivateBuild) return;

        // 問い合わせの返事を読む (読むのはメインスレッド。ModUpdater と同じ決まり)
        if (task is { IsCompleted: true })
        {
            var (body, error) = task.Status == TaskStatus.RanToCompletion ? task.Result : (null, task.Exception?.ToString());
            task = null;
            if (body != null)
            {
                ModUpdater.CheckRelease(body, error, false, Constants.GetPlatformType());
                // メニューにいる間に見つかった時も、開き直さずに更新のボタンを出す (メニューの外ではボタンが無いので何もしない)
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
    /// <summary>試験用: 新しい版が出たことにして、すぐ知らせる (DevBridge の updatenotice)</summary>
    public static void DebugPretend(string version)
    {
        ModUpdater.latestVersion = new(version);
        ModUpdater.latestTitle = $"v{version}";
        ModUpdater.hasUpdate = ModUpdater.latestVersion.CompareTo(Main.version) > 0;
        announced = null;
    }
#endif

    // 本編のかくれんぼの間や客の間も知らせるので、どのモードでも当てる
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

    // メニューにいる間も 10 分ごとの確かめを続ける (部屋に入った時にすぐ知らせられるように)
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
