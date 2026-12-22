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

/// <summary>
/// 録画とインスタントリプレイ (Windows の PC だけ)。ゲームの画面とゲームの音だけを MP4 にする (ほかのアプリや Windows の音は入らない)。
/// ・画面: 一番最後に描くカメラの最後に「描いた画面を RT へ縮めて写す」+「描画のスレッドで読み出す」を積む (<see cref="MediaWriter"/>)
/// ・音: ゲームの音の出口 (AudioListener) に部品を付けて、鳴っている音をそのまま受け取る
/// ・インスタントリプレイ: ON の間は録りためておき (8 秒ごとの区切りを一時フォルダーへ)、キーで「今の試合 (終わった後なら前の試合) のイントロから今まで」を 1 本の MP4 にする。
///   次の試合のイントロが始まると、前の試合の分は消す (一時フォルダーには 1 試合分だけ残る。長すぎる時は古い方から消す)。
///   録画を始めると録りためは止め、録画を止めたらまた録りためる
/// 保存先はビデオのフォルダーの TownOfHost_L。キーは F9 (録画)・F8 (インスタントリプレイの保存)
/// </summary>
public static unsafe class ScreenRecorder
{
    public static ConfigEntry<bool> ReplayOn { get; private set; }
    static ConfigEntry<int> replayMaxMinutes;
    static ConfigEntry<int> quality;

    static readonly (int H, int Fps, int Bitrate)[] Qualities =
    {
        (720, 30, 6_000_000),
        (1080, 30, 10_000_000),
        (1080, 60, 16_000_000),
    };

    public static bool IsSupported => OperatingSystem.IsWindows();

    public static void Init(ConfigFile cfg)
    {
        ReplayOn = cfg.Bind("Client Options", "Instant Replay", false,
            "Keep recording the game in the background, and save the last moments as an MP4 with the Save Replay key (Windows only).");
        replayMaxMinutes = cfg.Bind("Recording", "Instant Replay Max Minutes", 60, "Instant replay saves the match from its intro. If a match is longer than this, only the last minutes are kept (10 - 180).");
        quality = cfg.Bind("Recording", "Quality", 1, "0 = 720p 30fps / 1 = 1080p 30fps / 2 = 1080p 60fps");
    }

    static MediaWriter writer;
    static bool buffer;          // 今の書き手が録りため (インスタントリプレイ) か
    static string path;
    static RenderTexture rt;
    static CommandBuffer cmd;
    static Camera cam;
    static AudioListener listener;
    static float since, nextCheck, bufferRetry;
    static bool bootDone, bufferAnnounce, bufferDirCleaned;
    static string clipPathPending;
    // 止めたがまだ書き終えていない書き手。書き終えてから結果を知らせる
    static readonly List<(MediaWriter W, string File, bool Clip, bool Discard)> finishing = new();
    static readonly object AudioLock = new();
    static short[] pcm = new short[8192];

    public static bool Recording => writer != null && !buffer;
    public static bool Buffering => writer != null && buffer;

    static int ReplayKeepSeconds() => Math.Clamp(replayMaxMinutes?.Value ?? 60, 10, 180) * 60;

    /// <summary>試合のイントロが始まった: ここからを 1 試合分として録りためる (前の試合の分は消す)</summary>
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

    // ---- 操作 ----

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

    /// <summary>設定の「インスタントリプレイ」を切り替えた後</summary>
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

    // ---- 始める・止める ----

    static string Start(bool asBuffer, bool announce)
    {
        if (!IsSupported) return "ERR not supported";
        if (Recording) return "already";
        if (Buffering)
        {
            if (asBuffer) return "already";
            StopBuffer(false); // 録画を始める時は録りためを止める (止めた後にまた始める)
        }
        var api = SystemInfo.graphicsDeviceType;
        if (api != GraphicsDeviceType.Direct3D11)
            return announce ? Fail(GetString("Recorder.NotSupported").Replace("{api}", api.ToString())) : "ERR api " + api;
        int rate = AudioSettings.outputSampleRate;
        if (rate != 44100 && rate != 48000) return announce ? Fail($"{rate}Hz") : $"ERR {rate}Hz";
        var q = Qualities[Math.Clamp(quality?.Value ?? 1, 0, Qualities.Length - 1)];
        int sw = Math.Max(Screen.width, 16), sh = Math.Max(Screen.height, 16);
        int h = Math.Min(q.H, sh) & ~1;
        int w = (int)Math.Round((double)sw * h / sh) & ~1;
        try
        {
            if (asBuffer) path = PrepareBufferDir();
            else
            {
                Directory.CreateDirectory(Folder);
                path = Path.Combine(Folder, $"TOHL_{DateTime.Now:yyyyMMdd_HHmmss}.mp4");
            }
            // 場面が変わる時の「使っていない物の片付け」で消されないようにする (消されると消えた絵を写し続け、録画が真っ黒になる)
            rt = new RenderTexture(w, h, 0, RenderTextureFormat.BGRA32) { name = "TohlRecord", hideFlags = HideFlags.HideAndDontSave };
            rt.Create();
            writer = asBuffer
                ? MediaWriter.StartBuffer(path, 8, ReplayKeepSeconds(), w, h, q.Fps, q.Bitrate, rate, 2)
                : MediaWriter.Start(path, w, h, q.Fps, q.Bitrate, rate, 2);
            if (writer == null) throw new Exception("start failed");
            buffer = asBuffer;
            writer.SetTexture(rt.GetNativeTexturePtr(), false);
            cmd = new CommandBuffer { name = "TohlRecord" };
            cmd.Blit(Target(BuiltinRenderTextureType.CurrentActive, 0), Target(BuiltinRenderTextureType.RenderTexture, rt.GetInstanceID()));
            cmd.IssuePluginEvent(MediaWriter.RenderEventPtr, 1);
            since = Time.realtimeSinceStartup;
            nextCheck = 0f;
            Attach();
        }
        catch (Exception e)
        {
            Logger.Error($"start: {e}", "Recorder");
            if (writer != null)
            {
                var started = writer;
                Detach();
                lock (AudioLock) writer = null;
                started.Stop(true);
                if (!asBuffer) try { File.Delete(path); } catch { }
            }
            buffer = false;
            Cleanup();
            return announce ? Fail(e.Message) : "ERR " + e.Message;
        }
        Logger.Info($"start {(asBuffer ? "replay buffer " : "")}{w}x{h} {q.Fps}fps {rate}Hz {path}", "Recorder");
        if (asBuffer)
        {
            if (announce) Notify(GetString("Recorder.ReplayStarted").Replace("{key}", ModHotkeys.SaveReplay.Label()));
            return "OK buffer " + path;
        }
        Notify(GetString("Recorder.Started").Replace("{key}", ModHotkeys.Record.Label()));
        return "OK " + path;
    }

    // RenderTargetIdentifier を中身から作る (ゲームの Unity は組み込みの種類から作るコンストラクターが削られている)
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

    static string Fail(string why)
    {
        string msg = GetString("Recorder.Failed").Replace("{why}", why);
        Logger.Warn(msg, "Recorder");
        Logger.SendInGame(msg);
        return "ERR " + msg;
    }

    /// <summary>録画を止めて保存する。failed = 録れなかった (中身の無いファイルを消す)</summary>
    public static string Stop(bool wait, bool failed = false)
    {
        if (!Recording) return "not recording";
        string p = path;
        var w = writer;
        Detach();
        lock (AudioLock) writer = null; // 音のスレッドがもう渡さないように
        int res = w.Stop(wait);
        Cleanup();
        Logger.Info($"stop {p} res={res}", "Recorder");
        finishing.Add((w, p, false, failed));
        bufferRetry = Time.realtimeSinceStartup + 1f;
        TickFinishing();
        return failed ? $"OK stopped res={res}" : $"OK {(wait ? "saved" : "saving")} {p}";
    }

    // 止めた書き手が書き終えたら、保存できたかを知らせる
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
            if (clip && (res = w.ClipState()) is 0 or 1) res = unchecked((int)0x80004005); // つなぎ終えずに止まった
            if (res < 0) Fail($"0x{res:X8}");
            else Notify(GetString(clip ? "Recorder.ReplaySaved" : "Recorder.Saved").Replace("{name}", Path.GetFileName(file)));
        }
    }

    static string StopBuffer(bool wait)
    {
        if (!Buffering) return "not buffering";
        var w = writer;
        Detach();
        lock (AudioLock) writer = null;
        buffer = false;
        int res = w.Stop(wait); // 録りためた区切りは書き手が消す
        Cleanup();
        // 保存を頼んだ分は、書き手が止まる前につなぎ終える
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

    // 区切りを置くフォルダー (同じ PC で 2 つ動かしても重ならないようプロセスごと)。もう動いていないプロセスの残りは消す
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
            // 同じ番号の前のプロセスの残りを消すのは最初だけ (2 回目からは、前の書き手がまだつないでいる区切りがある)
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

    // ---- 毎フレーム ----

    internal static void Tick()
    {
        if (!IsSupported) return;
        try
        {
            if (finishing.Count > 0) TickFinishing();
            TickReplay();
            if (writer == null || Time.realtimeSinceStartup < nextCheck) return;
            nextCheck = Time.realtimeSinceStartup + 0.5f;
            // 一番最後に描くカメラと音の出口は場面が変わると作り直されるので、ときどき付け直す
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
        if (!Buffering) bufferRetry = Time.realtimeSinceStartup + 60f; // 始められない時は 1 分おきに試す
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

    // 音のスレッドから (鳴っている音はそのまま返す)
    internal static void OnAudio(Il2CppStructArray<float> data, int channels)
    {
        if (writer == null || data == null || channels <= 0) return;
        lock (AudioLock)
        {
            var w = writer;
            if (w == null) return;
            int frames = data.Length / channels;
            if (pcm.Length < frames * 2) pcm = new short[frames * 2];
            for (int i = 0; i < frames; i++)
            {
                float l = data[i * channels];
                float r = channels > 1 ? data[i * channels + 1] : l;
                pcm[i * 2] = (short)(Math.Clamp(l, -1f, 1f) * 32767f);
                pcm[i * 2 + 1] = (short)(Math.Clamp(r, -1f, 1f) * 32767f);
            }
            fixed (short* p = pcm) w.Audio(p, frames);
        }
    }

    /// <summary>ゲームを閉じる時は書き終えるまで待つ (待たないと MP4 が壊れる)</summary>
    internal static void OnQuit()
    {
        if (Recording) Stop(true);
        else if (Buffering) StopBuffer(true);
        // 止めた直後に閉じた時、まだ書いている物も待つ
        foreach (var f in finishing) f.W.Stop(true);
    }

    /// <summary>確かめ用 (DevBridge): rec [start | stop | info | replay [on | off | clip | len N]]</summary>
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
        if (writer == null) return $"OK idle replay={ReplayOn.Value}";
        return $"OK {(buffer ? "buffer" : "rec")} state={writer.State} frames={writer.Frames} dropped={writer.Dropped} queuedMB={writer.QueuedBytes >> 20} hr=0x{writer.Error:X8} cam={(cam ? cam.name : "-")} size={(rt ? $"{rt.width}x{rt.height}" : "-")} time={(int)(Time.realtimeSinceStartup - since)}s path={path}";
    }
}

/// <summary>試合のイントロの始まりで、インスタントリプレイの「試合の始まり」を付ける</summary>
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

/// <summary>毎フレームの見回りと、終わる時の書き切り</summary>
public class ScreenRecorderHost : MonoBehaviour
{
    public ScreenRecorderHost(IntPtr ptr) : base(ptr) { }

    public void Update() => ScreenRecorder.Tick();
    public void OnApplicationQuit() => ScreenRecorder.OnQuit();
}

/// <summary>ゲームの音の出口に付ける部品 (鳴っている音を録画へ渡す・音は変えない)</summary>
public class RecordTap : MonoBehaviour
{
    public RecordTap(IntPtr ptr) : base(ptr) { }

    private void OnAudioFilterRead(Il2CppStructArray<float> data, int channels) => ScreenRecorder.OnAudio(data, channels);
}
