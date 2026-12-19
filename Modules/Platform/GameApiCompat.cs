using UnityEngine;

namespace TownOfHostL.Platform;

/// <summary>
/// PC の本編にあって Android の本編に無い、本編のメンバーの代わり。
/// 呼ぶ側は機種を気にせずここを通す (<c>#if ANDROID</c> をあちこちに撒かない)。
/// </summary>
public static class GameApiCompat
{
    /// <summary>
    /// 入力欄のカーソルの位置。Android の入力欄はカーソルを持たず、文字は画面のキーボードから末尾へ入るので、文字の長さを返す。
    /// </summary>
    public static int GetCaret(TextBoxTMP box)
    {
#if ANDROID
        return box.text?.Length ?? 0;
#else
        return box.caretPos;
#endif
    }

    /// <summary>入力欄のカーソルを動かす (Android はカーソルが無いので何もしない)</summary>
    public static void SetCaret(TextBoxTMP box, int caret)
    {
#if !ANDROID
        box.caretPos = caret;
#endif
    }

    /// <summary>
    /// クリップボードの文字。PC は本編の Windows のクリップボードの読み取りを先に使う (Unity の systemCopyBuffer は空を返すことがある)。
    /// Android の本編には読み取りが無いので、Unity の systemCopyBuffer だけを使う。
    /// </summary>
    public static string ReadClipboard()
    {
        string clip = null;
#if !ANDROID
        try { clip = ClipboardHelper.GetClipboardString(); } catch { }
#endif
        if (string.IsNullOrWhiteSpace(clip)) clip = GUIUtility.systemCopyBuffer;
        return clip;
    }

    /// <summary>イントロの全画面の色の幕の色。Android のイントロにはこの幕が無いので何もしない</summary>
    public static void SetIntroOverlayColor(IntroCutscene intro, Color color)
    {
#if !ANDROID
        intro.overlayHandle.color = color;
#endif
    }
}
