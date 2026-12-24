using System;
using System.Collections.Generic;
using AmongUs.GameOptions;
using HarmonyLib;
using Il2CppInterop.Runtime;
using TownOfHostL.Core.Modes;
using UnityEngine;

namespace TownOfHostL.Modules;

// 本編は曲と効果音を、鳴らすかどうかに関係なく全部展開して持ち続ける (試合中で 90MB ほど)。
// その場面で鳴らない長い音の中身だけを手放す (試合中で 40MB ほど減る)。音そのものは残るので、鳴らす時は Unity が読み直す。
//   メニューの曲: ロビーと試合の間 / 本編のかくれんぼの曲と音: かくれんぼでない間 / 役職の発表の音: イントロが終わった後から試合が終わるまで
// 役職の発表の音は、ロビーに戻ったら 1 つずつ読み直しておく (イントロで引っかからないように)
static class AudioDiet
{
    enum Phase { None, Menu, Lobby, Match }

    const int MinBytes = 200 * 1024;
    const float MatchDelay = 15f; // イントロが終わってから手放すまで
    const float LobbyDelay = 5f;

    static Phase phase;
    static bool hns, done;
    static float nextCheck, dueAt;
    static readonly Queue<AudioClip> reload = new();

    static Phase Now()
    {
        var client = AmongUsClient.Instance;
        if (!client || !client.AmConnected) return Phase.Menu;
        if (LobbyBehaviour.Instance) return Phase.Lobby;
        if (ShipStatus.Instance && client.IsGameStarted && !GameStates.InIntroScreen) return Phase.Match;
        return Phase.None; // 読み込み中・イントロ・結果の画面では触らない
    }

    static void Tick()
    {
        float now = Time.realtimeSinceStartup;
        if (now < nextCheck) return;
        nextCheck = now + 0.5f;

        var p = Now();
        bool h = GameOptionsManager.Instance != null && GameOptionsManager.Instance.currentGameMode is GameModes.HideNSeek or GameModes.SeekFools;
        if (p != phase || h != hns)
        {
            phase = p;
            hns = h;
            done = false;
            dueAt = now + (p == Phase.Match ? MatchDelay : LobbyDelay);
            reload.Clear();
        }
        if (reload.Count > 0)
        {
            var clip = reload.Dequeue();
            if (clip && clip.loadState == AudioDataLoadState.Unloaded) clip.LoadAudioData();
            return;
        }
        if (done || phase == Phase.None || now < dueAt) return;
        done = true;
        Sweep();
    }

    static bool IsHns(string name) => name.StartsWith("HnS", StringComparison.Ordinal);
    static bool IsReveal(string name) => name.StartsWith("RoleReveal", StringComparison.OrdinalIgnoreCase);

    static bool Unneeded(string name)
        => name == "AmongUsTheme" ? phase != Phase.Menu
        : IsHns(name) ? !hns
        : IsReveal(name) && phase == Phase.Match;

    static void Sweep()
    {
        var playing = new HashSet<IntPtr>();
        foreach (var o in UnityEngine.Object.FindObjectsOfType(Il2CppType.Of<AudioSource>()))
        {
            var source = o.Cast<AudioSource>();
            if (source.isPlaying && source.clip) playing.Add(source.clip.Pointer);
        }
        long freed = 0;
        foreach (var o in Resources.FindObjectsOfTypeAll(Il2CppType.Of<AudioClip>()))
        {
            var clip = o.Cast<AudioClip>();
            long bytes = (long)clip.samples * clip.channels * 2;
            if (bytes < MinBytes || clip.loadType != AudioClipLoadType.DecompressOnLoad) continue;
            // TOHL が作った音は読み直す元が無いので触らない (作った音は preloadAudioData が付かない)
            if (!clip.preloadAudioData) continue;
            var state = clip.loadState;
            var name = clip.name;
            if (Unneeded(name))
            {
                if (state == AudioDataLoadState.Loaded && !playing.Contains(clip.Pointer) && clip.UnloadAudioData()) freed += bytes;
            }
            else if (state == AudioDataLoadState.Unloaded && (IsReveal(name) || IsHns(name) || name == "AmongUsTheme")) reload.Enqueue(clip);
        }
        if (freed > 0 || reload.Count > 0)
            Logger.Info($"{phase}: 使わない音を {freed >> 20}MB 手放した・読み直す音 {reload.Count}", "AudioDiet");
    }

    [PatchBundle(PatchBundles.Core)]
    [HarmonyPatch(typeof(ModManager), nameof(ModManager.LateUpdate))]
    static class DrivePatch
    {
        static void Postfix()
        {
            try { Tick(); }
            catch (Exception e)
            {
                done = true;
                Logger.Warn($"音の片付けに失敗: {e.Message}", "AudioDiet");
            }
        }
    }
}
