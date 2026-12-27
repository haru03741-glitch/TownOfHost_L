// Based on https://github.com/haru03741-glitch/More-Roles-Plus src/Commands/ChatInput.cs, which is based on
// https://github.com/Gurge44/EndlessHostRoles and https://github.com/waffle-ful/Aeterna-End-K-not Patches/TextBoxPatch.cs・ChatControlPatch.cs
// (command suggestion, paste) and https://github.com/TownOfNext/TownOfNext src/Patches/TextBoxPatch.cs (character limit) (GPL-3.0)
using System;
using System.Collections.Generic;
using HarmonyLib;
using TMPro;
using UnityEngine;

namespace TownOfHostL.Modules;

public static class ChatInput
{
    public const int Limit = 300;
    public static bool IsTyping
    {
        get
        {
            var chat = HudManager.InstanceExists ? HudManager.Instance.Chat : null;
            if (!chat || !chat.IsOpenOrOpening || !chat.freeChatField) return false;
            var area = chat.freeChatField.textArea;
            return area && area.hasFocus;
        }
    }
    private static readonly Color GhostColor = new(0.16f, 0.42f, 0.86f, 0.9f);

    private static TextMeshPro ghost;
    private static IntPtr ghostOwner;
    private static string complete = "";
    internal static IntPtr ChatArea;

    private const int HistoryMax = 30;
    private static readonly List<string> history = new();
    private static int historyAt;
    private static string draft = "";

    public static void Remember(string text)
    {
        if (string.IsNullOrEmpty(text) || WebLink.IsSecret(text)) return;
        if (history.Count == 0 || history[^1] != text)
        {
            history.Add(text);
            if (history.Count > HistoryMax) history.RemoveAt(0);
        }
        historyAt = history.Count;
        draft = "";
    }

    public static void Apply(FreeChatInputField field)
    {
        var area = field ? field.textArea : null;
        if (!area) return;
        ChatArea = area.Pointer;
        area.allowAllCharacters = true;
        area.AllowSymbols = true;
        area.AllowEmail = true;
        area.characterLimit = Limit;
        if (area.outputText) area.outputText.richText = false;
    }

    internal static void OnSetText(TextBoxTMP box, string compo)
    {
        if (box.Pointer != ChatArea || !HudManager.InstanceExists) return;
        var field = HudManager.Instance.Chat ? HudManager.Instance.Chat.freeChatField : null;
        if (!field || !field.textArea || field.textArea.Pointer != box.Pointer) return;
        string text = box.text ?? "";
        int caret = Platform.GameApiCompat.GetCaret(box);
        if (!string.IsNullOrEmpty(compo) && caret >= 0 && caret < text.Length && box.outputText)
            box.outputText.text = text.Insert(caret, compo);
        if (field.charCountText) field.charCountText.text = $"{text.Length}/{Limit}";
        ShowSuggestion(box, text);
    }

    private static void ShowSuggestion(TextBoxTMP box, string text)
    {
        string s = "";
        complete = "";
        if (text.Length >= 2 && text[0] == '/' && text[1] != ' ')
        {
            int sp = text.IndexOf(' ');
            if (sp < 0)
            {
                if (ChatCommandTable.Suggest(text, out string name, out string usage))
                {
                    s = text + name[text.Length..] + (usage.Length > 0 ? " " + usage : "");
                    complete = name + " ";
                }
            }
            else if (sp == text.Length - 1 && ChatCommandTable.Suggest(text[..sp], out string name, out string usage)
                     && name.Equals(text[..sp], StringComparison.OrdinalIgnoreCase) && usage.Length > 0)
                s = text + usage;
        }
        SetGhost(box, s);
    }

    private static void SetGhost(TextBoxTMP box, string s)
    {
        if (s.Length == 0)
        {
            if (ghost) ghost.enabled = false;
            return;
        }
        if (!ghost || ghostOwner != box.Pointer)
        {
            if (ghost) UnityEngine.Object.Destroy(ghost.gameObject);
            var src = box.outputText;
            if (!src) return;
            ghost = UnityEngine.Object.Instantiate(src, src.transform.parent);
            ghost.name = "TOHLChatSuggestion";
            ghost.color = GhostColor;
            var p = src.transform.localPosition;
            ghost.transform.localPosition = new Vector3(p.x, p.y, p.z + 0.001f);
            ghostOwner = box.Pointer;
        }
        ghost.text = s;
        ghost.enabled = true;
    }

    public static void Tick(ChatController chat)
    {
        if (!Input.anyKeyDown) return;
        if (!chat || !chat.IsOpenOrOpening) return;
        var area = chat.freeChatField ? chat.freeChatField.textArea : null;
        if (!area || !area.hasFocus) return;
        if (Input.GetKeyDown(KeyCode.Tab))
        {
            if (complete.Length > 0) SetText(area, complete, complete.Length);
            return;
        }
        if (Input.GetKeyDown(KeyCode.UpArrow)) { Recall(area, -1); return; }
        if (Input.GetKeyDown(KeyCode.DownArrow)) { Recall(area, 1); return; }
        if (!Input.GetKey(KeyCode.LeftControl) && !Input.GetKey(KeyCode.RightControl)) return;
        if (Input.GetKeyDown(KeyCode.V)) Paste(area, GUIUtility.systemCopyBuffer);
        else if (Input.GetKeyDown(KeyCode.C)) ClipboardHelper.PutClipboardString(area.text);
        else if (Input.GetKeyDown(KeyCode.X))
        {
            ClipboardHelper.PutClipboardString(area.text);
            SetText(area, "", 0);
        }
    }

    private static void Recall(TextBoxTMP area, int delta)
    {
        if (history.Count == 0) return;
        if (historyAt > history.Count) historyAt = history.Count;
        int to = Math.Clamp(historyAt + delta, 0, history.Count);
        if (to == historyAt) return;
        if (historyAt == history.Count) draft = area.text ?? "";
        historyAt = to;
        string s = to == history.Count ? draft : history[to];
        SetText(area, s, s.Length);
    }

    private static void Paste(TextBoxTMP area, string clip)
    {
        if (string.IsNullOrEmpty(clip)) return;
        clip = clip.Replace("\r\n", " ").Replace('\r', ' ').Replace('\n', ' ').Replace('\t', ' ');
        if (clip.Length > Limit) clip = clip[..Limit];
        string cur = area.text ?? "";
        int at = Math.Clamp(Platform.GameApiCompat.GetCaret(area), 0, cur.Length);
        SetText(area, cur.Insert(at, clip), at + clip.Length);
    }

    internal static void SetText(TextBoxTMP area, string text, int caret)
    {
        if (text.Length > Limit) text = text[..Limit];
        var output = area.outputText;
        if (output)
        {
            output.text = text;
            output.ForceMeshUpdate(true, true);
        }
        area.SetText(text, "");
        Platform.GameApiCompat.SetCaret(area, Math.Clamp(caret, 0, text.Length));
        try
        {
            area.MoveCaret();
            area.SetPipePosition();
        }
        catch (Exception e) { Logger.Warn($"カーソルを動かせませんでした: {e.Message}", "ChatInput"); }
    }
}

[HarmonyPatch]
[TownOfHostL.Core.Modes.PatchBundle(TownOfHostL.Core.Modes.PatchBundles.Core)]
internal static class ChatInputPatches
{
    [HarmonyPatch(typeof(FreeChatInputField), nameof(FreeChatInputField.Awake)), HarmonyPostfix]
    public static void Awake(FreeChatInputField __instance)
    {
        try { ChatInput.Apply(__instance); }
        catch (Exception e) { Logger.Error($"入力欄の設定に失敗: {e.Message}", "ChatInput"); }
    }

    [HarmonyPatch(typeof(ChatController), nameof(ChatController.Toggle)), HarmonyPostfix]
    public static void Toggle(ChatController __instance)
    {
        try { ChatInput.Apply(__instance.freeChatField); }
        catch (Exception e) { Logger.Error($"入力欄の設定に失敗: {e.Message}", "ChatInput"); }
    }

    [HarmonyPatch(typeof(TextBoxTMP), nameof(TextBoxTMP.SetText)), HarmonyPrefix]
    public static void SetTextPrefix([HarmonyArgument(0)] string input, [HarmonyArgument(1)] string inputCompo)
    {
        inSetText = true;
        pending = string.IsNullOrEmpty(inputCompo) ? input : input + inputCompo;
        pendingAt = 0;
    }

    [HarmonyPatch(typeof(TextBoxTMP), nameof(TextBoxTMP.SetText)), HarmonyPostfix]
    public static void SetTextPostfix(TextBoxTMP __instance, [HarmonyArgument(1)] string inputCompo)
    {
        try { ChatInput.OnSetText(__instance, inputCompo); }
        catch (Exception e) { Logger.Error($"入力欄の文字の処理に失敗: {e.Message}", "ChatInput"); }
    }

    [HarmonyPatch(typeof(TextBoxTMP), nameof(TextBoxTMP.SetText)), HarmonyFinalizer]
    public static void SetTextFinalizer()
    {
        inSetText = false;
        pending = null;
    }

    // 届いた値だけで制御文字を見ると、一・三・上・会・言 などが落ちる。そこで本物の文字を別に持つ:
    private static string pending;
    private static int pendingAt;
    private static bool inSetText;
    private static int inputFrame = -1;

    [HarmonyPatch(typeof(TextBoxTMP), nameof(TextBoxTMP.IsCharAllowed)), HarmonyPostfix]
    public static void IsCharAllowed(TextBoxTMP __instance, [HarmonyArgument(0)] char c, ref bool __result)
    {
        if (!inSetText && !__result && inputFrame != Time.frameCount)
        {
            inputFrame = Time.frameCount;
            pending = Platform.TextInput.Frame;
            pendingAt = 0;
        }
        char real = Advance(c);
        if (__result) return;
        if (__instance.Pointer == ChatInput.ChatArea || IsHostChatField(__instance))
        {
            if (!char.IsControl(real)) __result = true;
            return;
        }
        if (real != c) __result = VanillaAllows(__instance, real);
    }

    private static bool IsHostChatField(TextBoxTMP box)
    {
        try
        {
            if (AmongUsClient.Instance == null || !AmongUsClient.Instance.AmHost || !HudManager.InstanceExists) return false;
            var chat = HudManager.Instance.Chat;
            if (chat == null || chat.freeChatField == null || chat.freeChatField.textArea == null) return false;
            if (chat.freeChatField.textArea.Pointer != box.Pointer) return false;
            ChatInput.Apply(chat.freeChatField);
            return true;
        }
        catch { return false; }
    }

    private static bool VanillaAllows(TextBoxTMP box, char c)
    {
        if (box.IpMode) return false;
        if (box.allowAllCharacters) return !char.IsControl(c);
        if (char.IsLetterOrDigit(c)) return true;
        if (box.AllowSymbols && TextBoxTMP.SymbolChars != null && TextBoxTMP.SymbolChars.Contains(c)) return true;
        return box.AllowEmail && TextBoxTMP.EmailChars != null && TextBoxTMP.EmailChars.Contains(c);
    }

    private static char Advance(char c)
    {
        var s = pending;
        if (s == null) return c;
        for (int i = pendingAt; i < s.Length; i++)
        {
            if (!Matches(s[i], c)) continue;
            pendingAt = i + 1;
            return s[i];
        }
        return c;
    }

    private static bool Matches(char real, char c)
    {
        if (real == c) return true;
        int low = real & 0xFF;
        return low < 0x80 ? c == low : c == (char)0xFFFD;
    }
}
