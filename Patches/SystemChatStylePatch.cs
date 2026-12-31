using System.Collections.Generic;
using System.Text.RegularExpressions;
using HarmonyLib;
using TMPro;
using UnityEngine;

namespace TownOfHostL.Patches;

[HarmonyPatch(typeof(ChatBubble), nameof(ChatBubble.SetText))]
[TownOfHostL.Core.Modes.PatchBundle(TownOfHostL.Core.Modes.PatchBundles.Core)]
static class SystemChatStylePatch
{
    [HarmonyPriority(Priority.Last)]
    public static void Postfix(ChatBubble __instance) => Apply(__instance);

    readonly struct Original
    {
        public readonly TMP_FontAsset Font;
        public readonly Color Color;
        public readonly float LineSpacing;
        public readonly FontStyles Style;
        public readonly float Size;
        public Original(TextMeshPro t)
        {
            Font = t.font;
            if (!nameLook && t.fontSharedMaterial) nameLook = new Material(t.fontSharedMaterial) { hideFlags = HideFlags.HideAndDontSave };
            Color = t.color;
            LineSpacing = t.lineSpacing;
            Style = t.fontStyle;
            Size = t.fontSize;
        }
        public void Restore(TextMeshPro t)
        {
            var now = t.fontSharedMaterial;
            t.font = Font;
            if (nameLook)
            {
                t.fontSharedMaterial = NameLook(now ? now.GetFloat(MaskLayer) : nameLook.GetFloat(MaskLayer));
            }
            t.lineSpacing = LineSpacing;
            t.fontStyle = Style;
            t.fontSize = Size;
        }
    }

    static Material nameLook;
    static readonly Dictionary<float, Material> nameLooks = new();
    static Material NameLook(float mask)
    {
        if (nameLooks.TryGetValue(mask, out var look) && look) return look;
        look = new Material(nameLook) { hideFlags = HideFlags.HideAndDontSave };
        look.SetFloat(MaskLayer, mask);
        return nameLooks[mask] = look;
    }
    static readonly int MaskLayer = Shader.PropertyToID("_Stencil");
    static readonly Dictionary<int, Original> styled = new();
    static readonly Dictionary<int, string> restyledText = new();

    internal static bool Off;

    internal static void Apply(ChatBubble __instance)
    {
        if (Off) return;
        var name = __instance.NameText;
        if (name == null || __instance.TextArea == null) return;
        int id = __instance.GetInstanceID();
        var text = name.text ?? "";
        var look = Modules.Looks.Now(Modules.LookKind.Message);
        if (restyledText.TryGetValue(id, out var done) && done == text) return;
        bool own = look.Color("ink") != null || look.Number("size") != 100;
        bool system = (own || Modules.MessageStyle.Now == null) && text.StartsWith(Utils.FORMAT_TAG_START, System.StringComparison.Ordinal);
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
        name.fontStyle = FontStyles.Normal;
        name.color = Color.white;
        name.lineSpacing = 0f;
        name.fontSize = styled[id].Size * look.Number("size") / 100f;
        name.text = Restyle(text, look.Color("ink"));
        restyledText[id] = name.text;
        Realign(__instance);
    }

    static void Realign(ChatBubble bubble)
    {
        bubble.NameText.ForceMeshUpdate();
        if (bubble.TextArea != null) bubble.TextArea.ForceMeshUpdate();
        bubble.AlignChildren();
    }

    static readonly Regex LineHeight = new(@"</?line-height[^>]*>", RegexOptions.Compiled | RegexOptions.IgnoreCase);
    static readonly Regex ColorTag = new(@"<(color=)?(#[0-9a-fA-F]{3,8}|white|yellow|red|green|blue|orange|purple|black)>", RegexOptions.Compiled | RegexOptions.IgnoreCase);

    internal static string Restyle(string text, Color? ink = null)
    {
        text = LineHeight.Replace(text, "");
        return ColorTag.Replace(text, m =>
        {
            var spec = m.Groups[2].Value;
            if (!TownOfHostL.Platform.HtmlColor.TryParse(spec, out var c)) return m.Value;
            return $"<#{TownOfHostL.Platform.HtmlColor.ToRgba(ink is { } plain && IsPlain(c) ? Modules.Looks.TextOn(Color.white, plain) : Readable(c))}>";
        });
    }

    static bool IsPlain(Color c)
    {
        Color.RGBToHSV(c, out _, out var s, out var v);
        return s < 0.2f && v >= 0.95f;
    }

    internal static Color Readable(Color c)
    {
        if (c == Palette.ImpostorRed) return c;
        Color.RGBToHSV(c, out var h, out var s, out var v);
        if (s < 0.2f)
        {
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

[HarmonyPatch(typeof(ChatBubble), nameof(ChatBubble.SetName))]
[TownOfHostL.Core.Modes.PatchBundle(TownOfHostL.Core.Modes.PatchBundles.Core)]
static class SystemChatStyleNamePatch
{
    [HarmonyPriority(Priority.Last)]
    public static void Postfix(ChatBubble __instance) => SystemChatStylePatch.Apply(__instance);
}
