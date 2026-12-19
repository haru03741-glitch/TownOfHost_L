using System.Text;
using UnityEngine;

namespace TownOfHostL.Platform;

/// <summary>
/// その回 (フレーム) に打たれた字 (<c>Input.inputString</c> の代わり)。
/// Android の本編の Unity には <c>Input.inputString</c> が無いので、入力欄を選んだ時に画面のキーボードを開き、
/// キーボードの字の変わり目を「打った字」に直して渡す: 後ろから消えた分は '\b'、足された分はその字、「完了」は '\n'。
/// 選んだ字の途中を書き換えられた時も、同じ所までを残して後ろを '\b' で消してから書き足すので、結果の字は同じになる。
/// </summary>
public static class TextInput
{
    /// <summary>この回に打たれた字 ('\b' = 1 字消す・'\n' / '\r' = 決める)。何も無ければ空</summary>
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

    /// <summary>
    /// <see cref="Frame"/> の '\b' と '\n' が Backspace / Enter の代わりになるか。
    /// PC は Backspace / Enter をキーで受ける作りの所があり、そこでは <see cref="Frame"/> の '\b' '\n' を読まない
    /// </summary>
#if ANDROID
    public const bool CarriesEditKeys = true;
#else
    public const bool CarriesEditKeys = false;
#endif

    /// <summary>入力欄を選んだ (Android は画面のキーボードを開く・<paramref name="text"/> は今の字)</summary>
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

    /// <summary>入力欄から離れた (Android は画面のキーボードを閉じる)</summary>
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
