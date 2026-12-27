using System;
using System.Threading.Tasks;
using HarmonyLib;
using UnityEngine;

namespace TownOfHostL.Modules.Music;

public static class MusicPlayer
{
    private const float FadeSeconds = 1.5f;
    private const float CheckInterval = 0.2f;

    private sealed class Deck
    {
        public AudioSource Source;
        public MusicTrack Track;
        public float Gain;
        public float Target;
    }

    private static GameObject root;
    private static readonly Deck[] decks = new Deck[2];
    private static int front;
    private static MusicScene scene = MusicScene.None;
    private static float nextCheckAt;
    private static Task<WavDecoder.Pcm> decoding;
    private static MusicTrack decodingTrack;
    private static MusicTrack lastPlayed;
    private static readonly System.Random random = new();

    public static MusicTrack NowPlaying => decks[front]?.Target > 0f ? decks[front].Track : null;

    public static bool OwnsLobby => scene == MusicScene.Lobby && (NowPlaying != null || decodingTrack != null);

    private static bool Enabled => Main.ModMusic?.Value != false;

    private static MusicScene CurrentScene()
    {
        try
        {
            if (!AmongUsClient.Instance) return MusicScene.None;
            if (UnityEngine.SceneManagement.SceneManager.GetActiveScene().name == "EndGame") { ForgetGame(); return MusicScene.Result; }
            if (LobbyBehaviour.Instance) { ForgetGame(); return Main.IsMuteLobbyBGM.Value ? MusicScene.None : MusicScene.Lobby; }
            if (MeetingHud.Instance || ExileController.Instance) return MusicScene.Meeting;
            if (ShipStatus.Instance && AmongUsClient.Instance.IsGameStarted)
            {
                float now = Time.realtimeSinceStartup;
                if (gameSeenAt < 0f) gameSeenAt = now;
                if (GameStates.InIntroScreen) { introSeen = true; return MusicScene.None; }
                return introSeen || now - gameSeenAt > IntroWaitLimit ? MusicScene.Task : MusicScene.None;
            }
        }
        catch { }
        ForgetGame();
        return MusicScene.None;
    }

    private static void ForgetGame()
    {
        gameSeenAt = -1f;
        introSeen = false;
    }

    private const float IntroWaitLimit = 15f;
    private static float gameSeenAt = -1f;
    private static bool introSeen;

    internal static void Update()
    {
        if (decoding != null && decoding.IsCompleted) FinishDecode();
        float now = Time.realtimeSinceStartup;
        if (now >= nextCheckAt)
        {
            nextCheckAt = now + CheckInterval;
            var want = Enabled ? CurrentScene() : MusicScene.None;
            if (want != scene)
            {
                scene = want;
                StartScene(want);
            }
            if (OwnsLobby) SoundManager.Instance.StopNamedSound("MapTheme");
        }
        Fade();
    }

    private static void StartScene(MusicScene s)
    {
        var list = s == MusicScene.None ? null : MusicLibrary.For(s);
        if (list == null || list.Count == 0)
        {
            FadeOutAll();
            CancelDecode();
            return;
        }
        var current = decks[front]?.Track;
        if (current != null && decks[front].Target > 0f && list.Contains(current)) return;
        var pick = list[random.Next(list.Count)];
        if (list.Count > 1 && pick == lastPlayed) pick = list[(list.IndexOf(pick) + 1) % list.Count];
        BeginDecode(pick);
    }

    private static void BeginDecode(MusicTrack track)
    {
        CancelDecode();
        decodingTrack = track;
        decoding = Task.Run(() =>
        {
            using var stream = MusicLibrary.Open(track) ?? throw new InvalidOperationException("曲のデータがありません");
            return WavDecoder.Decode(stream);
        });
    }

    private static void CancelDecode()
    {
        decoding = null;
        decodingTrack = null;
    }

    private static void FinishDecode()
    {
        var task = decoding;
        var track = decodingTrack;
        decoding = null;
        decodingTrack = null;
        if (task.IsFaulted || task.Result == null)
        {
            Logger.Warn($"曲を読めませんでした: {track?.Id}: {task.Exception?.GetBaseException().Message}", "Music");
            return;
        }
        if (track == null || Array.IndexOf(track.Scenes, scene) < 0) return;
        var pcm = task.Result;
        AudioClip clip;
        try
        {
            clip = AudioClip.Create("TOHL_Music_" + track.Id, pcm.Frames, pcm.Channels, pcm.Rate, false);
            clip.SetData(pcm.Samples, 0);
            clip.hideFlags |= HideFlags.HideAndDontSave;
        }
        catch (Exception e)
        {
            Logger.Warn($"曲を用意できませんでした: {track.Id}: {e.Message}", "Music");
            return;
        }
        Play(track, clip);
    }

    private static void EnsureDecks()
    {
        if (root) return;
        root = new GameObject("TOHL_Music");
        UnityEngine.Object.DontDestroyOnLoad(root);
        root.hideFlags |= HideFlags.HideAndDontSave;
        for (int i = 0; i < decks.Length; i++)
        {
            var src = root.AddComponent<AudioSource>();
            src.playOnAwake = false;
            src.loop = true;
            src.spatialBlend = 0f;
            decks[i] = new Deck { Source = src };
        }
    }

    private static void Play(MusicTrack track, AudioClip clip)
    {
        EnsureDecks();
        FadeOutAll();
        front = 1 - front;
        var d = decks[front];
        Release(d);
        d.Track = track;
        d.Gain = 0f;
        d.Target = 1f;
        d.Source.outputAudioMixerGroup = SoundManager.Instance ? SoundManager.Instance.MusicChannel : null;
        d.Source.clip = clip;
        d.Source.volume = 0f;
        d.Source.Play();
        lastPlayed = track;
        Logger.Info($"♪ {track} ({track.Origin})", "Music");
    }

    private static void FadeOutAll()
    {
        foreach (var d in decks) if (d != null) d.Target = 0f;
    }

    private static void Fade()
    {
        if (!root) return;
        float step = Time.unscaledDeltaTime / FadeSeconds;
        foreach (var d in decks)
        {
            if (d?.Source == null || d.Source.clip == null) continue;
            d.Gain = Mathf.MoveTowards(d.Gain, d.Target, step);
            d.Source.volume = d.Gain * (d.Track?.Volume ?? 1f);
            if (d.Gain <= 0f && d.Target <= 0f) Release(d);
        }
    }

    private static void Release(Deck d)
    {
        if (d?.Source == null) return;
        var clip = d.Source.clip;
        d.Source.Stop();
        d.Source.clip = null;
        d.Track = null;
        d.Gain = 0f;
        d.Target = 0f;
        if (clip) UnityEngine.Object.Destroy(clip);
    }
}

[HarmonyPatch(typeof(SoundManager), nameof(SoundManager.Update))]
[TownOfHostL.Core.Modes.PatchBundle(TownOfHostL.Core.Modes.PatchBundles.Core)]
static class MusicPlayerUpdatePatch
{
    static void Postfix()
    {
        try { MusicPlayer.Update(); }
        catch (Exception e) { Logger.Warn(e.Message, "Music"); }
    }
}
