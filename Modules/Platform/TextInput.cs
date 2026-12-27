using System.Text;
using UnityEngine;

namespace TownOfHostL.Platform;

public static class TextInput
{
    public static string Frame
    {
        get
        {
#if ANDROID
            int f = Time.frameCount;
            if (f != frame)
            {
                frame = f;
                current = Poll();
            }
            return current;
#else
            return Input.inputString ?? "";
#endif
        }
    }

#if ANDROID
    public const bool CarriesEditKeys = true;
#else
    public const bool CarriesEditKeys = false;
#endif

    public static void Begin(string text, bool multiline = false)
    {
#if ANDROID
        last = text ?? "";
        try
        {
            keyboard = TouchScreenKeyboard.Open(last, TouchScreenKeyboardType.Default, false, multiline);
        }
        catch (System.Exception e)
        {
            keyboard = null;
            PlatformLog.Warn("画面のキーボードを開けない: " + e.Message);
        }
#endif
    }

    public static void End()
    {
#if ANDROID
        if (keyboard == null) return;
        try { keyboard.active = false; } catch { }
        keyboard = null;
#endif
    }

#if ANDROID
    static TouchScreenKeyboard keyboard;
    static string last = "";
    static int frame = -1;
    static string current = "";
    static readonly StringBuilder sb = new();

    static string Poll()
    {
        var kb = keyboard;
        if (kb == null) return "";
        string now;
        TouchScreenKeyboard.Status status;
        try
        {
            now = kb.text ?? "";
            status = kb.status;
        }
        catch
        {
            keyboard = null;
            return "";
        }
        sb.Clear();
        if (!ReferenceEquals(now, last) && now != last)
        {
            int same = 0, n = System.Math.Min(now.Length, last.Length);
            while (same < n && now[same] == last[same]) same++;
            sb.Append('\b', last.Length - same);
            sb.Append(now, same, now.Length - same);
            last = now;
        }
        if (status != TouchScreenKeyboard.Status.Visible)
        {
            if (status == TouchScreenKeyboard.Status.Done) sb.Append('\n');
            keyboard = null;
        }
        return sb.Length == 0 ? "" : sb.ToString();
    }
#endif
}
