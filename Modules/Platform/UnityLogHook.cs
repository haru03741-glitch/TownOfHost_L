using System;
using BepInEx.Logging;
using UnityEngine;

namespace TownOfHostL.Platform;

public static class UnityLogHook
{
    public static void Add(Application.LogCallback callback, Action<string, string, LogType> managed)
    {
#if ANDROID
        BepInEx.Logging.Logger.Listeners.Add(new Listener(managed));
#else
        Application.add_logMessageReceived(callback);
#endif
    }

#if ANDROID
    sealed class Listener : ILogListener
    {
        readonly Action<string, string, LogType> to;
        readonly int thread = Environment.CurrentManagedThreadId;
        bool inside;
        public Listener(Action<string, string, LogType> to) => this.to = to;
        public LogLevel LogLevelFilter => LogLevel.Error | LogLevel.Fatal;

        public void LogEvent(object sender, LogEventArgs e)
        {
            if ((e.Level & (LogLevel.Error | LogLevel.Fatal)) == 0 || inside || Environment.CurrentManagedThreadId != thread) return;
            string text = e.Data?.ToString();
            if (string.IsNullOrEmpty(text) || text.IndexOf("Exception", StringComparison.Ordinal) < 0) return;
            int nl = text.IndexOf('\n');
            string condition = nl < 0 ? text : text[..nl].TrimEnd('\r');
            string stack = nl < 0 ? "" : text[(nl + 1)..];
            inside = true;
            try { to(condition, stack, LogType.Exception); } catch { }
            finally { inside = false; }
        }

        public void Dispose() { }
    }
#endif
}
