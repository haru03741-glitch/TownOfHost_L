using System;
using BepInEx.Logging;
using UnityEngine;

namespace TownOfHostL.Platform;

/// <summary>
/// Unity のログ (<c>Application.logMessageReceived</c>) の受け口。
/// Android の本編の Unity には、受け手を本体へ知らせる <c>Application.SetLogCallbackDefined</c> が無く、Unity のログは C# へ届かない。
/// Android では BepInEx のログを受け、例外の行 (C# の側で捕まった例外・本編との境目で落ちた呼び出し) を Unity の例外と同じ形で渡す。
/// </summary>
public static class UnityLogHook
{
    /// <summary>受け手を足す。受け手は il2cpp に渡すので、呼ぶ側が持ち続けること (回収させない)</summary>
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
        // Unity の受け口と同じく、足した時のスレッド (メインスレッド) の分だけを渡す
        readonly int thread = Environment.CurrentManagedThreadId;
        bool inside;
        public Listener(Action<string, string, LogType> to) => this.to = to;
        public LogLevel LogLevelFilter => LogLevel.Error | LogLevel.Fatal;

        public void LogEvent(object sender, LogEventArgs e)
        {
            if ((e.Level & (LogLevel.Error | LogLevel.Fatal)) == 0 || inside || Environment.CurrentManagedThreadId != thread) return;
            string text = e.Data?.ToString();
            if (string.IsNullOrEmpty(text) || text.IndexOf("Exception", StringComparison.Ordinal) < 0) return;
            // 1 行目を文、残りを呼び出しの跡として渡す
            int nl = text.IndexOf('\n');
            string condition = nl < 0 ? text : text[..nl].TrimEnd('\r');
            string stack = nl < 0 ? "" : text[(nl + 1)..];
            // 受け手がまたログを書いても、ここへ戻って回り続けない
            inside = true;
            try { to(condition, stack, LogType.Exception); } catch { }
            finally { inside = false; }
        }

        public void Dispose() { }
    }
#endif
}
