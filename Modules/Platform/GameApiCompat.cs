using UnityEngine;

namespace TownOfHostL.Platform;

public static class GameApiCompat
{
    public static int GetCaret(TextBoxTMP box)
    {
#if ANDROID
        return box.text?.Length ?? 0;
#else
        return box.caretPos;
#endif
    }

    public static void SetCaret(TextBoxTMP box, int caret)
    {
#if !ANDROID
        box.caretPos = caret;
#endif
    }

    public static string ReadClipboard()
    {
        string clip = null;
#if !ANDROID
        try { clip = ClipboardHelper.GetClipboardString(); } catch { }
#endif
        if (string.IsNullOrWhiteSpace(clip)) clip = GUIUtility.systemCopyBuffer;
        return clip;
    }

    public static void SetIntroOverlayColor(IntroCutscene intro, Color color)
    {
#if !ANDROID
        intro.overlayHandle.color = color;
#endif
    }
}
