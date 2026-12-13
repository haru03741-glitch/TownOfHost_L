using System;
using System.Collections.Generic;
using HarmonyLib;
using TMPro;
using TownOfHostL.Roles.Core;
using UnityEngine;
using Object = UnityEngine.Object;

namespace TownOfHostL.Modules;

/// <summary>
/// 役職の画面 (イントロの 2 枚目) を、普段と違う形で見せる (設定・ホストと MOD を入れた人の画面だけ)。
///
/// TOH 式は今までのまま。MRP 式はサムライの立ち合いの幕を元にした形で、
/// 上下から黒い帯が入り、陣営の色の筆の跡が左から払われ、斜めに斬り線が走って役職の名前が押し出され、
/// 最後に役職の頭の字の判子が押される。
/// 絵はどれも、ここで手で決めた形 (筆の毛の跡・かすれ・判子の欠け) をその場で描く。ぼかしや光は使わない。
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
    const float BandIn = 0.18f;          // 帯が入りきる
    const float BrushAt = 0.06f, BrushTime = 0.2f;
    const float SlashAt = 0.2f, SlashTime = 0.08f, SlashFade = 0.16f;
    const float NameAt = 0.26f, NamePop = 0.12f;
    const float StampAt = 0.55f, StampPop = 0.09f;
    const float BlurbAt = 0.62f, BlurbTime = 0.25f;
    const float ShakeTime = 0.18f;

    // ---- 配置 (画面の真ん中が 0・縦の半分が 3) ----
    const float BandH = 0.62f;           // 帯の厚さ
    const float RowY = 0.95f;            // 筆と名前の高さ
    const float BrushW = 8.6f, BrushH = 1.75f;
    const float NameX = -3.55f;          // 名前の左の端

    static GameObject root;
    static Transform rootTf;
    static IntroCutscene owner;
    // 板は斬り線で上と下に斬られる (brush = 上・brushLow = 下)
    static SpriteRenderer bandTop, bandBottom, brush, brushLow, brushShadow, slash, burst, rule;
    static TextMeshPro team, nameText, nameShadow, blurb;
    // 集中線の真ん中 (自分の姿の所)。確かめ用で姿が無い時はこのまま
    static Vector2 burstAt = new(3.5f, RowY - 0.2f);
    // 集中線の奥行き。自分の姿より奥に置く
    static float burstZ = 0.2f;
    static readonly SpriteRenderer[] drops = new SpriteRenderer[DropCount];
    static readonly SpriteRenderer[] winds = new SpriteRenderer[WindCount];
    static string plainName = "";
    static string lastNameRich;
    const int DropCount = 11, BrushDrops = 6, WindCount = 6;
    const float CharGap = 0.035f, CharDrop = 0.16f;
    static float startedAt, hold = -1f;
    static bool textsTaken;
    static Color roleColor, teamColor;
    static bool shaken;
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
        burstAt = new(3.5f, RowY - 0.2f);
        burstZ = 0.2f;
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
        burstAt = new(3.5f, RowY - 0.2f);
        burstZ = 0.2f;
        // 確かめ用は、本物のイントロと同じく黒い背景の上に出す
        var back = Quad("Back", SquareSprite, Color.black, hud.gameObject.layer, 1f);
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
        // 自分の姿は説明の文と重なるので、右下 (判子の下) へずらす
        if (intro.ourCrewmate)
        {
            var tf = intro.ourCrewmate.transform;
            if (crewBase == null) crewBase = tf.localPosition;
            var to = crewBase.Value + new Vector3(CrewShift, CrewLift, 0f);
            if ((tf.localPosition - to).sqrMagnitude > 0.0001f) tf.localPosition = to;
            var c = rootTf.InverseTransformPoint(tf.position);
            burstAt = new Vector2(c.x, c.y + 0.35f);
            burstZ = c.z + 1f;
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
        CustomRoleTypes.Impostor or CustomRoleTypes.Madmate => new Color32(0xc8, 0x1e, 0x1e, 0xff),
        CustomRoleTypes.Neutral or CustomRoleTypes.Unit => Utils.GetRoleColor(role),
        _ => new Color32(0x2f, 0x6f, 0xd6, 0xff),
    };

    // 役職の名前 (ラストなどの頭の字は付けない)・役職の説明・属性の札
    static void FillFor(PlayerControl pc)
    {
        var role = pc.GetRoleClass()?.DisplayedRole ?? pc.GetCustomRole();
        FillTexts(GetTeamLabel(role), Utils.GetRoleName(role), pc.GetRoleInfo() + AddOnTags(pc), role);
    }

    // 属性は説明の文に続けず、札にして 1 行に並べる
    static string AddOnTags(PlayerControl pc)
    {
        var state = PlayerState.GetByPlayerId(pc.PlayerId);
        if (state == null) return "";
        var sb = new System.Text.StringBuilder();
        foreach (var sub in state.SubRoles)
        {
            if ((TownOfHostL.Roles.AddOns.AddOnList.Get(sub)?.StandsFor ?? CustomRoles.NotAssigned) != CustomRoles.NotAssigned) continue;
            var c = (Color32)Utils.GetRoleColor(sub);
            // 札は属性の色の四角と名前 (TMP の mark は字の上に塗られて字が消えるので使わない)
            sb.Append($"<color=#{c.r:X2}{c.g:X2}{c.b:X2}>■</color><color=#E8E8E8>{Utils.GetRoleName(sub)}</color>　　");
        }
        if (sb.Length == 0) return "";
        return "\n<line-height=170%>\n</line-height><size=90%><b>" + sb.ToString().TrimEnd() + "</b></size>";
    }

    static void FillTexts(string teamLabel, string roleName, string info, CustomRoles role)
    {
        roleColor = Utils.GetRoleColor(role);
        teamColor = TeamColor(role);
        var plainName = (roleName ?? "").RemoveHtmlTags().Trim();
        team.text = $"<cspace=0.35em>{teamLabel}</cspace>";
        IntroFx.plainName = plainName;
        lastNameRich = null;
        nameText.text = plainName;
        nameShadow.text = plainName;
        // 名前が長い時は、筆の幅に収まる大きさまで縮める
        nameText.fontSize = nameShadow.fontSize = plainName.Length switch { <= 4 => 9f, <= 6 => 7.6f, <= 8 => 6.2f, _ => 5f };
        blurb.text = info ?? "";
        brush.color = brushLow.color = Dark(roleColor, 0.9f);
        brushShadow.color = Dark(teamColor, 0.45f);
        nameShadow.color = Dark(teamColor, 0.5f);
        rule.color = roleColor;
        team.color = Color.Lerp(roleColor, Color.white, 0.55f);
        shaken = false;
    }

    static Color Dark(Color c, float v) => new(c.r * v, c.g * v, c.b * v, 1f);

    // ---- 動き ----

    static float Ease(float t) => 1f - Mathf.Pow(1f - Mathf.Clamp01(t), 3f);
    static float Back(float t)
    {
        t = Mathf.Clamp01(t);
        const float s = 2.2f;
        t -= 1f;
        return 1f + t * t * ((s + 1f) * t + s);
    }

    static void Animate(float t)
    {
        // 帯: 上下から入る
        float b = Ease(t / BandIn) * BandH;
        SetQuad(bandTop, 0f, 3f - b * 0.5f, 12f, b);
        SetQuad(bandBottom, 0f, -3f + b * 0.5f, 12f, b);

        // 筆: 左を軸に払う (幅だけ伸ばす)。影の筆は少し遅れて下へずれる
        float bw = Ease((t - BrushAt) / BrushTime);
        // 払い終えた後も、筆はゆっくり左へ流れ、名前は右へ流れる (止まった絵に見せない)
        float drift = Mathf.Max(0f, t - BrushAt - BrushTime);
        // 斬られた後、上の板は斬り線に沿って右上へ、下の板は左下へ少しずれて止まる
        float cut = Ease((t - SlashAt - SlashTime) / 0.14f);
        SetBrush(brush, bw, -drift * 0.1f + cut * 0.09f, cut * 0.03f);
        SetBrush(brushLow, bw, -drift * 0.1f - cut * 0.09f, -cut * 0.05f);
        SetBrush(brushShadow, Ease((t - BrushAt - 0.04f) / BrushTime), 0.13f - drift * 0.06f, -0.11f);

        AnimateWind(t);
        AnimateDrops(t);

        // 斬り線: 左下から右上へ走り、細くなって消える
        float s = Mathf.Clamp01((t - SlashAt) / SlashTime);
        float sf = Mathf.Clamp01((t - SlashAt - SlashTime) / SlashFade);
        slash.gameObject.SetActive(t >= SlashAt && sf < 1f);
        if (slash.gameObject.activeSelf)
        {
            float len = 11f * s;
            var tf = slash.transform;
            tf.localRotation = Quaternion.Euler(0f, 0f, 9f);
            var dir = new Vector2(Mathf.Cos(9f * Mathf.Deg2Rad), Mathf.Sin(9f * Mathf.Deg2Rad));
            var from = new Vector2(-5.5f, RowY - 0.86f);
            var mid = from + dir * (len * 0.5f);
            tf.localPosition = new Vector3(mid.x, mid.y, -0.3f);
            tf.localScale = new Vector3(len, 0.05f * (1f - sf), 1f);
        }

        // 名前: 斬り線の後に大きい所から押し込まれる。影の字はずらして重ね、版がずれた刷りものの風にする
        float n = (t - NameAt) / NamePop;
        bool nameOn = n >= 0f;
        nameText.gameObject.SetActive(nameOn);
        nameShadow.gameObject.SetActive(nameOn);
        if (nameOn)
        {
            float k = Mathf.Lerp(1.25f, 1f, Back(n));
            nameText.transform.localScale = nameShadow.transform.localScale = new Vector3(k, k, 1f);
            float nd = Mathf.Max(0f, t - NameAt - 0.4f) * 0.07f;
            nameText.transform.localPosition = new Vector3(NameX + nd, RowY, -0.5f);
            nameShadow.transform.localPosition = new Vector3(NameX + 0.09f + nd * 0.6f, RowY - 0.09f, -0.45f);
            // 字は 1 字ずつ、上から落ちて止まる
            var rich = NameRich(t - NameAt);
            if (rich != lastNameRich)
            {
                lastNameRich = rich;
                nameText.text = rich;
                nameShadow.text = rich;
            }
        }

        // 陣営の小さい字: 筆の上に左から差し込む
        float tm = Ease((t - 0.3f) / 0.2f);
        team.gameObject.SetActive(t >= 0.3f);
        team.transform.localPosition = new Vector3(NameX + 0.05f - (1f - tm) * 0.6f, RowY + 1.1f, -0.5f);
        team.alpha = tm;

        // 集中線: 自分の姿の後ろで弾け、その後はゆっくり回る。弾けた時に画面が少し揺れる
        float p = (t - StampAt) / StampPop;
        bool burstOn = p >= 0f;
        burst.gameObject.SetActive(burstOn);
        if (burstOn)
        {
            float k = p < 1f ? Mathf.Lerp(0.3f, 1.12f, p) : Mathf.Lerp(1.12f, 1f, Ease((p - 1f) * 0.5f));
            burst.transform.localPosition = new Vector3(burstAt.x, burstAt.y, burstZ);
            burst.transform.localScale = new Vector3(k, k, 1f);
            burst.transform.localRotation = Quaternion.Euler(0f, 0f, -(t - StampAt) * 8f);
            burst.color = new Color(teamColor.r, teamColor.g, teamColor.b, Mathf.Clamp01(p * 2f) * 0.9f);
        }

        // 揺れ: 集中線が弾けた瞬間だけ
        float sh = t - StampAt - StampPop;
        if (sh >= 0f && sh < ShakeTime)
        {
            float amp = 0.07f * (1f - sh / ShakeTime);
            rootTf.localPosition = new Vector3(Mathf.Sin(sh * 90f) * amp, Mathf.Cos(sh * 73f) * amp * 0.6f, rootTf.localPosition.z);
            shaken = true;
        }
        else if (shaken)
        {
            rootTf.localPosition = new Vector3(0f, 0f, rootTf.localPosition.z);
        }

        // 説明: 線を引いてから、下に出す
        float r = Ease((t - BlurbAt) / BlurbTime);
        rule.gameObject.SetActive(t >= BlurbAt);
        float rw = 5.2f * r;
        rule.transform.localPosition = new Vector3(NameX + rw * 0.5f, RowY - 1.3f, -0.4f);
        rule.transform.localScale = new Vector3(rw, 0.035f, 1f);
        blurb.gameObject.SetActive(t >= BlurbAt + 0.06f);
        blurb.alpha = Ease((t - BlurbAt - 0.06f) / BlurbTime);
        blurb.transform.localPosition = new Vector3(NameX, RowY - 1.45f - (1f - blurb.alpha) * 0.12f, -0.5f);
    }

    // 名前の字を 1 字ずつ出す (落ちる高さと濃さを字ごとに決める)
    static string NameRich(float t)
    {
        var sb = new System.Text.StringBuilder();
        for (int i = 0; i < plainName.Length; i++)
        {
            float c = Mathf.Clamp01((t - i * CharGap) / CharDrop);
            if (c >= 1f) { sb.Append(plainName[i]); continue; }
            // 小さい段に丸めて、毎フレーム字の形が変わらないようにする
            float q = Mathf.Round(c * 8f) / 8f;
            int a = (int)(q * 255f);
            float up = (1f - Back(q)) * 0.55f;
            sb.Append($"<voffset={up:0.00}em><alpha=#{a:X2}>{plainName[i]}</voffset><alpha=#FF>");
        }
        return sb.ToString();
    }

    // 風の筋: 細い白い線が、筆の後ろを左から右へ何本も抜けていく
    static void AnimateWind(float t)
    {
        for (int i = 0; i < WindCount; i++)
        {
            var w = winds[i];
            float start = 0.15f + i * 0.21f;
            float period = 1.1f + Hash(i * 5.1f) * 0.5f;
            float local = t - start;
            if (local < 0f) { w.gameObject.SetActive(false); continue; }
            float ph = (local % period) / period;
            float len = 0.9f + Hash(i * 2.7f) * 1.6f;
            float y = RowY + (Hash(i * 9.3f) - 0.5f) * 2.6f;
            float x = Mathf.Lerp(-6.5f, 6.5f, ph);
            w.gameObject.SetActive(true);
            w.transform.localPosition = new Vector3(x, y, 0.05f);
            w.transform.localScale = new Vector3(len, 0.022f, 1f);
            w.color = new Color(1f, 1f, 1f, 0.22f * Mathf.Sin(ph * Mathf.PI));
        }
    }

    // 墨のしぶき: 筆の払いの先と、判子の周りに飛ぶ。飛んだ後は止まって残る
    static void AnimateDrops(float t)
    {
        for (int i = 0; i < DropCount; i++)
        {
            var d = drops[i];
            bool fromBrush = i < BrushDrops;
            float at = fromBrush ? BrushAt + BrushTime * 0.8f + i * 0.015f : StampAt + StampPop;
            float local = t - at;
            if (local < 0f) { d.gameObject.SetActive(false); continue; }
            // 板の破片は斬り線の上から飛ぶ
            float ox = -3.5f + Hash(i * 1.9f) * 6.5f;
            Vector2 origin = fromBrush ? new Vector2(ox, RowY + CutY(ox)) : burstAt;
            float ang = fromBrush ? (Hash(i * 4.3f) - 0.5f) * 1.6f : Hash(i * 3.3f) * Mathf.PI * 2f;
            float dist = fromBrush ? 0.6f + Hash(i * 7.7f) * 1.1f : 0.9f + Hash(i * 6.1f) * 0.5f;
            var dir = new Vector2(Mathf.Cos(ang), Mathf.Sin(ang));
            var pos = origin + dir * dist * Ease(local / 0.16f);
            float size = 0.07f + Hash(i * 8.9f) * 0.12f;
            d.gameObject.SetActive(true);
            d.transform.localPosition = new Vector3(pos.x, pos.y, -0.25f);
            d.transform.localScale = new Vector3(size, size, 1f);
            d.color = fromBrush ? brush.color : teamColor;
        }
    }

    static void SetQuad(SpriteRenderer sr, float x, float y, float w, float h)
    {
        sr.gameObject.SetActive(h > 0.001f);
        sr.transform.localPosition = new Vector3(x, y, sr.transform.localPosition.z);
        sr.transform.localScale = new Vector3(w, h, 1f);
    }

    static void SetBrush(SpriteRenderer sr, float grow, float dx, float dy)
    {
        sr.gameObject.SetActive(grow > 0.001f);
        // 板は左の端が原点。左の外から滑り込む
        sr.transform.localPosition = new Vector3(PanelLeft - (1f - grow) * BrushW + dx, RowY + dy, sr.transform.localPosition.z);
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

        bandTop = Quad("BandTop", SquareSprite, Color.black, layer, 0f);
        bandBottom = Quad("BandBottom", SquareSprite, Color.black, layer, 0f);
        brushShadow = Quad("PanelShadow", PanelSprite(0), Color.black, layer, -0.1f);
        brushLow = Quad("PanelLow", PanelSprite(-1), Color.white, layer, -0.2f);
        brush = Quad("PanelTop", PanelSprite(1), Color.white, layer, -0.21f);
        slash = Quad("Slash", SquareSprite, Color.white, layer, -0.3f);
        rule = Quad("Rule", SquareSprite, Color.white, layer, -0.4f);
        burst = Quad("Burst", BurstSprite, Color.white, layer, 0.2f);

        nameShadow = Text("NameShadow", fontSrc, layer, TextAlignmentOptions.Left, 9f);
        nameShadow.transform.localPosition = new Vector3(NameX + 0.09f, RowY - 0.09f, -0.45f);
        nameText = Text("Name", fontSrc, layer, TextAlignmentOptions.Left, 9f);
        nameText.transform.localPosition = new Vector3(NameX, RowY, -0.5f);
        nameText.color = Color.white;
        nameText.fontStyle = FontStyles.Bold;
        nameShadow.fontStyle = FontStyles.Bold;
        nameText.outlineWidth = 0.18f;
        nameText.outlineColor = new Color32(0x10, 0x10, 0x10, 0xff);

        team = Text("Team", fontSrc, layer, TextAlignmentOptions.Left, 2.6f);
        team.fontStyle = FontStyles.Bold;


        blurb = Text("Blurb", fontSrc, layer, TextAlignmentOptions.TopLeft, 2.4f);
        blurb.color = new Color(0.93f, 0.93f, 0.93f, 1f);
        blurb.rectTransform.pivot = new Vector2(0f, 1f);
        blurb.rectTransform.sizeDelta = new Vector2(7.6f, 2f);
        blurb.enableWordWrapping = true;

        for (int i = 0; i < DropCount; i++) drops[i] = Quad("Drop" + i, DropSprite, Color.white, layer, -0.25f);
        for (int i = 0; i < WindCount; i++) winds[i] = Quad("Wind" + i, SquareSprite, Color.white, layer, 0.05f);

        Animate(0f);
    }

    static SpriteRenderer Quad(string name, Sprite sprite, Color color, int layer, float z)
    {
        var go = new GameObject(name) { layer = layer };
        go.transform.SetParent(rootTf, false);
        go.transform.localPosition = new Vector3(0f, 0f, z);
        var sr = go.AddComponent<SpriteRenderer>();
        sr.sprite = sprite;
        sr.color = color;
        go.SetActive(false);
        return sr;
    }

    static TextMeshPro Text(string name, TextMeshPro src, int layer, TextAlignmentOptions align, float size)
    {
        var go = new GameObject(name) { layer = layer };
        go.transform.SetParent(rootTf, false);
        var tmp = go.AddComponent<TextMeshPro>();
        tmp.font = src.font;
        tmp.fontSharedMaterial = src.fontSharedMaterial;
        tmp.fontSize = size;
        tmp.alignment = align;
        tmp.enableWordWrapping = false;
        tmp.richText = true;
        tmp.rectTransform.pivot = align == TextAlignmentOptions.Center ? new Vector2(0.5f, 0.5f) : new Vector2(0f, 0.5f);
        tmp.rectTransform.sizeDelta = new Vector2(10f, 1.5f);
        tmp.text = "";
        go.SetActive(false);
        return tmp;
    }

    // ---- 手で決めた形の絵 ----

    static Sprite square, burstSprite, dropSprite;

    // しぶきの 1 滴: 丸の縁がでこぼこした墨の点
    static Sprite DropSprite => dropSprite ??= Make(48, 48, new Vector2(0.5f, 0.5f), 48f, (u, v) =>
    {
        float x = u * 2f - 1f;
        float r = Mathf.Sqrt(x * x + v * v);
        float a = Mathf.Atan2(v, x);
        float edge = 0.78f + 0.14f * (Noise(a * 2.2f + 10f, 5f) - 0.5f) * 2f;
        return Mathf.Clamp01((edge - r) * 20f);
    });

    static Sprite SquareSprite => square ??= Make(4, 4, new Vector2(0.5f, 0.5f), 4f, (x, y) => 1f);

    // 決まった種から作るでこぼこ (毎回同じ形になる)
    static float Hash(float n) => Mathf.Abs(Mathf.Sin(n * 127.1f + 311.7f) * 43758.5453f) % 1f;
    static float Noise(float x, float seed)
    {
        float i = Mathf.Floor(x), f = x - i;
        float u = f * f * (3f - 2f * f);
        return Mathf.Lerp(Hash(i + seed * 17.3f), Hash(i + 1f + seed * 17.3f), u);
    }

    // 切り紙の板: 右の端が斜めに切れた平たい板。上と下の縁の内側に細い線を刷る。
    // part 1 = 斬り線より上・-1 = 下・0 = 全部 (影)
    const float PanelH = 1.5f, PanelLeft = -5.3f;
    static readonly Sprite[] panels = new Sprite[3];
    // 斬り線の高さ (名前の行からの差)。斬り線は (-5.5, -0.86) から 9 度で上がる
    static float CutY(float x) => -0.86f + (x + 5.5f) * Mathf.Tan(9f * Mathf.Deg2Rad);
    static Sprite PanelSprite(int part) => panels[part + 1] ??= Make(1024, 180, new Vector2(0f, 0.5f), 1024f / BrushW, (u, v) =>
    {
        float x = PanelLeft + u * BrushW, y = v * PanelH * 0.5f;
        float px = BrushW / 1024f;
        // 右の端は斜めに切る (上が長い)
        float right = PanelLeft + BrushW - 0.55f + (v + 1f) * 0.25f;
        float a = Mathf.Clamp01((right - x) / px) * Mathf.Clamp01((PanelH * 0.5f - Mathf.Abs(y)) / px);
        if (a <= 0f) return 0f;
        if (part != 0)
        {
            float d = (y - CutY(x)) / px;
            a *= part > 0 ? Mathf.Clamp01(d) : Mathf.Clamp01(-d);
        }
        // 縁の内側の細い線 (少し薄く抜く)
        float edge = PanelH * 0.5f - Mathf.Abs(y);
        if (edge > 0.07f && edge < 0.1f) a *= 0.45f;
        return a;
    });

    // 集中線: 真ん中を空けた、先の尖った線を放射状に並べる。線ごとに長さと太さを変える (手で引いたように不揃いにする)
    const int Rays = 22;
    static Sprite BurstSprite => burstSprite ??= Make(256, 256, new Vector2(0.5f, 0.5f), 256f / 3.4f, (u, v) =>
    {
        float x = u * 2f - 1f;
        float r = Mathf.Sqrt(x * x + v * v);
        if (r < 0.34f) return 0f;
        float ang = (Mathf.Atan2(v, x) / (Mathf.PI * 2f) + 1f) % 1f * Rays;
        int ray = Mathf.FloorToInt(ang);
        float within = ang - ray - 0.5f;
        float len = 0.62f + 0.36f * Hash(ray * 3.1f);
        float width = (0.1f + 0.16f * Hash(ray * 7.9f)) * (1f - (r - 0.34f) / (len - 0.34f));
        if (r > len || width <= 0f) return 0f;
        return Mathf.Clamp01((width - Mathf.Abs(within)) * 30f);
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
