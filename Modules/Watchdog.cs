using System;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Security;
using System.Text;
using System.Threading;
using HarmonyLib;
using UnityEngine;
using static TownOfHostL.Translator;

namespace TownOfHostL.Modules;

/// <remarks>
/// 番犬をタスク スケジューラから起動して Among Us のプロセスの外に置く形と、再起動の印で番犬の待ち時間を飛ばす形は
/// End K not (waffle-ful/Aeterna-End-K-not Modules/WatchdogLauncher.cs・Modules/AutoRestart.cs・tools/EndKnotWatchdog.ps1) を元にした。
/// </remarks>
public class Watchdog : MonoBehaviour
{
    public Watchdog(IntPtr ptr) : base(ptr) { }

    static string taskName;
    static string TaskName => taskName ??= "TOHLWatchdog-" + Convert.ToHexString(
        System.Security.Cryptography.SHA256.HashData(Encoding.UTF8.GetBytes(Dir.ToLowerInvariant())), 0, 4);
    static string MutexName => "Local\\" + TaskName;
    const string ResourceName = "TownOfHostL.Resources.TOHLWatchdog.ps1";
    const float HeartbeatInterval = 5f;
    const float MinUptimeSeconds = 60f;
    const float QuitDelaySeconds = 3f;
    const int HardKillAfterSeconds = 10;
    const float StartRetrySeconds = 30f;

    public static bool IsSupported => OperatingSystem.IsWindows();

    static string dir;
    static string Dir => dir ??= Path.GetFullPath(Path.Combine("TOHL_DATA", "Watchdog"));
    static string ScriptPath => Path.Combine(Dir, "TOHLWatchdog.ps1");
    static string TaskXmlPath => Path.Combine(Dir, "task.xml");
    static string HeartbeatPath => Path.Combine(Dir, "heartbeat.txt");
    static string StopFlagPath => Path.Combine(Dir, "stop.flag");
    static string RestartFlagPath => Path.Combine(Dir, "restart.flag");
    static string RelaunchFlagPath => Path.Combine(Dir, "relaunch.flag");
    public static string LogPath => Path.Combine(Dir, "watchdog.log");

    static bool mainMenuReached;
    public static bool RestartRequested { get; private set; }
    static volatile bool startInFlight;
    static bool reconcileInit, lastWant;
    static float nextStartAt, nextBeatAt, nextReconcileAt;

    static bool wantHost;
    static bool wantPublic;
    static bool prevWantHost, prevWantPublic;

    public static bool Enabled => IsSupported && (Main.CrashWatchdog?.Value ?? false);

    public static bool IsRunning { get; private set; }

    static bool CheckRunning
    {
        get
        {
            if (!IsSupported) return false;
            try
            {
                if (Mutex.TryOpenExisting(MutexName, out var m)) { m.Dispose(); return true; }
            }
            catch { }
            return false;
        }
    }

    public static void Init()
    {
        if (!IsSupported) return;
        try
        {
            if (!File.Exists(HeartbeatPath)) return;
            var text = File.ReadAllText(HeartbeatPath);
            prevWantHost = text.Contains("want=1");
            prevWantPublic = text.Contains("pub=1");
            if (File.Exists(RelaunchFlagPath) && (DateTime.Now - File.GetLastWriteTime(RelaunchFlagPath)).TotalMinutes <= 10)
            {
                wantHost = prevWantHost;
                wantPublic = prevWantPublic;
            }
        }
        catch (Exception ex) { Logger.Warn($"前の心拍を読めなかった: {ex.Message}", "Watchdog"); }
    }

    public void Update()
    {
        if (!IsSupported) return;
        var now = Time.realtimeSinceStartup;
        if (now >= nextReconcileAt)
        {
            nextReconcileAt = now + 1f;
            Reconcile();
        }
        if (now >= nextBeatAt && Enabled && !RestartRequested)
        {
            nextBeatAt = now + HeartbeatInterval;
            WriteHeartbeat();
        }
    }

    public void OnApplicationQuit() => OnGameQuit("quit");
    public void OnDestroy() => OnGameQuit("destroy");

    static void WriteHeartbeat()
    {
        try
        {
            var c = AmongUsClient.Instance;
            string state;
            if (c == null || GameStates.IsNotJoined) state = "Menu";
            else if (GameStates.IsLobby) state = "Lobby";
            else if (GameStates.IsInGame) state = "Game";
            else state = "Other";
            if (wantHost && c != null && c.AmHost && GameStates.IsLobby) wantPublic = c.IsGamePublic;
            Directory.CreateDirectory(Dir);
            File.WriteAllText(HeartbeatPath, $"pid={Environment.ProcessId} state={state} want={(wantHost ? 1 : 0)} pub={(wantPublic ? 1 : 0)}");
        }
        catch (Exception ex) { Logger.Warn($"心拍を書けなかった: {ex.Message}", "Watchdog"); }
    }

    public static void NoteHosting(bool isPublic)
    {
        wantHost = true;
        wantPublic = isPublic;
    }

    public static void NoteLeft() => wantHost = false;

    static void Reconcile()
    {
        IsRunning = CheckRunning;
        var want = Enabled;
        if (!reconcileInit)
        {
            reconcileInit = true;
            lastWant = want;
        }
        else if (want != lastWant)
        {
            lastWant = want;
            if (!want) { Stop(); return; }
        }
        if (want && !RestartRequested && !startInFlight && !IsRunning && Time.realtimeSinceStartup >= nextStartAt)
        {
            nextStartAt = Time.realtimeSinceStartup + StartRetrySeconds;
            Start();
        }
    }

    static void Start()
    {
        string exe;
        try { exe = Process.GetCurrentProcess().MainModule?.FileName ?? ""; }
        catch { exe = ""; }
        var platform = exe.Contains(@"\steamapps\", StringComparison.OrdinalIgnoreCase) ? "Steam" : "Other";
        startInFlight = true;
        new Thread(() => StartWorker(exe, platform)) { IsBackground = true, Name = "TOHLWatchdogStart" }.Start();
    }

    static void StartWorker(string exe, string platform)
    {
        try
        {
            Directory.CreateDirectory(Dir);
            TryDelete(StopFlagPath);
            if (!WriteScript()) return;
            var args = $"-NoProfile -ExecutionPolicy Bypass -WindowStyle Minimized -File \"{ScriptPath}\" -DataDir \"{Dir}\" -ExePath \"{exe}\" -Platform {platform} -Name {TaskName}";
            WriteTaskXml(args);
            if (RunSchtasks($"/Create /F /TN {TaskName} /XML \"{TaskXmlPath}\"") && RunSchtasks($"/Run /TN {TaskName}"))
            {
                Logger.Info($"番犬を起動した ({platform})", "Watchdog");
                return;
            }
            Logger.Warn("タスク スケジューラで起動できなかったので、番犬を直接起動する", "Watchdog");
            Process.Start(new ProcessStartInfo
            {
                FileName = "powershell.exe",
                Arguments = args,
                UseShellExecute = true,
                WindowStyle = ProcessWindowStyle.Minimized,
                WorkingDirectory = Dir,
            });
        }
        catch (Exception ex) { Logger.Warn($"番犬を起動できなかった: {ex.Message}", "Watchdog"); }
        finally { startInFlight = false; }
    }

    static void Stop()
    {
        try
        {
            Directory.CreateDirectory(Dir);
            File.WriteAllText(StopFlagPath, DateTime.Now.ToString("o"));
            Logger.Info("番犬に止めの印を置いた", "Watchdog");
            new Thread(() => RunSchtasks($"/Delete /F /TN {TaskName}")) { IsBackground = true }.Start();
        }
        catch (Exception ex) { Logger.Warn($"番犬を止められなかった: {ex.Message}", "Watchdog"); }
    }

    static bool quitHandled;

    public static void OnGameQuit(string why)
    {
        if (quitHandled || !IsSupported) return;
        quitHandled = true;
        if (RestartRequested) return;
        if (!mainMenuReached)
        {
            Logger.Warn($"メニューに着く前に終わる ({why})。番犬は残す", "Watchdog");
            return;
        }
        if (CheckRunning) Stop();
    }

    public static bool CanRestart => Enabled && IsRunning && !RestartRequested && Time.realtimeSinceStartup >= MinUptimeSeconds;

    public static bool RequestRestart(string why)
    {
        if (!CanRestart)
        {
            if (Enabled) Logger.Warn($"再起動できない ({why}) 番犬={IsRunning} 起動から={Time.realtimeSinceStartup:F0}秒 済={RestartRequested}", "Watchdog");
            return false;
        }
        Logger.Warn($"ゲームごと再起動する ({why})", "Watchdog");
        WriteHeartbeat();
        RestartRequested = true;
        try { File.WriteAllText(RestartFlagPath, DateTime.Now.ToString("o")); }
        catch (Exception ex) { Logger.Warn($"再起動の印を置けなかった: {ex.Message}", "Watchdog"); }

        _ = new LateTask(() =>
        {
            try { Application.Quit(); }
            catch (Exception ex) { Logger.Warn($"終われなかった: {ex.Message}", "Watchdog"); }
        }, QuitDelaySeconds, "Watchdog.Quit", true);
        new Thread(() =>
        {
            Thread.Sleep((int)(QuitDelaySeconds * 1000) + HardKillAfterSeconds * 1000);
            try { Process.GetCurrentProcess().Kill(); } catch { }
        }) { IsBackground = true, Name = "TOHLRestartKill" }.Start();
        return true;
    }

    public static string StatusText()
    {
        if (!IsSupported) return null;
        if (RestartRequested) return GetString("Watchdog.Restarting");
        if (!Enabled) return GetString("Watchdog.Off");
        return GetString(IsRunning ? "Watchdog.Running" : "Watchdog.Starting");
    }

    public static void Toggle()
    {
        if (!IsSupported || Main.CrashWatchdog == null) return;
        Main.CrashWatchdog.Value = !Main.CrashWatchdog.Value;
    }

    [HarmonyPatch, Core.Modes.PatchBundle(Core.Modes.PatchBundles.Core)]
    static class MainMenuStartPatch
    {
        [HarmonyPatch(typeof(MainMenuManager), nameof(MainMenuManager.Start)), HarmonyPostfix]
        static void Postfix() => OnMainMenuStart();
    }

    static void OnMainMenuStart()
    {
        if (mainMenuReached || !IsSupported) return;
        mainMenuReached = true;
        try
        {
            if (!File.Exists(RelaunchFlagPath)) return;
            var age = (DateTime.Now - File.GetLastWriteTime(RelaunchFlagPath)).TotalMinutes;
            TryDelete(RelaunchFlagPath);
            if (age > 10) { Logger.Info("古い起動し直しの印を捨てた", "Watchdog"); return; }
            if (!prevWantHost) { Logger.Info("番犬に起動し直された (前はホストしていなかった)", "Watchdog"); return; }
            Logger.Info($"番犬に起動し直されたので部屋を作り直す (公開={prevWantPublic})", "Watchdog");
            AutoRehost.HostFromMenu(prevWantPublic, "番犬の起動し直し");
        }
        catch (Exception ex) { Logger.Warn($"起動し直しの印を読めなかった: {ex.Message}", "Watchdog"); }
    }

    static bool WriteScript()
    {
        using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream(ResourceName);
        if (stream == null)
        {
            Logger.Warn($"番犬のスクリプトが DLL に無い: {ResourceName}", "Watchdog");
            return false;
        }
        using var ms = new MemoryStream();
        stream.CopyTo(ms);
        var bytes = ms.ToArray();
        using var fs = File.Create(ScriptPath);
        if (!(bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF)) fs.Write(new byte[] { 0xEF, 0xBB, 0xBF });
        fs.Write(bytes);
        return true;
    }

    static void WriteTaskXml(string args)
    {
        var xml =
            "<?xml version=\"1.0\" encoding=\"UTF-16\"?>\r\n" +
            "<Task version=\"1.2\" xmlns=\"http://schemas.microsoft.com/windows/2004/02/mit/task\">\r\n" +
            "  <RegistrationInfo><Description>Town Of Host_L watchdog</Description></RegistrationInfo>\r\n" +
            "  <Principals><Principal id=\"Author\"><LogonType>InteractiveToken</LogonType><RunLevel>LeastPrivilege</RunLevel></Principal></Principals>\r\n" +
            "  <Settings>\r\n" +
            "    <MultipleInstancesPolicy>IgnoreNew</MultipleInstancesPolicy>\r\n" +
            "    <DisallowStartIfOnBatteries>false</DisallowStartIfOnBatteries>\r\n" +
            "    <StopIfGoingOnBatteries>false</StopIfGoingOnBatteries>\r\n" +
            "    <AllowHardTerminate>false</AllowHardTerminate>\r\n" +
            "    <ExecutionTimeLimit>PT0S</ExecutionTimeLimit>\r\n" +
            "    <Enabled>true</Enabled><Hidden>false</Hidden>\r\n" +
            "  </Settings>\r\n" +
            $"  <Actions Context=\"Author\"><Exec><Command>powershell.exe</Command><Arguments>{SecurityElement.Escape(args)}</Arguments></Exec></Actions>\r\n" +
            "</Task>";
        File.WriteAllText(TaskXmlPath, xml, Encoding.Unicode);
    }

    static bool RunSchtasks(string args)
    {
        try
        {
            using var p = Process.Start(new ProcessStartInfo
            {
                FileName = "schtasks.exe",
                Arguments = args,
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
            });
            if (p == null) return false;
            if (!p.WaitForExit(8000))
            {
                try { p.Kill(); } catch { }
                return false;
            }
            if (p.ExitCode != 0) Logger.Warn($"schtasks {args.Split(' ')[0]} が {p.ExitCode} で終わった: {p.StandardError.ReadToEnd().Trim()}", "Watchdog");
            return p.ExitCode == 0;
        }
        catch (Exception ex)
        {
            Logger.Warn($"schtasks を動かせなかった: {ex.Message}", "Watchdog");
            return false;
        }
    }

    static void TryDelete(string path)
    {
        try { if (File.Exists(path)) File.Delete(path); } catch { }
    }
}
