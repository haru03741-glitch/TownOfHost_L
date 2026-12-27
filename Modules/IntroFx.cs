using System;
using System.Text;
using HarmonyLib;
using TMPro;
using TownOfHostL.Roles.Core;
using UnityEngine;
using Object = UnityEngine.Object;

namespace TownOfHostL.Modules;

public static class IntroFx
{
    public static OptionItem Style;
    static readonly string[] Styles = { "IntroStyle.TOH", "IntroStyle.TOHL" };

    public static void SetupCustomOption()
    {
        Style = StringOptionItem.Create("IntroStyle", Styles, 0, TabGroup.ModMainSettings, false)
            .SetColorcode("#e8c26a");
    }

    public static bool UseMrp => Style?.GetValue() == 1;

    const float PrintAt = 0.0f, PrintTime = 0.22f;
    const float DotsAt = 0.1f, DotsTime = 0.3f;
    const float GhostAt = 0.18f, AlignTime = 0.45f;
    const float InkAt = 0.24f, InkPop = 0.1f;
    const float LabelAt = 0.32f, LabelTime = 0.2f;
    const float BlurbAt = 0.42f, BlurbTime = 0.25f;
    const float MarkAt = 0.5f, MarkTime = 0.18f;

    const float SheetTilt = -1.8f;
    const float BlockLeft = -5.7f, BlockW = 7.1f, BlockH = 4.2f, BlockY = 0.3f;
    const float LabelX = -4.78f, LabelTop = 2.05f;
    const float NameX = -4.3f, NameY = 0.95f, NameW = 5.45f, NameH = 2.3f;
    const float BlurbX = -4.22f, BlurbTop = -0.25f, BlurbW = 5.3f;
    static readonly Vector2 GhostRest = new(0.075f, -0.065f), GhostStart = new(0.32f, -0.22f);

    static GameObject root;
    static Transform rootTf, sheetTf;
    static IntroCutscene owner;
    static SpriteRenderer block, dots, mark;
    static TextMeshPro label, nameText, nameGhost, blurb;
    static Vector2 dotsAt = new(3.5f, 0.05f);
    static float dotsZ = 0.2f;
    static float startedAt, hold = -1f;
    static bool textsTaken;
    static Color blockColor, ghostColor, inkColor, dotsColor;
    static Vector3? crewBase;
    const float CrewShift = 3.5f, CrewLift = 0.55f;

    public static void OnShowRole(IntroCutscene intro)
    {
        if (!UseMrp || intro == null) return;
        Build(intro.transform, intro.RoleText, intro.gameObject.layer);
        owner = intro;
        crewBase = null;
        dotsAt = new(3.5f, 0.05f);
        dotsZ = 0.2f;
        textsTaken = false;
        startedAt = Time.time;
        hold = -1f;
    }

    public static void Preview(float at)
    {
        var hud = HudManager.Instance;
        if (hud == null) return;
        var src = hud.TaskPanel != null ? hud.TaskPanel.taskText : null;
        if (src == null) return;
        Build(hud.transform, src, hud.gameObject.layer);
        owner = null;
        dotsAt = new(3.5f, 0.05f);
        dotsZ = 0.2f;
        var back = Quad("Back", SquareSprite, Color.black, hud.gameObject.layer, 1f, rootTf);
        back.transform.localScale = new Vector3(14f, 7f, 1f);
        back.gameObject.SetActive(true);
        FillFor(PlayerControl.LocalPlayer);
        textsTaken = true;
        startedAt = Time.time;
        hold = at;
    }

    public static void Stop()
    {
        if (root != null) Object.Destroy(root);
        root = null;
        owner = null;
    }

    internal static void Update()
    {
        if (root == null) return;
        if (owner == null && hold < 0f && Time.time - startedAt > 6f) { Stop(); return; }
        if (owner != null)
        {
            if (!owner) { Stop(); return; }
            if (!textsTaken && Time.time - startedAt > 0.04f)
            {
                FillFor(PlayerControl.LocalPlayer);
                textsTaken = true;
            }
            HideVanilla(owner);
        }
        Animate(hold >= 0f ? hold : Time.time - startedAt);
    }

    static void HideVanilla(IntroCutscene intro)
    {
        if (intro.YouAreText) intro.YouAreText.gameObject.SetActive(false);
        if (intro.RoleText) intro.RoleText.gameObject.SetActive(false);
        if (intro.RoleBlurbText) intro.RoleBlurbText.gameObject.SetActive(false);
        if (intro.ourCrewmate)
        {
            var tf = intro.ourCrewmate.transform;
            if (crewBase == null) crewBase = tf.localPosition;
            var to = crewBase.Value + new Vector3(CrewShift, CrewLift, 0f);
            if ((tf.localPosition - to).sqrMagnitude > 0.0001f) tf.localPosition = to;
            var c = rootTf.InverseTransformPoint(tf.position);
            dotsAt = new Vector2(c.x, c.y + 0.35f);
            dotsZ = c.z + 1f;
        }
    }

    static string GetTeamLabel(CustomRoles role) => role.GetCustomRoleTypes() switch
    {
        CustomRoleTypes.Impostor => Translator.GetString("IntroStyle.Impostor"),
        CustomRoleTypes.Madmate => Translator.GetString("IntroStyle.Madmate"),
        CustomRoleTypes.Neutral => Translator.GetString("IntroStyle.Neutral"),
        CustomRoleTypes.Unit => Translator.GetString("IntroStyle.Unit"),
        _ => Translator.GetString("IntroStyle.Crewmate"),
    };

    static Color TeamColor(CustomRoles role) => role.GetCustomRoleTypes() switch
    {
        CustomRoleTypes.Impostor or CustomRoleTypes.Madmate => new Color32(0xd2, 0x26, 0x2a, 0xff),
        CustomRoleTypes.Neutral or CustomRoleTypes.Unit => Utils.GetRoleColor(role),
        _ => new Color32(0x2b, 0x59, 0xc3, 0xff),
    };

    static void FillFor(PlayerControl pc)
    {
        var role = pc.GetRoleClass()?.DisplayedRole ?? pc.GetCustomRole();
        var info = pc.GetRoleInfo();
        if (TownOfHostL.Roles.AddOns.Common.Guesser.ShouldWarn(pc))
            info += "\n<size=75%>" + Translator.GetString("SaruWarningText") + "</size>";
        FillTexts(GetTeamLabel(role), Utils.GetRoleName(role), info + AddOnLine(pc), role);
    }

    static string AddOnLine(PlayerControl pc)
    {
        var state = PlayerState.GetByPlayerId(pc.PlayerId);
        if (state == null) return "";
        var sb = new StringBuilder();
        foreach (var sub in state.SubRoles)
        {
            if ((TownOfHostL.Roles.AddOns.AddOnList.Get(sub)?.StandsFor ?? CustomRoles.NotAssigned) != CustomRoles.NotAssigned) continue;
            var c = (Color32)Utils.GetRoleColor(sub);
            if (sb.Length > 0) sb.Append("　");
            sb.Append($"<color=#{c.r:X2}{c.g:X2}{c.b:X2}>■</color>{Utils.GetRoleName(sub).RemoveHtmlTags()}");
        }
        if (sb.Length == 0) return "";
        return "\n<line-height=150%>\n</line-height><size=72%>" + sb + "</size>";
    }

    static void FillTexts(string teamLabel, string roleName, string info, CustomRoles role)
    {
        var roleColor = AsInk(Utils.GetRoleColor(role));
        blockColor = AsInk(TeamColor(role));
        bool light = Luma(blockColor) > 0.55f;
        inkColor = light ? new Color32(0x1a, 0x18, 0x16, 0xff) : new Color32(0xf6, 0xf0, 0xe2, 0xff);
        ghostColor = Diff(roleColor, blockColor) > 0.28f ? roleColor : Shade(blockColor, light ? 0.6f : 0.45f);
        dotsColor = Luma(roleColor) > 0.3f ? roleColor : blockColor;

        var plainName = (roleName ?? "").RemoveHtmlTags().Trim();
        nameText.text = nameGhost.text = plainName;
        label.text = Stack(teamLabel.RemoveHtmlTags().Trim());
        ApplyLabelDirection();
        blurb.text = info ?? "";

        block.color = blockColor;
        dots.color = dotsColor;
        mark.color = inkColor;
        nameText.color = inkColor;
        nameGhost.color = ghostColor;
        label.color = inkColor;
        blurb.color = inkColor;
    }

    static bool labelVertical;
    static string Stack(string s)
    {
        labelVertical = true;
        foreach (var ch in s) if (ch < 0x2e80 && !char.IsWhiteSpace(ch)) { labelVertical = false; break; }
        if (!labelVertical) return $"<cspace=0.12em>{s}</cspace>";
        var sb = new StringBuilder();
        foreach (var ch in s)
        {
            if (char.IsWhiteSpace(ch)) continue;
            if (sb.Length > 0) sb.Append('\n');
            sb.Append(ch is 'ー' or '－' or '-' ? '｜' : ch);
        }
        return "<line-height=102%>" + sb + "</line-height>";
    }

    static Color AsInk(Color c)
    {
        Color.RGBToHSV(c, out var h, out var sat, out var val);
        var o = Color.HSVToRGB(h, Mathf.Min(sat, 0.78f), Mathf.Min(val, 0.86f));
        o.a = 1f;
        return o;
    }

    static float Luma(Color c) => 0.299f * c.r + 0.587f * c.g + 0.114f * c.b;
    static float Diff(Color a, Color b) => Mathf.Abs(a.r - b.r) + Mathf.Abs(a.g - b.g) + Mathf.Abs(a.b - b.b);
    static Color Shade(Color c, float v) => new(c.r * v, c.g * v, c.b * v, 1f);
    static Color WithA(Color c, float a) => new(c.r, c.g, c.b, a);

    static float Ease(float t) => 1f - Mathf.Pow(1f - Mathf.Clamp01(t), 3f);
    static float Back(float t)
    {
        t = Mathf.Clamp01(t);
        const float s = 1.8f;
        t -= 1f;
        return 1f + t * t * ((s + 1f) * t + s);
    }

    static void Animate(float t)
    {
        float p = Ease((t - PrintAt) / PrintTime);
        float drift = Mathf.Max(0f, t - PrintAt - PrintTime);
        block.gameObject.SetActive(p > 0.001f);
        block.transform.localPosition = new Vector3(BlockLeft - drift * 0.04f, BlockY, 0f);
        block.transform.localScale = new Vector3(p, 1f, 1f);

        float d = (t - DotsAt) / DotsTime;
        dots.gameObject.SetActive(d > 0f);
        if (d > 0f)
        {
            float k = Mathf.Lerp(0.7f, 1f, Back(d));
            dots.transform.localPosition = new Vector3(dotsAt.x, dotsAt.y, dotsZ);
            dots.transform.localScale = new Vector3(k, k, 1f);
            dots.transform.localRotation = Quaternion.Euler(0f, 0f, 12f - (t - DotsAt) * 2.5f);
            dots.color = WithA(dotsColor, Mathf.Clamp01(d * 2.5f));
        }

        float g = t - GhostAt;
        nameGhost.gameObject.SetActive(g >= 0f);
        if (g >= 0f)
        {
            var off = Vector2.Lerp(GhostStart, GhostRest, Ease(g / AlignTime));
            nameGhost.transform.localPosition = new Vector3(NameX + off.x + drift * 0.02f, NameY + off.y, -0.45f);
            nameGhost.alpha = Mathf.Clamp01(g / 0.06f);
        }

        float n = (t - InkAt) / InkPop;
        nameText.gameObject.SetActive(n >= 0f);
        if (n >= 0f)
        {
            float k = Mathf.Lerp(1.1f, 1f, Back(n));
            nameText.transform.localScale = nameGhost.transform.localScale = new Vector3(k, k, 1f);
            nameText.transform.localPosition = new Vector3(NameX + drift * 0.02f, NameY, -0.5f);
        }

        float l = Ease((t - LabelAt) / LabelTime);
        label.gameObject.SetActive(t >= LabelAt);
        label.alpha = l * 0.9f;
        label.transform.localPosition = new Vector3(LabelX, LabelTop + (1f - l) * 0.25f, -0.5f);

        float b = Ease((t - BlurbAt) / BlurbTime);
        blurb.gameObject.SetActive(t >= BlurbAt);
        blurb.alpha = b;
        blurb.transform.localPosition = new Vector3(BlurbX + drift * 0.02f, BlurbTop - (1f - b) * 0.1f, -0.5f);

        float m = Ease((t - MarkAt) / MarkTime);
        mark.gameObject.SetActive(t >= MarkAt);
        mark.transform.localRotation = Quaternion.Euler(0f, 0f, (1f - m) * 40f);
        mark.color = WithA(inkColor, m * 0.75f);
    }

    static void Build(Transform parent, TextMeshPro fontSrc, int layer)
    {
        Stop();
        root = new GameObject("TohlIntroFx") { layer = layer };
        rootTf = root.transform;
        rootTf.SetParent(parent, false);
        rootTf.localPosition = new Vector3(0f, 0f, -40f);
        rootTf.localScale = Vector3.one;

        var sheet = new GameObject("Sheet") { layer = layer };
        sheetTf = sheet.transform;
        sheetTf.SetParent(rootTf, false);
        sheetTf.localRotation = Quaternion.Euler(0f, 0f, SheetTilt);

        block = Quad("Block", BlockSprite, Color.white, layer, 0f, sheetTf);
        mark = Quad("Mark", MarkSprite, Color.white, layer, -0.4f, sheetTf);
        mark.transform.localPosition = new Vector3(BlockLeft + BlockW - 0.05f, BlockY + BlockH * 0.5f - 0.05f, -0.4f);
        dots = Quad("Dots", DotsSprite, Color.white, layer, 0.2f, rootTf);

        nameGhost = Text("NameGhost", fontSrc, layer, TextAlignmentOptions.Left, sheetTf);
        nameText = Text("Name", fontSrc, layer, TextAlignmentOptions.Left, sheetTf);
        foreach (var tmp in new[] { nameGhost, nameText })
        {
            tmp.fontStyle = FontStyles.Bold;
            tmp.characterSpacing = -3f;
            tmp.rectTransform.sizeDelta = new Vector2(NameW, NameH);
            tmp.enableAutoSizing = true;
            tmp.fontSizeMin = 3.5f;
            tmp.fontSizeMax = 15f;
            tmp.fontSharedMaterial = PlainFont(fontSrc.fontSharedMaterial, 0.05f);
        }

        label = Text("Label", fontSrc, layer, TextAlignmentOptions.Top, sheetTf);
        label.fontSize = 2.3f;
        label.fontStyle = FontStyles.Bold;
        label.rectTransform.pivot = new Vector2(0.5f, 1f);
        label.rectTransform.sizeDelta = new Vector2(0.6f, 4f);
        label.enableWordWrapping = false;

        blurb = Text("Blurb", fontSrc, layer, TextAlignmentOptions.TopLeft, sheetTf);
        blurb.fontSize = 2.9f;
        blurb.rectTransform.pivot = new Vector2(0f, 1f);
        blurb.rectTransform.sizeDelta = new Vector2(BlurbW, 1.9f);
        blurb.enableWordWrapping = true;
        label.fontSharedMaterial = blurb.fontSharedMaterial = PlainFont(fontSrc.fontSharedMaterial, 0.02f);

        Animate(0f);
    }

    static readonly System.Collections.Generic.Dictionary<(IntPtr, float), Material> plainFonts = new();
    static Material PlainFont(Material src, float dilate)
    {
        if (!src) return src;
        if (plainFonts.TryGetValue((src.Pointer, dilate), out var m) && m) return m;
        m = new Material(src) { name = src.name + " (TohlIntroPrint)" };
        m.DisableKeyword(ShaderUtilities.Keyword_Outline);
        m.DisableKeyword(ShaderUtilities.Keyword_Underlay);
        m.DisableKeyword("UNDERLAY_INNER");
        m.SetFloat(ShaderUtilities.ID_OutlineWidth, 0f);
        m.SetFloat(ShaderUtilities.ID_OutlineSoftness, 0f);
        m.SetFloat(ShaderUtilities.ID_UnderlayOffsetX, 0f);
        m.SetFloat(ShaderUtilities.ID_UnderlayOffsetY, 0f);
        m.SetFloat(ShaderUtilities.ID_UnderlaySoftness, 0f);
        m.SetColor(ShaderUtilities.ID_UnderlayColor, Color.clear);
        m.SetFloat(ShaderUtilities.ID_FaceDilate, dilate);
        m.hideFlags = HideFlags.DontUnloadUnusedAsset;
        plainFonts[(src.Pointer, dilate)] = m;
        return m;
    }

    static void ApplyLabelDirection()
    {
        if (label == null) return;
        label.transform.localRotation = labelVertical ? Quaternion.identity : Quaternion.Euler(0f, 0f, 90f);
        label.alignment = labelVertical ? TextAlignmentOptions.Top : TextAlignmentOptions.Right;
        label.rectTransform.pivot = labelVertical ? new Vector2(0.5f, 1f) : new Vector2(1f, 0.5f);
        label.rectTransform.sizeDelta = labelVertical ? new Vector2(0.6f, 4f) : new Vector2(4f, 0.6f);
    }

    static SpriteRenderer Quad(string name, Sprite sprite, Color color, int layer, float z, Transform parent)
    {
        var go = new GameObject(name) { layer = layer };
        go.transform.SetParent(parent, false);
        go.transform.localPosition = new Vector3(0f, 0f, z);
        var sr = go.AddComponent<SpriteRenderer>();
        sr.sprite = sprite;
        sr.color = color;
        go.SetActive(false);
        return sr;
    }

    static TextMeshPro Text(string name, TextMeshPro src, int layer, TextAlignmentOptions align, Transform parent)
    {
        var go = new GameObject(name) { layer = layer };
        go.transform.SetParent(parent, false);
        var tmp = go.AddComponent<TextMeshPro>();
        tmp.font = src.font;
        tmp.fontSharedMaterial = src.fontSharedMaterial;
        tmp.fontSize = 3f;
        tmp.alignment = align;
        tmp.enableWordWrapping = false;
        tmp.richText = true;
        tmp.rectTransform.pivot = new Vector2(0f, 0.5f);
        tmp.rectTransform.sizeDelta = new Vector2(10f, 1.5f);
        tmp.text = "";
        go.SetActive(false);
        return tmp;
    }

    static Sprite square, blockSprite, dotsSprite, markSprite;

    static Sprite SquareSprite => square ??= Make(4, 4, new Vector2(0.5f, 0.5f), 4f, (x, y) => 1f);

    static float Hash(float n) => Mathf.Abs(Mathf.Sin(n * 127.1f + 311.7f) * 43758.5453f) % 1f;
    static float Hash2(float x, float y) => Hash(x * 12.9898f + y * 78.233f);
    static float Noise(float x, float seed)
    {
        float i = Mathf.Floor(x), f = x - i;
        float u = f * f * (3f - 2f * f);
        return Mathf.Lerp(Hash(i + seed * 17.3f), Hash(i + 1f + seed * 17.3f), u);
    }

    const int BlockPxW = 740, BlockPxH = 430;
    static Sprite BlockSprite => blockSprite ??= Make(BlockPxW, BlockPxH, new Vector2(0f, 0.5f), BlockPxW / BlockW, (u, v) =>
    {
        float x = u * BlockW, y = (v + 1f) * 0.5f * BlockH;
        float px = BlockW / BlockPxW;
        float top = BlockH - 0.03f - 0.045f * Noise(x * 5f, 1f) - 0.02f * Noise(x * 23f, 2f);
        float bottom = 0.03f + 0.045f * Noise(x * 4.3f, 3f) + 0.02f * Noise(x * 19f, 4f);
        float left = 0.03f + 0.04f * Noise(y * 6f, 5f);
        float right = BlockW - 0.03f - 0.05f * Noise(y * 5f, 6f) - 0.02f * Noise(y * 21f, 7f);
        float a = Mathf.Clamp01((top - y) / px) * Mathf.Clamp01((y - bottom) / px)
                * Mathf.Clamp01((x - left) / px) * Mathf.Clamp01((right - x) / px);
        if (a <= 0f) return 0f;
        a *= 0.93f + 0.07f * Noise(y * 9f + Noise(x * 0.6f, 8f) * 2f, 9f);
        float edge = Mathf.Min(Mathf.Min(top - y, y - bottom), Mathf.Min(x - left, right - x));
        float chance = 0.997f - 0.035f * Mathf.Clamp01(1f - edge / 0.25f);
        if (Hash2(Mathf.Floor(x / px / 2f), Mathf.Floor(y / px / 2f)) > chance) a *= 0.25f;
        return a;
    });

    const float DotsSize = 3.4f;
    static Sprite DotsSprite => dotsSprite ??= Make(320, 320, new Vector2(0.5f, 0.5f), 320f / DotsSize, (u, v) =>
    {
        float x = u * 2f - 1f, y = v;
        float r = Mathf.Sqrt(x * x + y * y);
        if (r > 1f) return 0f;
        const float cells = 17f;
        float cx = (Mathf.Floor((x + 1f) * 0.5f * cells) + 0.5f) / cells * 2f - 1f;
        float cy = (Mathf.Floor((y + 1f) * 0.5f * cells) + 0.5f) / cells * 2f - 1f;
        float cr = Mathf.Sqrt(cx * cx + cy * cy);
        float cell = 2f / cells;
        float rad = cell * 0.5f * 1.12f * Mathf.Pow(Mathf.Clamp01(1f - cr * 0.95f), 0.7f);
        float dd = Mathf.Sqrt((x - cx) * (x - cx) + (y - cy) * (y - cy));
        return Mathf.Clamp01((rad - dd) * 160f);
    });

    const float MarkSize = 0.46f;
    static Sprite MarkSprite => markSprite ??= Make(96, 96, new Vector2(0.5f, 0.5f), 96f / MarkSize, (u, v) =>
    {
        float x = u * 2f - 1f, y = v;
        float r = Mathf.Sqrt(x * x + y * y);
        const float w = 0.045f, k = 60f;
        float ring = Mathf.Clamp01((w - Mathf.Abs(r - 0.55f)) * k);
        float cross = Mathf.Max(Mathf.Clamp01((w - Mathf.Abs(x)) * k), Mathf.Clamp01((w - Mathf.Abs(y)) * k)) * (r < 0.98f ? 1f : 0f);
        return Mathf.Max(ring, cross);
    });

    static Sprite Make(int w, int h, Vector2 pivot, float ppu, Func<float, float, float> alpha)
    {
        var tex = new Texture2D(w, h, TextureFormat.RGBA32, false) { filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp };
        var px = new Color32[w * h];
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                float u = (x + 0.5f) / w;
                float v = (y + 0.5f) / h * 2f - 1f;
                px[y * w + x] = new Color32(255, 255, 255, (byte)(Mathf.Clamp01(alpha(u, v)) * 255f));
            }
        tex.SetPixels32(px);
        tex.Apply(false, true);
        tex.hideFlags |= HideFlags.HideAndDontSave;
        var sp = Sprite.Create(tex, new Rect(0, 0, w, h), pivot, ppu);
        sp.hideFlags |= HideFlags.HideAndDontSave;
        return sp;
    }
}

[HarmonyPatch(typeof(HudManager), nameof(HudManager.Update))]
[TownOfHostL.Core.Modes.PatchBundle(TownOfHostL.Core.Modes.PatchBundles.Core)]
static class IntroFxUpdatePatch
{
    public static void Postfix()
    {
        try { IntroFx.Update(); }
        catch (Exception e) { Logger.Exception(e, nameof(IntroFx)); IntroFx.Stop(); }
    }
}
