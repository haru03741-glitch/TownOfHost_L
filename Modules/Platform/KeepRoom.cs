#if ANDROID
using System;
using System.IO;
using HarmonyLib;
using InnerNet;
using TownOfHostL.Core.Modes;
using UnityEngine;

namespace TownOfHostL.Platform;

// スマホでホストをしている間、ほかのアプリへ切り替えても部屋を止めない。
// 本編は画面から外れるとゲームのループを止めるので、その間に入ってきた人や部屋の人の操作にホストが答えられない。
// ランチャーは印のファイルがある間だけ、ループを止めない作りに切り替え、前面サービスでプロセスを守る。
// ゲームからランチャーのクラスは呼べないので、ランチャーの非公開の領域 (FUSION_APP_DATA_DIR) に印を置いて知らせる。
[PatchBundle(PatchBundles.Core)]
internal static class KeepRoom
{
    // ランチャーとの約束の名前 (変えるとランチャー側と食い違う)
    private const string MarkerName = "OpenHost.KeepRoom";

    private static bool marked;
    private static float nextCheck;

    private static string MarkerPath
    {
        get
        {
            var dir = Environment.GetEnvironmentVariable("FUSION_APP_DATA_DIR");
            return string.IsNullOrEmpty(dir) ? null : Path.Combine(dir, MarkerName);
        }
    }

    private static bool Hosting
    {
        get
        {
            var c = AmongUsClient.Instance;
            return c && c.AmHost && c.NetworkMode == NetworkModes.OnlineGame
                && c.GameState is InnerNetClient.GameStates.Joined or InnerNetClient.GameStates.Started;
        }
    }

    private static void Set(bool want)
    {
        if (want == marked) return;
        var path = MarkerPath;
        if (path == null) return;
        try
        {
            if (want) File.WriteAllText(path, "1");
            else File.Delete(path);
            marked = want;
            Logger.Info($"keep room: {(want ? "on" : "off")}", "KeepRoom");
        }
        catch (Exception e)
        {
            Logger.Warn($"keep room: {e.GetType().Name} {e.Message}", "KeepRoom");
            nextCheck = Time.realtimeSinceStartup + 10f; // 書けない時は何度も試さない
        }
    }

    [HarmonyPatch(typeof(InnerNetClient), nameof(InnerNetClient.FixedUpdate))]
    private static class FixedUpdatePatch
    {
        public static void Postfix()
        {
            if (Time.realtimeSinceStartup < nextCheck) return;
            nextCheck = Time.realtimeSinceStartup + 1f;
            Set(Hosting);
        }
    }

    // 部屋から出た時は次の FixedUpdate を待たずに外す (メニューでループを回し続けない)
    [HarmonyPatch(typeof(AmongUsClient), nameof(AmongUsClient.ExitGame))]
    private static class ExitGamePatch
    {
        public static void Postfix() => Set(false);
    }
}
#endif
