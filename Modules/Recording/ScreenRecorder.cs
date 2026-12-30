using System;
using System.Collections.Generic;
using System.IO;
using BepInEx.Configuration;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using UnityEngine;
using UnityEngine.Rendering;
using static TownOfHostL.Translator;
using Object = UnityEngine.Object;

namespace TownOfHostL.Modules.Recording;

public static unsafe class ScreenRecorder
{
    public static ConfigEntry<bool> ReplayOn { get; private set; }
    static ConfigEntry<int> replayMaxMinutes;
    static ConfigEntry<int> heightCfg, fpsCfg, levelCfg;
    static readonly ConfigEntry<bool>[] soundOn = new ConfigEntry<bool>[3];
    static readonly ConfigEntry<int>[] soundVolume = new ConfigEntry<int>[3];
    static ConfigEntry<string> micDevice;
    static readonly SoundChoice[] sounds = { new() { On = true }, new(), new() };

    public static readonly int[] Heights = { 0, 720, 1080, 1440, 2160 };
    public static readonly int[] Rates = { 30, 60, 120 };
    static readonly double[] BitsPerPixel = { 0.10, 0.18, 0.30, 0.50 };

    public static int HeightNow => Array.IndexOf(Heights, heightCfg?.Value ?? 1080) >= 0 ? heightCfg?.Value ?? 1080 : 1080;
    public static int FpsNow => Array.IndexOf(Rates, fpsCfg?.Value ?? 60) >= 0 ? fpsCfg?.Value ?? 60 : 60;
    public static int LevelNow => Math.Clamp(levelCfg?.Value ?? 1, 0, BitsPerPixel.Length - 1);

    public static (int W, int H, int Bits) Plan()
    {
        int sw = Math.Max(Screen.width, 16), sh = Math.Max(Screen.height, 16);
        int h = (HeightNow == 0 ? sh : Math.Min(HeightNow, sh)) & ~1;
        int w = (int)Math.Round((double)sw * h / sh) & ~1;
        double bits = (double)w * h * 30 * Math.Pow(FpsNow / 30.0, 0.75) * BitsPerPixel[LevelNow];
        return (w, h, (int)Math.Clamp(bits, 3_000_000, 160_000_000));
    }

    public static void SetPicture(int? height = null, int? fps = null, int? level = null)
    {
        if (height is { } h) heightCfg.Value = h;
        if (fps is { } f) fpsCfg.Value = f;
        if (level is { } l) levelCfg.Value = l;
        if (Buffering) remake = true;
    }

    static bool remake;
    public static bool WaitsForMatch => Buffering && remake && GameStates.IsInGame;

    internal static SoundChoice Sound(SoundKind k) => sounds[(int)k];

    internal static void SetSound(SoundKind k, bool on)
    {
        sounds[(int)k].On = on;
        SaveSound();
    }

    internal static void SetMic(string id)
    {
        sounds[(int)SoundKind.Mic].Device = id ?? "";
        SaveSound();
    }

    internal static void SaveSound()
    {
        for (int i = 0; i < sounds.Length; i++)
        {
            soundOn[i].Value = sounds[i].On;
            soundVolume[i].Value = (int)Math.Round(sounds[i].Volume * 100f);
        }
        micDevice.Value = sounds[(int)SoundKind.Mic].Device;
    }

    public static void ToggleMic()
    {
        SetSound(SoundKind.Mic, !Sound(SoundKind.Mic).On);
        Notify(GetString(Sound(SoundKind.Mic).On ? "Recorder.MicOn" : "Recorder.MicOff"));
    }

    static AudioMix mix, preview;

    internal static void Preview(bool on)
    {
        if (on && mix == null && preview == null && IsSupported) preview = new AudioMix(null, 48000, Sound);
        if (on) return;
        preview?.Stop();
        preview = null;
    }

    static AudioMix AnyMix => mix ?? preview;
    internal static float Level(SoundKind k) => AnyMix?.TakePeak(k) ?? 0f;
    internal static bool SoundOpen(SoundKind k) => AnyMix?.IsOpen(k) ?? false;
    internal static bool GameInPc => AnyMix?.GameInPc ?? false;
    internal static List<AudioDevice> Mics()
    {
        try { return IsSupported ? Wasapi.Devices(true) : new(); }
        catch (Exception e) { Logger.Warn($"mics: {e.Message}", "Recorder"); return new(); }
    }

    public static bool IsSupported => OperatingSystem.IsWindows();

    public static void Init(ConfigFile cfg)
    {
        ReplayOn = cfg.Bind("Client Options", "Instant Replay", false,
            "Keep recording the game in the background, and save the last moments as an MP4 with the Save Replay key (Windows only).");
        replayMaxMinutes = cfg.Bind("Recording", "Instant Replay Max Minutes", 60, "Instant replay saves the match from its intro. If a match is longer than this, only the last minutes are kept (10 - 180).");
        heightCfg = cfg.Bind("Recording", "Height", 1080, "0 = same as the game window / 720 / 1080 / 1440 / 2160");
        fpsCfg = cfg.Bind("Recording", "FPS", 60, "30 / 60 / 120");
        levelCfg = cfg.Bind("Recording", "Picture Level", 1, "0 = normal / 1 = high / 2 = very high / 3 = best");
        var names = new[] { "Game Sound", "Microphone", "Other PC Sound" };
        for (int i = 0; i < sounds.Length; i++)
        {
            soundOn[i] = cfg.Bind("Recording", names[i], i == 0, "");
            soundVolume[i] = cfg.Bind("Recording", names[i] + " Volume", 100, "0 - 200");
            sounds[i].On = soundOn[i].Value;
            sounds[i].Volume = Math.Clamp(soundVolume[i].Value, 0, 200) / 100f;
        }
        micDevice = cfg.Bind("Recording", "Microphone Device", "", "Empty = Windows default");
        sounds[(int)SoundKind.Mic].Device = micDevice.Value ?? "";
    }

    static MediaWriter writer;
    static bool buffer;
    static string path;
    static RenderTexture rt;
    static CommandBuffer cmd;
    static Camera cam;
    static AudioListener listener;
    static float since, nextCheck, bufferRetry;
    static bool bootDone, bufferAnnounce, bufferDirCleaned;
    static string clipPathPending;
    static readonly List<(MediaWriter W, string File, bool Clip, bool Discard)> finishing = new();
    static int tapRate;

    public static bool Recording => writer != null && !buffer;
    public static bool Buffering => writer != null && buffer;

    static int ReplayKeepSeconds() => Math.Clamp(replayMaxMinutes?.Value ?? 60, 10, 180) * 60;

    public static void MarkMatchStart()
    {
        if (Buffering) writer.MarkStart();
    }

    static string folder;
    public static string Folder => folder ??= Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyVideos), "TownOfHost_L");

    static void Notify(string text)
    {
        Logger.Info(text, "Recorder");
        Logger.SendInGame(text);
    }

    public static void Toggle()
    {
        if (Recording) Stop(false);
        else Start(false, true);
    }

    public static void OpenFolder()
    {
        try
        {
            Directory.CreateDirectory(Folder);
            Utils.OpenDirectory(Folder);
        }
        catch (Exception e) { Logger.Warn($"folder: {e.Message}", "Recorder"); }
    }

    public static void OnReplayToggled()
    {
        if (!ReplayOn.Value)
        {
            if (Buffering) StopBuffer(false);
            return;
        }
        bufferAnnounce = true;
        bufferRetry = 0f;
    }

    public static string SaveReplay()
    {
        if (!IsSupported) return "ERR not supported";
        if (!ReplayOn.Value) { Notify(GetString("Recorder.ReplayOff")); return "ERR off"; }
        if (Recording) { Notify(GetString("Recorder.ReplayWhileRecording")); return "ERR recording"; }
        if (!Buffering) { Notify(GetString("Recorder.ReplayNotReady")); return "ERR not ready"; }
        if (clipPathPending != null) { Notify(GetString("Recorder.ReplayBusy")); return "ERR busy"; }
        string p;
        try
        {
            Directory.CreateDirectory(Folder);
            p = Path.Combine(Folder, $"TOHL_Replay_{DateTime.Now:yyyyMMdd_HHmmss}.mp4");
        }
        catch (Exception e) { return Fail(e.Message); }
        int r = writer.Clip(p);
        if (r == 1) { Notify(GetString("Recorder.ReplayBusy")); return "ERR busy"; }
        if (r != 0) return Fail($"clip {r}");
        clipPathPending = p;
        Notify(GetString("Recorder.ReplaySaving"));
        return "OK saving " + p;
    }

    static string Start(bool asBuffer, bool announce)
    {
        if (!IsSupported) return "ERR not supported";
        if (Recording) return "already";
        if (Buffering)
        {
            if (asBuffer) return "already";
            StopBuffer(false);
        }
        var api = SystemInfo.graphicsDeviceType;
        if (api != GraphicsDeviceType.Direct3D11)
            return announce ? Fail(GetString("Recorder.NotSupported").Replace("{api}", api.ToString())) : "ERR api " + api;
        int rate = AudioSettings.outputSampleRate;
        tapRate = rate;
        if (rate != 44100 && rate != 48000) rate = 48000;
        var (w, h, bits) = Plan();
        int fps = FpsNow;
        bool best = LevelNow == BitsPerPixel.Length - 1;
        remake = false;
        try
        {
            if (asBuffer) path = PrepareBufferDir();
            else
            {
                Directory.CreateDirectory(Folder);
                path = Path.Combine(Folder, $"TOHL_{DateTime.Now:yyyyMMdd_HHmmss}.mp4");
            }
            rt = new RenderTexture(w, h, 0, RenderTextureFormat.BGRA32) { name = "TohlRecord", hideFlags = HideFlags.HideAndDontSave };
            rt.Create();
            writer = asBuffer
                ? MediaWriter.StartBuffer(path, 8, ReplayKeepSeconds(), w, h, fps, bits, best, rate, 2)
                : MediaWriter.Start(path, w, h, fps, bits, best, rate, 2);
            if (writer == null) throw new Exception("start failed");
            buffer = asBuffer;
            writer.SetTexture(rt.GetNativeTexturePtr(), false);
            cmd = new CommandBuffer { name = "TohlRecord" };
            cmd.Blit(Target(BuiltinRenderTextureType.CurrentActive, 0), Target(BuiltinRenderTextureType.RenderTexture, rt.GetInstanceID()));
            cmd.IssuePluginEvent(MediaWriter.RenderEventPtr, 1);
            since = Time.realtimeSinceStartup;
            nextCheck = 0f;
            Attach();
            bool watched = preview != null;
            Preview(false);
            mix = new AudioMix(writer, rate, Sound);
            previewBack = watched;
        }
        catch (Exception e)
        {
            Logger.Error($"start: {e}", "Recorder");
            if (writer != null)
            {
                var started = writer;
                Detach();
                StopMix();
                writer = null;
                started.Stop(true);
                if (!asBuffer) try { File.Delete(path); } catch { }
            }
            buffer = false;
            Cleanup();
            return announce ? Fail(e.Message) : "ERR " + e.Message;
        }
        Logger.Info($"start {(asBuffer ? "replay buffer " : "")}{w}x{h} {fps}fps {bits / 1000000}Mbps {rate}Hz {path}", "Recorder");
        if (asBuffer)
        {
            if (announce) Notify(GetString("Recorder.ReplayStarted").Replace("{key}", ModHotkeys.SaveReplay.Label()));
            return "OK buffer " + path;
        }
        Notify(GetString("Recorder.Started").Replace("{key}", ModHotkeys.Record.Label()));
        return "OK " + path;
    }

    static RenderTargetIdentifier Target(BuiltinRenderTextureType type, int instanceId) => new()
    {
        m_Type = type,
        m_NameID = -1,
        m_InstanceID = instanceId,
        m_BufferPointer = IntPtr.Zero,
        m_MipLevel = 0,
        m_CubeFace = CubemapFace.Unknown,
        m_DepthSlice = 0,
    };

    static bool previewBack;

    static void StopMix()
    {
        mix?.Stop();
        mix = null;
        if (previewBack && SettingsUI.RecorderPage.IsOpen) Preview(true);
        previewBack = false;
    }

    static string Fail(string why)
    {
        string msg = GetString("Recorder.Failed").Replace("{why}", why);
        Logger.Warn(msg, "Recorder");
        Logger.SendInGame(msg);
        return "ERR " + msg;
    }

    public static string Stop(bool wait, bool failed = false)
    {
        if (!Recording) return "not recording";
        string p = path;
        var w = writer;
        Detach();
        StopMix();
        writer = null;
        int res = w.Stop(wait);
        Cleanup();
        Logger.Info($"stop {p} res={res}", "Recorder");
        finishing.Add((w, p, false, failed));
        bufferRetry = Time.realtimeSinceStartup + 1f;
        TickFinishing();
        return failed ? $"OK stopped res={res}" : $"OK {(wait ? "saved" : "saving")} {p}";
    }

    static void TickFinishing()
    {
        for (int i = finishing.Count - 1; i >= 0; i--)
        {
            var (w, file, clip, discard) = finishing[i];
            if (!w.Finished) continue;
            finishing.RemoveAt(i);
            if (discard)
            {
                try { File.Delete(file); } catch { }
                continue;
            }
            int res = w.CloseResult;
            if (clip && (res = w.ClipState()) is 0 or 1) res = unchecked((int)0x80004005);
            if (res < 0) Fail($"0x{res:X8}");
            else Notify(GetString(clip ? "Recorder.ReplaySaved" : "Recorder.Saved").Replace("{name}", Path.GetFileName(file)));
        }
    }

    static string StopBuffer(bool wait)
    {
        if (!Buffering) return "not buffering";
        var w = writer;
        Detach();
        StopMix();
        writer = null;
        buffer = false;
        int res = w.Stop(wait);
        Cleanup();
        if (clipPathPending != null) finishing.Add((w, clipPathPending, true, false));
        clipPathPending = null;
        Logger.Info($"replay buffer stop res={res}", "Recorder");
        return "OK buffer stopped";
    }

    static void Cleanup()
    {
        if (rt)
        {
            rt.Release();
            Object.Destroy(rt);
        }
        rt = null;
        cmd = null;
    }

    static string BufferRoot => Path.Combine(Path.GetTempPath(), "TownOfHost_L");

    static string PrepareBufferDir()
    {
        string dir = Path.Combine(BufferRoot, $"Replay_{Environment.ProcessId}");
        try
        {
            if (Directory.Exists(BufferRoot))
                foreach (var d in Directory.GetDirectories(BufferRoot, "Replay_*"))
                {
                    if (string.Equals(d, dir, StringComparison.OrdinalIgnoreCase)) continue;
                    if (int.TryParse(Path.GetFileName(d).Substring(7), out int pid) && Alive(pid)) continue;
                    try { Directory.Delete(d, true); } catch { }
                }
            Directory.CreateDirectory(dir);
            if (!bufferDirCleaned)
                foreach (var f in Directory.GetFiles(dir, "seg_*.mp4"))
                    try { File.Delete(f); } catch { }
            bufferDirCleaned = true;
        }
        catch (Exception e) { Logger.Warn($"replay dir: {e.Message}", "Recorder"); }
        return dir;
    }

    static bool Alive(int pid)
    {
        try
        {
            using var p = System.Diagnostics.Process.GetProcessById(pid);
            return !p.HasExited;
        }
        catch { return false; }
    }

    internal static void Tick()
    {
        if (!IsSupported) return;
        try
        {
            if (finishing.Count > 0) TickFinishing();
            TickReplay();
            SettingsUI.RecorderPage.Tick();
            if (writer == null || Time.realtimeSinceStartup < nextCheck) return;
            nextCheck = Time.realtimeSinceStartup + 0.5f;
            Attach();
            if (writer.State < 0)
            {
                Logger.Error($"failed hr=0x{writer.Error:X8} frames={writer.Frames}", "Recorder");
                if (buffer)
                {
                    StopBuffer(false);
                    bufferRetry = Time.realtimeSinceStartup + 60f;
                }
                else
                {
                    bool none = writer.Frames == 0;
                    int err = writer.Error;
                    Stop(false, failed: none);
                    Fail($"0x{err:X8}");
                }
            }
        }
        catch (Exception e) { Logger.Error($"tick: {e}", "Recorder"); }
    }

    static void TickReplay()
    {
        if (clipPathPending != null && Buffering)
        {
            int s = writer.ClipState();
            if (s == 2)
            {
                Notify(GetString("Recorder.ReplaySaved").Replace("{name}", Path.GetFileName(clipPathPending)));
                clipPathPending = null;
            }
            else if (s < 0)
            {
                Logger.Error($"replay save failed 0x{s:X8}", "Recorder");
                Fail($"0x{s:X8}");
                clipPathPending = null;
            }
        }
        if (remake && Buffering && clipPathPending == null && !GameStates.IsInGame)
        {
            StopBuffer(false);
            bufferRetry = Time.realtimeSinceStartup + 1f;
        }
        if (writer != null || ReplayOn == null || !ReplayOn.Value || Time.realtimeSinceStartup < bufferRetry) return;
        // 起動の途中 (最初の場面の切り替え) で録り始めるとゲームが落ちることがあるので、メニューの起動処理が済むまで待つ
        if (!bootDone)
        {
            bufferRetry = Time.realtimeSinceStartup + 1f;
            var mm = Object.FindObjectOfType<MainMenuManager>();
            var client = AmongUsClient.Instance;
            if (mm && mm.finishStartup || client && client.GameState != InnerNet.InnerNetClient.GameStates.NotJoined)
            {
                bootDone = true;
                bufferRetry = Time.realtimeSinceStartup + 3f;
            }
            return;
        }
        string res = Start(true, bufferAnnounce);
        bufferAnnounce = false;
        if (!Buffering) bufferRetry = Time.realtimeSinceStartup + 60f;
    }

    static void Attach()
    {
        Camera last = null;
        foreach (var c in Camera.allCameras)
        {
            if (!c || !c.enabled || c.targetTexture) continue;
            if (!last || c.depth >= last.depth) last = c;
        }
        if (last != cam)
        {
            if (cam && cmd != null) cam.RemoveCommandBuffer(CameraEvent.AfterEverything, cmd);
            cam = last;
            if (cam && cmd != null) cam.AddCommandBuffer(CameraEvent.AfterEverything, cmd);
        }
        var l = listener ? listener : Object.FindObjectOfType<AudioListener>();
        if (l != listener || l && !l.GetComponent<RecordTap>())
        {
            listener = l;
            if (l && !l.GetComponent<RecordTap>()) l.gameObject.AddComponent<RecordTap>();
        }
    }

    static void Detach()
    {
        if (cam && cmd != null) cam.RemoveCommandBuffer(CameraEvent.AfterEverything, cmd);
        cam = null;
        listener = null;
    }

    internal static void OnAudio(Il2CppStructArray<float> data, int channels)
    {
        var to = mix;
        if (to == null || !to.UsesTap || to.Rate != tapRate || data == null || channels <= 0) return;
        float[] copy = data;
        fixed (float* p = copy) to.Tap(p, copy.Length / channels, channels);
    }

    internal static void OnQuit()
    {
        if (Recording) Stop(true);
        else if (Buffering) StopBuffer(true);
        foreach (var f in finishing) f.W.Stop(true);
    }

    public static string Command(string[] a)
    {
        string head = a.Length > 0 ? a[0] : "";
        if (head == "start") return Start(false, true);
        if (head == "stop") return Stop(a.Length > 1 && a[1] == "wait");
        if (head == "replay")
        {
            string sub = a.Length > 1 ? a[1] : "";
            if (sub == "on" && !ReplayOn.Value) { ReplayOn.Value = true; OnReplayToggled(); }
            else if (sub == "off" && ReplayOn.Value) { ReplayOn.Value = false; OnReplayToggled(); }
            else if (sub == "clip") return SaveReplay();
            else if (sub == "mark") MarkMatchStart();
            return $"OK replay on={ReplayOn.Value} buffering={Buffering} keep={ReplayKeepSeconds()}s saving={clipPathPending ?? "-"} boot={bootDone}";
        }
        if (head == "page") { SettingsUI.RecorderPage.Open(); return "OK page " + SettingsUI.RecorderPage.IsOpen; }
        if (writer == null) return $"OK idle replay={ReplayOn.Value}";
        return $"OK {(buffer ? "buffer" : "rec")} state={writer.State} frames={writer.Frames} dropped={writer.Dropped} queuedMB={writer.QueuedBytes >> 20} hr=0x{writer.Error:X8} cam={(cam ? cam.name : "-")} size={(rt ? $"{rt.width}x{rt.height}" : "-")} tap={mix?.UsesTap} open={SoundOpen(SoundKind.Game)}/{SoundOpen(SoundKind.Mic)}/{SoundOpen(SoundKind.Pc)} time={(int)(Time.realtimeSinceStartup - since)}s path={path}";
    }
}

[HarmonyLib.HarmonyPatch(typeof(IntroCutscene), nameof(IntroCutscene.CoBegin))]
[TownOfHostL.Core.Modes.PatchBundle(TownOfHostL.Core.Modes.PatchBundles.Core)]
static class RecorderIntroPatch
{
    public static void Prefix()
    {
        try { ScreenRecorder.MarkMatchStart(); }
        catch (Exception ex) { Logger.Warn($"mark: {ex.Message}", "Recorder"); }
    }
}

public class ScreenRecorderHost : MonoBehaviour
{
    public ScreenRecorderHost(IntPtr ptr) : base(ptr) { }

    public void Update() => ScreenRecorder.Tick();
    public void OnApplicationQuit() => ScreenRecorder.OnQuit();
}

public class RecordTap : MonoBehaviour
{
    public RecordTap(IntPtr ptr) : base(ptr) { }

    private void OnAudioFilterRead(Il2CppStructArray<float> data, int channels) => ScreenRecorder.OnAudio(data, channels);
}
