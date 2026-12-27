// Based on https://github.com/haru03741-glitch/More-Roles-Plus src/Options/SearchBox.cs (GPL-3.0),
// which is based on https://github.com/Gurge44/EndlessHostRoles Patches/GameOptionsMenuPatch.cs (GPL-3.0),
// whose search bar is credited to Drakos (https://github.com/EnhancedNetwork/TownofHost-Enhanced pull request #1115, GPL-3.0)
using System;
using HarmonyLib;
using TMPro;
using UnityEngine;
using UnityEngine.Events;
using Object = UnityEngine.Object;

namespace TownOfHostL;

//   受け取った文字は控えに持ち、本編の欄の text を読み返さない (破棄後の読み出しで落ちることがあるため)。
public sealed class SettingsSearchBox
{
    private static SettingsSearchBox live;
    private static UnityAction focusAction;

    private readonly TextBoxTMP text;
    private readonly TextMeshPro hint;
    private readonly Action<string> changed;
    public string Query { get; private set; } = "";

    public static bool IsTyping => live != null && live.text != null && live.text.hasFocus;

    private SettingsSearchBox(TextBoxTMP text, TextMeshPro hint, Action<string> changed)
    {
        this.text = text;
        this.hint = hint;
        this.changed = changed;
    }

    public static SettingsSearchBox Create(Transform parent, Vector3 pos, float width, float height, string hintText, Action<string> changed, float bigger = 1f)
    {
        var chat = DestroyableSingleton<HudManager>.InstanceExists ? DestroyableSingleton<HudManager>.Instance.Chat : null;
        if (chat == null || chat.freeChatField == null) return null;

        var root = Object.Instantiate(chat.freeChatField.gameObject, parent);
        root.name = "SettingsSearchBox";
        root.SetActive(false);
        try
        {
            var field = root.GetComponent<FreeChatInputField>();
            var textArea = field != null ? field.textArea : root.GetComponentInChildren<TextBoxTMP>(true);
            if (field != null) Object.DestroyImmediate(field);
            var send = root.transform.Find("ChatSendButton");
            if (send != null) Object.DestroyImmediate(send.gameObject);
            if (textArea == null) { Object.Destroy(root); return null; }

            textArea.OnEnter = new UnityEngine.UI.Button.ButtonClickedEvent();
            textArea.OnChange = new UnityEngine.UI.Button.ButtonClickedEvent();
            textArea.OnFocusLost = new UnityEngine.UI.Button.ButtonClickedEvent();
            textArea.OnFocus = new UnityEngine.UI.Button.ButtonClickedEvent();
            textArea.allowAllCharacters = true;
            textArea.AllowSymbols = true;
            textArea.AllowPaste = true;
            textArea.characterLimit = 24;
            textArea.ClearOnFocus = false;

            var bg = root.transform.Find("Background");
            var bgSprite = bg != null ? bg.GetComponent<SpriteRenderer>() : null;
            float baseH = bgSprite != null ? bgSprite.size.y : 0.62f;
            float s = height / baseH;
            root.transform.localScale = new Vector3(s, s, 1f);
            root.transform.localPosition = pos;
            float w = width / s;
            if (bgSprite != null)
            {
                bgSprite.size = new Vector2(w, baseH);
                var col = bg.GetComponent<BoxCollider2D>();
                if (col != null) col.size = new Vector2(w, col.size.y);
                var button = bg.GetComponent<PassiveButton>();
                var roll = bg.GetComponent<ButtonRolloverHandler>();
                if (roll != null)
                {
                    roll.Target = bgSprite;
                    roll.OutColor = Color.white;
                    roll.OverColor = new Color(0.86f, 0.88f, 0.9f, 1f);
                    bgSprite.color = Color.white;
                }
                if (button != null)
                {
                    button.OnClick = new UnityEngine.UI.Button.ButtonClickedEvent();
                    focusAction ??= (UnityAction)(() =>
                    {
                        if (live != null && live.text != null) live.text.GiveFocus();
                    });
                    button.OnClick.AddListener(focusAction);
                }
            }
            float textX = -w / 2f + 0.2f / s;
            textArea.transform.localPosition = new Vector3(textX, 0f, 0f);
            if (textArea.outputText != null)
            {
                var rt = textArea.outputText.rectTransform;
                rt.sizeDelta = new Vector2(w - 0.4f / s, rt.sizeDelta.y);
                if (bigger != 1f) textArea.outputText.fontSize *= bigger;
            }

            TextMeshPro hintTmp = null;
            var counter = root.transform.Find("CharCounter (TMP)");
            if (counter != null)
            {
                var translator = counter.GetComponent<TextTranslatorTMP>();
                if (translator != null) Object.DestroyImmediate(translator);
                counter.localPosition = new Vector3(textX + 0.12f, 0f, -0.01f);
                hintTmp = counter.GetComponent<TextMeshPro>();
                if (hintTmp != null)
                {
                    hintTmp.text = hintText;
                    hintTmp.fontSize = textArea.outputText != null ? textArea.outputText.fontSize * 0.85f : 1.8f;
                    hintTmp.alignment = TextAlignmentOptions.Left;
                    hintTmp.color = new Color(0.45f, 0.45f, 0.45f, 1f);
                    hintTmp.rectTransform.pivot = new Vector2(0f, 0.5f);
                    hintTmp.rectTransform.sizeDelta = new Vector2(w - 0.6f / s, baseH);
                    hintTmp.enableWordWrapping = false;
                }
            }

            root.SetActive(true);
            live = new SettingsSearchBox(textArea, hintTmp, changed);
            textArea.SetText("", "");
            return live;
        }
        catch (Exception ex)
        {
            Logger.Error($"search box: {ex}", "SettingsSearchBox");
            live = null;
            Object.Destroy(root);
            return null;
        }
    }

    public void Clear()
    {
        if (text != null) text.SetText("", "");
    }

    public static void Forget() => live = null;

    internal static void OnSetText(TextBoxTMP box, string input, string compo)
    {
        var cur = live;
        if (cur == null || cur.text == null || cur.text.Pointer != box.Pointer) return;
        string query = Clean((input ?? "") + (compo ?? ""));
        if (cur.hint != null) cur.hint.enabled = query.Length == 0;
        if (query == cur.Query) return;
        cur.Query = query;
        cur.changed(query);
    }

    static string Clean(string s)
    {
        bool plain = true;
        foreach (var c in s) if (c < 0x20) { plain = false; break; }
        if (plain) return s;
        var sb = new System.Text.StringBuilder(s.Length);
        foreach (var c in s)
        {
            if (c == '\b') { if (sb.Length > 0) sb.Length--; }
            else if (c >= 0x20) sb.Append(c);
        }
        return sb.ToString();
    }
}

[HarmonyPatch(typeof(TextBoxTMP), nameof(TextBoxTMP.SetText))]
[TownOfHostL.Core.Modes.PatchBundle(TownOfHostL.Core.Modes.PatchBundles.Settings)]
public static class SettingsSearchBoxSetTextPatch
{
    public static void Postfix(TextBoxTMP __instance, [HarmonyArgument(0)] string input, [HarmonyArgument(1)] string inputCompo)
    {
        try { SettingsSearchBox.OnSetText(__instance, input, inputCompo); }
        catch (Exception ex) { Logger.Warn($"search box text: {ex.Message}", "SettingsSearchBox"); }
    }
}
