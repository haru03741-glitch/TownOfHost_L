using System;
using System.Text;
using HarmonyLib;
using TMPro;
using TownOfHostL.Roles.Core;
using UnityEngine;
using Object = UnityEngine.Object;

namespace TownOfHostL.Modules;

/// <summary>
/// 役職の画面 (イントロの 2 枚目) を、普段と違う形で見せる (設定・ホストと MOD を入れた人の画面だけ)。
///
/// TOH 式は今までのまま。TOH-L 式は「2 色刷りのポスター」にそろえる。
/// 陣営の色の 1 版目を紙に刷り (縁は版の欠けで少しがたつき、インクのかすれの点が残る)、
/// その上に役職の名前を 2 版目で大きく刷る。2 版目はわざと少しずらして刷り、刷り直したように重なって合う。
/// 陣営は縦書きで版の左の余白へ、目的は名前の下に 1 行。自分の姿の後ろには役職の色の網点の丸を刷る。
/// 飾りは版の角のトンボ (位置合わせの印) だけ。光・ぼかし・半透明の板は使わない。
///
/// 本編の役職の画面の文字 (あなたは・役職の名前・説明) は隠し、TOH が書き込んだ中身をそのまま使う。
/// イントロの進み方 (長さ) は変えない。
/// </summary>
public static class IntroFx
{
    public static OptionItem Style;
    static readonly string[] Styles = { "IntroStyle.TOH", "IntroStyle.TOHL" };

    public static void SetupCustomOption()
    {
        Style = StringOptionItem.Create("IntroStyle", Styles, 0, TabGroup.ModMainSettings, false)
            .SetColorcode("#e8c26a");
    }

    /// <summary>TOH-L 式で見せる設定か</summary>
    public static bool UseMrp => Style?.GetValue() == 1;

    // ---- 時間 (役職の画面が始まってからの秒数) ----
    const float PrintAt = 0.0f, PrintTime = 0.22f;   // 1 版目がローラーで左から刷られる
    const float DotsAt = 0.1f, DotsTime = 0.3f;      // 網点の丸
    const float GhostAt = 0.18f, AlignTime = 0.45f;  // 2 版目 (ずれた刷り) が出て、合っていく
    const float InkAt = 0.24f, InkPop = 0.1f;        // 名前の本刷り
    const float LabelAt = 0.32f, LabelTime = 0.2f;
    const float BlurbAt = 0.42f, BlurbTime = 0.25f;
    const float MarkAt = 0.5f, MarkTime = 0.18f;

    // ---- 配置 (画面の真ん中が 0・縦の半分が 3)。紙は少し傾けて貼る ----
    const float SheetTilt = -1.8f;
    const float BlockLeft = -5.7f, BlockW = 7.1f, BlockH = 4.2f, BlockY = 0.3f;
    const float LabelX = -4.78f, LabelTop = 2.05f;
    const float NameX = -4.3f, NameY = 0.95f, NameW = 5.45f, NameH = 2.3f;
    const float BlurbX = -4.22f, BlurbTop = -0.25f, BlurbW = 5.3f;
    // 刷りのずれ (合った後に残す量と、出始めの量)
    static readonly Vector2 GhostRest = new(0.075f, -0.065f), GhostStart = new(0.32f, -0.22f);

    static GameObject root;
    static Transform rootTf, sheetTf;
    static IntroCutscene owner;
    static SpriteRenderer block, dots, mark;
    static TextMeshPro label, nameText, nameGhost, blurb;
    // 網点の丸の真ん中 (自分の姿の所)。確かめ用で姿が無い時はこのまま
    static Vector2 dotsAt = new(3.5f, 0.05f);
    // 網点の丸の奥行き。自分の姿より奥に置く
    static float dotsZ = 0.2f;
    static float startedAt, hold = -1f;
    static bool textsTaken;
    static Color blockColor, ghostColor, inkColor, dotsColor;
    static Vector3? crewBase;
    const float CrewShift = 3.5f, CrewLift = 0.55f;

    // ---- 始めと終わり ----

    /// <summary>役職の画面の頭で呼ぶ (SetUpRoleTextPatch から)</summary>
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

    /// <summary>確かめ用: 役職の画面でなくても、自分の役職で出す。at を渡すとその時間で止める</summary>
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
        // 確かめ用は、本物のイントロと同じく黒い背景の上に出す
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

    // ---- 毎フレーム ----

    internal static void Update()
    {
        if (root == null) return;
        if (owner == null && hold < 0f && Time.time - startedAt > 6f) { Stop(); return; }
        if (owner != null)
        {
            if (!owner) { Stop(); return; }
            // TOH が役職の画面の文字を書き込むのは、始まってから 1 フレーム後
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
        // 自分の姿は版と重なるので、右 (網点の丸の上) へずらす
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

    // 1 版目のインク。クルーは刷りの青、インポスター側は朱に近い赤、それ以外は役職の色
    static Color TeamColor(CustomRoles role) => role.GetCustomRoleTypes() switch
    {
        CustomRoleTypes.Impostor or CustomRoleTypes.Madmate => new Color32(0xd2, 0x26, 0x2a, 0xff),
        CustomRoleTypes.Neutral or CustomRoleTypes.Unit => Utils.GetRoleColor(role),
        _ => new Color32(0x2b, 0x59, 0xc3, 0xff),
    };

    // 役職の名前 (ラストなどの頭の字は付けない)・役職の説明・属性
    static void FillFor(PlayerControl pc)
    {
        var role = pc.GetRoleClass()?.DisplayedRole ?? pc.GetCustomRole();
        var info = pc.GetRoleInfo();
        if (TownOfHostL.Roles.AddOns.Common.Guesser.ShouldWarn(pc))
            info += "\n<size=75%>" + Translator.GetString("SaruWarningText") + "</size>";
        FillTexts(GetTeamLabel(role), Utils.GetRoleName(role), info + AddOnLine(pc), role);
    }

    // 属性は説明の下に、名前を「・」でつないで 1 行に並べる (色は頭の小さい四角だけ)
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
        // 版の色が明るい時は墨で、暗い時は紙の白で刷る
        bool light = Luma(blockColor) > 0.55f;
        inkColor = light ? new Color32(0x1a, 0x18, 0x16, 0xff) : new Color32(0xf6, 0xf0, 0xe2, 0xff);
        // ずれた 2 版目は役職の色。版の色と近すぎて見えない時は、版の色を濃くした色
        ghostColor = Diff(roleColor, blockColor) > 0.28f ? roleColor : Shade(blockColor, light ? 0.6f : 0.45f);
        // 網点は黒い背景に刷るので、暗すぎる役職の色なら版の色にする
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

    // 縦書き: 字を 1 字ずつ改行して積む (伸ばす棒は縦の棒に)。英字があれば横書きのまま 90 度倒す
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

    // 刷りのインクに寄せる: 蛍光のような強すぎる色は、彩度と明るさを少し落とす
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

    // ---- 動き ----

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
        // 1 版目: 左の端からローラーで刷られる。刷り終えた後もごくゆっくり左へ流れる (止まった絵に見せない)
        float p = Ease((t - PrintAt) / PrintTime);
        float drift = Mathf.Max(0f, t - PrintAt - PrintTime);
        block.gameObject.SetActive(p > 0.001f);
        block.transform.localPosition = new Vector3(BlockLeft - drift * 0.04f, BlockY, 0f);
        block.transform.localScale = new Vector3(p, 1f, 1f);

        // 網点の丸: 自分の姿の後ろで、小さい所から刷られる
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

        // 2 版目: ずれた所に出て、刷り直したように本刷りの位置へ寄っていく (少しだけずれを残す)
        float g = t - GhostAt;
        nameGhost.gameObject.SetActive(g >= 0f);
        if (g >= 0f)
        {
            var off = Vector2.Lerp(GhostStart, GhostRest, Ease(g / AlignTime));
            nameGhost.transform.localPosition = new Vector3(NameX + off.x + drift * 0.02f, NameY + off.y, -0.45f);
            nameGhost.alpha = Mathf.Clamp01(g / 0.06f);
        }

        // 本刷り: 少し大きい所から版に押し付けられる
        float n = (t - InkAt) / InkPop;
        nameText.gameObject.SetActive(n >= 0f);
        if (n >= 0f)
        {
            float k = Mathf.Lerp(1.1f, 1f, Back(n));
            nameText.transform.localScale = nameGhost.transform.localScale = new Vector3(k, k, 1f);
            nameText.transform.localPosition = new Vector3(NameX + drift * 0.02f, NameY, -0.5f);
        }

        // 陣営: 版の左の余白に、上から差し込む
        float l = Ease((t - LabelAt) / LabelTime);
        label.gameObject.SetActive(t >= LabelAt);
        label.alpha = l * 0.9f;
        label.transform.localPosition = new Vector3(LabelX, LabelTop + (1f - l) * 0.25f, -0.5f);

        // 目的: 名前の下に出る
        float b = Ease((t - BlurbAt) / BlurbTime);
        blurb.gameObject.SetActive(t >= BlurbAt);
        blurb.alpha = b;
        blurb.transform.localPosition = new Vector3(BlurbX + drift * 0.02f, BlurbTop - (1f - b) * 0.1f, -0.5f);

        // トンボ: 版の右上の角に、回りながら止まる
        float m = Ease((t - MarkAt) / MarkTime);
        mark.gameObject.SetActive(t >= MarkAt);
        mark.transform.localRotation = Quaternion.Euler(0f, 0f, (1f - m) * 40f);
        mark.color = WithA(inkColor, m * 0.75f);
    }

    // ---- 部品を作る ----

    static void Build(Transform parent, TextMeshPro fontSrc, int layer)
    {
        Stop();
        root = new GameObject("TohlIntroFx") { layer = layer };
        rootTf = root.transform;
        rootTf.SetParent(parent, false);
        rootTf.localPosition = new Vector3(0f, 0f, -40f);
        rootTf.localScale = Vector3.one;

        // 紙: 版と字を載せて少し傾ける (網点の丸は自分の姿に付けるので紙に載せない)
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

    // 本編の字の材質は黒い縁と影が付く (ステッカーのように見える)。縁と影を外し、刷った字のように少しだけ太らせた材質を作る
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

    /// <summary>陣営の字の向き (縦書きか倒すか) は、中身を入れてから決まる</summary>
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

    // ---- 手で決めた形の絵 (どれも白で描き、色は刷る時に付ける) ----

    static Sprite square, blockSprite, dotsSprite, markSprite;

    static Sprite SquareSprite => square ??= Make(4, 4, new Vector2(0.5f, 0.5f), 4f, (x, y) => 1f);

    // 決まった種から作るでこぼこ (毎回同じ形になる)
    static float Hash(float n) => Mathf.Abs(Mathf.Sin(n * 127.1f + 311.7f) * 43758.5453f) % 1f;
    static float Hash2(float x, float y) => Hash(x * 12.9898f + y * 78.233f);
    static float Noise(float x, float seed)
    {
        float i = Mathf.Floor(x), f = x - i;
        float u = f * f * (3f - 2f * f);
        return Mathf.Lerp(Hash(i + seed * 17.3f), Hash(i + 1f + seed * 17.3f), u);
    }

    // 1 版目: 平たい長方形。縁は版の欠けで少しがたつき、ローラーのむらの筋と、インクの乗らなかった点が残る
    const int BlockPxW = 740, BlockPxH = 430;
    static Sprite BlockSprite => blockSprite ??= Make(BlockPxW, BlockPxH, new Vector2(0f, 0.5f), BlockPxW / BlockW, (u, v) =>
    {
        float x = u * BlockW, y = (v + 1f) * 0.5f * BlockH;
        float px = BlockW / BlockPxW;
        // 縁ごとに別のがたつき (細かい欠けと、ゆるいうねり)
        float top = BlockH - 0.03f - 0.045f * Noise(x * 5f, 1f) - 0.02f * Noise(x * 23f, 2f);
        float bottom = 0.03f + 0.045f * Noise(x * 4.3f, 3f) + 0.02f * Noise(x * 19f, 4f);
        float left = 0.03f + 0.04f * Noise(y * 6f, 5f);
        float right = BlockW - 0.03f - 0.05f * Noise(y * 5f, 6f) - 0.02f * Noise(y * 21f, 7f);
        float a = Mathf.Clamp01((top - y) / px) * Mathf.Clamp01((y - bottom) / px)
                * Mathf.Clamp01((x - left) / px) * Mathf.Clamp01((right - x) / px);
        if (a <= 0f) return 0f;
        // ローラーのむら: 横に流れる薄い筋
        a *= 0.93f + 0.07f * Noise(y * 9f + Noise(x * 0.6f, 8f) * 2f, 9f);
        // かすれ: インクの乗らなかった小さい点。縁の近くほど多い
        float edge = Mathf.Min(Mathf.Min(top - y, y - bottom), Mathf.Min(x - left, right - x));
        float chance = 0.997f - 0.035f * Mathf.Clamp01(1f - edge / 0.25f);
        if (Hash2(Mathf.Floor(x / px / 2f), Mathf.Floor(y / px / 2f)) > chance) a *= 0.25f;
        return a;
    });

    // 網点の丸: 格子に並べた点を、真ん中ほど大きく、外ほど小さくする (外の縁で消える)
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

    // トンボ: 丸と十字の位置合わせの印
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
