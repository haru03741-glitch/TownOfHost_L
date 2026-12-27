using System.Collections.Generic;
using System.Text.RegularExpressions;
using HarmonyLib;
using TMPro;
using UnityEngine;

namespace TownOfHostL.Patches;

/// <summary>
/// システムメッセージ (コマンドの返事・お知らせ) の吹き出しを、MOD を入れた人の画面で普通のチャットと同じ見た目にする。
/// システムメッセージは本文を名前の欄に入れて送る (公式サーバーで長い文を通すため) ので、本編のままだと
/// 名前用の太い字・白い字に黒い太ふちで白い吹き出しに乗り、行も詰まって読みにくい。
/// ここでは字体を本文の欄の物に替え、ふちを消し、白い字は濃い字に・明るい色は暗めにして白い吹き出しでも読めるようにする。
/// 吹き出しは使い回されるので、普通の書き込みに使われた時は元の見た目に戻す。MOD を入れていない人の画面は変わらない。
/// </summary>
[HarmonyPatch(typeof(ChatBubble), nameof(ChatBubble.SetText))]
[TownOfHostL.Core.Modes.PatchBundle(TownOfHostL.Core.Modes.PatchBundles.Core)]
static class SystemChatStylePatch
{
    // 名前の欄の他の手直し (1 行にする・ロビーの名前を縮める) はシステムメッセージかを文の頭で見るので、それより後に当てる
    [HarmonyPriority(Priority.Last)]
    public static void Postfix(ChatBubble __instance) => Apply(__instance);

    readonly struct Original
    {
        public readonly TMP_FontAsset Font;
        public readonly Material Material;
        public readonly float Outline;
        public readonly Color Color;
        public readonly float LineSpacing;
        public readonly FontStyles Style;
        public Original(TextMeshPro t)
        {
            Font = t.font;
            Material = t.fontSharedMaterial;
            Outline = t.outlineWidth;
            Color = t.color;
            LineSpacing = t.lineSpacing;
            Style = t.fontStyle;
        }
        // 色は戻さない。普通の書き込みでは本編の SetName がその人の色 (インポスターの赤・役職の色) を先に入れているので、
        // 前の色で上書きすると名前が白っぽく薄くなる
        public void Restore(TextMeshPro t)
        {
            t.font = Font;
            t.fontSharedMaterial = Material;
            t.outlineWidth = Outline;
            t.lineSpacing = LineSpacing;
            t.fontStyle = Style;
        }
    }

    // 見た目を替えた吹き出し (インスタンス ID) と、替える前の見た目
    static readonly Dictionary<int, Original> styled = new();
    // 見た目を替えた吹き出しに入れた文 (名前と本文が続けて入れ直されても、替えた後の文をシステムメッセージと分かるように)
    static readonly Dictionary<int, string> restyledText = new();

    /// <summary>true の間は見た目を替えない (MOD を入れていない人の見え方を確かめる時)</summary>
    internal static bool Off;

    internal static void Apply(ChatBubble __instance)
    {
        if (Off) return;
        var name = __instance.NameText;
        if (name == null || __instance.TextArea == null) return;
        int id = __instance.GetInstanceID();
        var text = name.text ?? "";
        if (restyledText.TryGetValue(id, out var done) && done == text) return;
        // 画面パックの見た目では、送られてきた字 (白い字に黒いふち) のまま出す
        bool system = Modules.MessageStyle.Now == null && text.StartsWith(Utils.FORMAT_TAG_START, System.StringComparison.Ordinal);
        if (!system)
        {
            restyledText.Remove(id);
            if (styled.Remove(id, out var orig))
            {
                orig.Restore(name);
                Realign(__instance);
            }
            return;
        }
        if (!styled.ContainsKey(id)) styled[id] = new Original(name);
        var body = __instance.TextArea;
        name.font = body.font;
        name.fontSharedMaterial = body.fontSharedMaterial;
        name.outlineWidth = 0f;
        name.fontStyle = FontStyles.Normal;
        name.color = Color.white;
        name.lineSpacing = 0f;
        name.text = Restyle(text);
        restyledText[id] = name.text;
        Realign(__instance);
    }

    /// <summary>
    /// 字体や行の間を替えた後は、TextMeshPro の形 (textInfo) が描くまで古いままなので、すぐ作り直してから吹き出しを並べ直す。
    /// 並べ直さないと、吹き出しの高さが替える前の文の高さで決まり、長い返事の下が切れたり、
    /// 使い回した吹き出しで普通の書き込みの名前が上にずれて切れたりする
    /// </summary>
    static void Realign(ChatBubble bubble)
    {
        bubble.NameText.ForceMeshUpdate();
        if (bubble.TextArea != null) bubble.TextArea.ForceMeshUpdate();
        bubble.AlignChildren();
    }

    // 行の間の指定は名前用の字に合わせて詰めてあるので外し、字体の決まった行の間にする
    static readonly Regex LineHeight = new(@"</?line-height[^>]*>", RegexOptions.Compiled | RegexOptions.IgnoreCase);
    static readonly Regex ColorTag = new(@"<(color=)?(#[0-9a-fA-F]{3,8}|white|yellow|red|green|blue|orange|purple|black)>", RegexOptions.Compiled | RegexOptions.IgnoreCase);

    /// <summary>白い吹き出しに乗せる文に直す (色を読める濃さに・行の間の指定を外す)</summary>
    internal static string Restyle(string text)
    {
        text = LineHeight.Replace(text, "");
        return ColorTag.Replace(text, m =>
        {
            var spec = m.Groups[2].Value;
            if (!TownOfHostL.Platform.HtmlColor.TryParse(spec, out var c)) return m.Value;
            return $"<#{TownOfHostL.Platform.HtmlColor.ToRgba(Readable(c))}>";
        });
    }

    /// <summary>白い背景で読める色。白・明るい灰色は濃い灰色に、明るい色は暗くして彩度を少し上げる</summary>
    internal static Color Readable(Color c)
    {
        if (c == Palette.ImpostorRed) return c;
        Color.RGBToHSV(c, out var h, out var s, out var v);
        if (s < 0.2f)
        {
            // 白 (ふつうの本文) は黒に近い色、灰色 (補足の文) は少し薄い灰色
            v = v >= 0.95f ? 0.12f : Mathf.Min(v, 0.45f);
            s = 0f;
        }
        else
        {
            if (v > 0.62f) v = 0.62f;
            s = Mathf.Min(1f, Mathf.Max(s, 0.55f));
        }
        var r = Color.HSVToRGB(h, s, v);
        r.a = c.a;
        return r;
    }
}

/// <summary>吹き出しの名前を入れ直した時 (表示し直しなど) も、システムメッセージなら見た目を替える</summary>
[HarmonyPatch(typeof(ChatBubble), nameof(ChatBubble.SetName))]
[TownOfHostL.Core.Modes.PatchBundle(TownOfHostL.Core.Modes.PatchBundles.Core)]
static class SystemChatStyleNamePatch
{
    [HarmonyPriority(Priority.Last)]
    public static void Postfix(ChatBubble __instance) => SystemChatStylePatch.Apply(__instance);
}
