using System;
using System.Collections.Generic;
using HarmonyLib;
using TMPro;
using UnityEngine;
using static TownOfHostL.Translator;
using Object = UnityEngine.Object;

namespace TownOfHostL.Modules;

/// <summary>
/// 二つ名の画面 (交換の画面) と演出 (引いた時・交換が成立した時) の見た目。
/// イントロ (<see cref="IntroFx"/>) の TOH-L 式と同じ「2 色刷りのポスター」にそろえる:
/// 黒い地に、縁のがたついた版 (朱・青・紙の色) を少し傾けて刷り、字は版の上に紙の色か墨で刷る。
/// 2 版目はわざと少しずらして重ね、網点の丸と位置合わせの印 (トンボ) を添える。
/// 光・ぼかし・半透明の角丸の板・絵文字の見出しは使わない。
/// </summary>
public static partial class TitleSystem
{
    internal static class Print
    {
        // ---- インク ----
        public static readonly Color Paper = new Color32(0xf3, 0xec, 0xdc, 0xff);
        public static readonly Color Sumi = new Color32(0x1a, 0x18, 0x16, 0xff);
        public static readonly Color Shu = new Color32(0xd2, 0x26, 0x2a, 0xff);
        public static readonly Color Ai = new Color32(0x2b, 0x59, 0xc3, 0xff);
        public static readonly Color Ki = new Color32(0xe8, 0xb4, 0x2a, 0xff);
        public static readonly Color Dim = new Color32(0x8c, 0x86, 0x7a, 0xff);

        public static Color WithA(Color c, float a) => new(c.r, c.g, c.b, a);
        public static float Luma(Color c) => 0.299f * c.r + 0.587f * c.g + 0.114f * c.b;

        /// <summary>二つ名の色をインクに寄せる (蛍光のような強すぎる色は彩度と明るさを落とす・暗すぎる色は朱に)</summary>
        public static Color InkOf(string hex, Color fallback)
        {
            if (!TownOfHostL.Platform.HtmlColor.TryParse(hex?.StartsWith("#") == true ? hex : "#" + hex, out var c)) return fallback;
            Color.RGBToHSV(c, out var h, out var s, out var v);
            if (v < 0.25f || s < 0.12f) return fallback;   // 黒・灰・白の二つ名は版の色にならない
            var o = Color.HSVToRGB(h, Mathf.Min(s, 0.78f), Mathf.Clamp(v, 0.45f, 0.86f));
            o.a = 1f;
            return o;
        }

        /// <summary>版の上の字の色 (明るい版には墨・暗い版には紙)</summary>
        public static Color TextOn(Color block) => Luma(block) > 0.55f ? Sumi : Paper;

        // ---- 部品 ----
        public static int Layer => HudManager.Instance ? HudManager.Instance.gameObject.layer : 5;

        public static TextMeshPro FontSrc
        {
            get
            {
                var hud = HudManager.Instance;
                return hud && hud.TaskPanel ? hud.TaskPanel.taskText : null;
            }
        }

        public static GameObject Node(string name, Transform parent)
        {
            var go = new GameObject(name) { layer = parent ? parent.gameObject.layer : Layer };
            go.transform.SetParent(parent, false);
            return go;
        }

        /// <summary>縁のがたついた版 (どの大きさにも伸ばせる)</summary>
        public static SpriteRenderer Block(Transform parent, Vector2 center, Vector2 size, Color color, int order, float tilt = 0f, float z = 0f, string name = "Block")
        {
            var sr = Node(name, parent).AddComponent<SpriteRenderer>();
            sr.sprite = RoughSprite;
            sr.drawMode = SpriteDrawMode.Sliced;
            sr.size = size;
            sr.color = color;
            sr.sortingOrder = order;
            sr.transform.localPosition = new Vector3(center.x, center.y, z);
            sr.transform.localRotation = Quaternion.Euler(0f, 0f, tilt);
            return sr;
        }

        /// <summary>縁のまっすぐな四角 (幕・細い罫)</summary>
        public static SpriteRenderer Rect(Transform parent, Vector2 center, Vector2 size, Color color, int order, float z = 0f, string name = "Rect")
        {
            var sr = Node(name, parent).AddComponent<SpriteRenderer>();
            sr.sprite = SquareSprite;
            sr.color = color;
            sr.sortingOrder = order;
            sr.transform.localPosition = new Vector3(center.x, center.y, z);
            sr.transform.localScale = new Vector3(size.x, size.y, 1f);
            return sr;
        }

        public static SpriteRenderer Dots(Transform parent, Vector2 center, float size, Color color, int order, float z = 0f)
        {
            var sr = Node("Dots", parent).AddComponent<SpriteRenderer>();
            sr.sprite = DotsSprite;
            sr.color = color;
            sr.sortingOrder = order;
            sr.transform.localPosition = new Vector3(center.x, center.y, z);
            sr.transform.localScale = Vector3.one * (size / DotsSize);
            return sr;
        }

        public static SpriteRenderer Mark(Transform parent, Vector2 center, Color color, int order, float z = 0f)
        {
            var sr = Node("Mark", parent).AddComponent<SpriteRenderer>();
            sr.sprite = MarkSprite;
            sr.color = color;
            sr.sortingOrder = order;
            sr.transform.localPosition = new Vector3(center.x, center.y, z);
            return sr;
        }

        /// <summary>刷った字 (縁と影の無い字)。pivot は左寄せなら左・中寄せなら真ん中</summary>
        public static TextMeshPro Text(Transform parent, string text, Vector2 pos, float size, Color color, int order,
            TextAlignmentOptions align = TextAlignmentOptions.Left, float width = 6f, float height = 0.6f, bool bold = false, float tilt = 0f, float z = 0f)
        {
            var go = Node("Text", parent);
            var tmp = go.AddComponent<TextMeshPro>();
            var src = FontSrc;
            if (src)
            {
                tmp.font = src.font;
                tmp.fontSharedMaterial = PlainFont(src.fontSharedMaterial, bold ? 0.05f : 0.02f);
            }
            tmp.fontSize = size;
            tmp.alignment = align;
            tmp.enableWordWrapping = false;
            tmp.overflowMode = TextOverflowModes.Ellipsis;
            tmp.richText = true;
            if (bold) tmp.fontStyle = FontStyles.Bold;
            var pivotX = align is TextAlignmentOptions.Center or TextAlignmentOptions.Midline or TextAlignmentOptions.Top or TextAlignmentOptions.Bottom ? 0.5f
                : align is TextAlignmentOptions.Right or TextAlignmentOptions.MidlineRight ? 1f : 0f;
            tmp.rectTransform.pivot = new Vector2(pivotX, 0.5f);
            tmp.rectTransform.sizeDelta = new Vector2(width, height);
            tmp.color = color;
            tmp.text = text ?? "";
            go.transform.localPosition = new Vector3(pos.x, pos.y, z - 0.01f);
            go.transform.localRotation = Quaternion.Euler(0f, 0f, tilt);
            var r = go.GetComponent<Renderer>();
            if (r) r.sortingOrder = order;
            return tmp;
        }

        /// <summary>字の幅に合わせて縮める (1 行に入れる)</summary>
        public static void Fit(TextMeshPro tmp, float min, float max)
        {
            tmp.enableAutoSizing = true;
            tmp.fontSizeMin = min;
            tmp.fontSizeMax = max;
        }

        // 本編の字の材質は黒い縁と影が付く。縁と影を外し、刷った字のように少しだけ太らせた材質を作る
        static readonly Dictionary<(IntPtr, float), Material> plainFonts = new();
        public static Material PlainFont(Material src, float dilate)
        {
            if (!src) return src;
            if (plainFonts.TryGetValue((src.Pointer, dilate), out var m) && m) return m;
            m = new Material(src) { name = src.name + " (TohlTitlePrint)" };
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

        /// <summary>二つ名の名前を、色を外して字だけに (版の上に刷る時)</summary>
        public static string Plain(Title t) => (t?.Name ?? "?").RemoveHtmlTags();

        /// <summary>二つ名の色の小さな四角 (版の上の名前の頭に付ける)</summary>
        public static string Swatch(Title t)
        {
            var color = (t?.Color ?? "#ffffff").Trim();
            if (!color.StartsWith("#")) color = "#" + color;
            if (color.Length != 7 || !Uri.IsHexDigit(color[1])) color = "#ffffff";
            return $"<color={color}>■</color>";
        }

        // ---- 動き ----
        public static float Ease(float t) => 1f - Mathf.Pow(1f - Mathf.Clamp01(t), 3f);
        public static float Back(float t)
        {
            t = Mathf.Clamp01(t);
            const float s = 1.8f;
            t -= 1f;
            return 1f + t * t * ((s + 1f) * t + s);
        }

        // ---- 手で描いた絵 (どれも白で描き、色は刷る時に付ける) ----
        static Sprite square, rough, dotsSprite, markSprite;
        public static Sprite SquareSprite => square ??= Make(4, 4, new Vector2(0.5f, 0.5f), 4f, (x, y) => 1f);

        static float Hash(float n) => Mathf.Abs(Mathf.Sin(n * 127.1f + 311.7f) * 43758.5453f) % 1f;
        static float Hash2(float x, float y) => Hash(x * 12.9898f + y * 78.233f);
        static float Noise(float x, float seed)
        {
            float i = Mathf.Floor(x), f = x - i;
            float u = f * f * (3f - 2f * f);
            return Mathf.Lerp(Hash(i + seed * 17.3f), Hash(i + 1f + seed * 17.3f), u);
        }

        // 版: 縁は版の欠けで少しがたつき、ローラーのむらの筋と、インクの乗らなかった点が残る。
        // 9 つに切って伸ばす (角と縁のがたつきはそのまま・中は伸びる)
        const int RoughPx = 192, RoughBorder = 48;
        const float RoughUnit = 1.2f;   // 192px を 1.2 の大きさに (縁の 48px = 0.3)
        static Sprite RoughSprite
        {
            get
            {
                if (rough) return rough;
                var tex = MakeTex(RoughPx, RoughPx, (u, v) =>
                {
                    float x = u * RoughPx, y = (v + 1f) * 0.5f * RoughPx;
                    float top = RoughPx - 5f - 6f * Noise(x / 9f, 1f) - 2.5f * Noise(x / 3f, 2f);
                    float bottom = 5f + 6f * Noise(x / 8f, 3f) + 2.5f * Noise(x / 2.7f, 4f);
                    float left = 5f + 5f * Noise(y / 9f, 5f) + 2f * Noise(y / 3f, 6f);
                    float right = RoughPx - 5f - 6f * Noise(y / 8f, 7f) - 2f * Noise(y / 2.5f, 8f);
                    float a = Mathf.Clamp01(top - y) * Mathf.Clamp01(y - bottom) * Mathf.Clamp01(x - left) * Mathf.Clamp01(right - x);
                    if (a <= 0f) return 0f;
                    a *= 0.94f + 0.06f * Noise(y / 4f + Noise(x / 30f, 8f) * 2f, 9f);
                    float edge = Mathf.Min(Mathf.Min(top - y, y - bottom), Mathf.Min(x - left, right - x));
                    float chance = 0.996f - 0.05f * Mathf.Clamp01(1f - edge / 16f);
                    if (Hash2(Mathf.Floor(x / 2f), Mathf.Floor(y / 2f)) > chance) a *= 0.2f;
                    return a;
                });
                rough = Sprite.Create(tex, new UnityEngine.Rect(0, 0, RoughPx, RoughPx), new Vector2(0.5f, 0.5f), RoughPx / RoughUnit, 0,
                    SpriteMeshType.FullRect, new Vector4(RoughBorder, RoughBorder, RoughBorder, RoughBorder));
                rough.hideFlags |= HideFlags.HideAndDontSave;
                return rough;
            }
        }

        // 網点の丸: 格子に並べた点を、真ん中ほど大きく、外ほど小さくする
        public const float DotsSize = 3.4f;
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
        const float MarkSize = 0.42f;
        static Sprite MarkSprite => markSprite ??= Make(96, 96, new Vector2(0.5f, 0.5f), 96f / MarkSize, (u, v) =>
        {
            float x = u * 2f - 1f, y = v;
            float r = Mathf.Sqrt(x * x + y * y);
            const float w = 0.045f, k = 60f;
            float ring = Mathf.Clamp01((w - Mathf.Abs(r - 0.55f)) * k);
            float cross = Mathf.Max(Mathf.Clamp01((w - Mathf.Abs(x)) * k), Mathf.Clamp01((w - Mathf.Abs(y)) * k)) * (r < 0.98f ? 1f : 0f);
            return Mathf.Max(ring, cross);
        });

        static Texture2D MakeTex(int w, int h, Func<float, float, float> alpha)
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
            return tex;
        }

        static Sprite Make(int w, int h, Vector2 pivot, float ppu, Func<float, float, float> alpha)
        {
            var tex = MakeTex(w, h, alpha);
            var sp = Sprite.Create(tex, new UnityEngine.Rect(0, 0, w, h), pivot, ppu);
            sp.hideFlags |= HideFlags.HideAndDontSave;
            return sp;
        }
    }

    // =====================================================================
    //  演出 (TOHL を入れた人の画面だけ・ロビー)
    //  引いた時: 二つ名の色の版がローラーで刷られ、名前が少しずれた 2 版目と重なって刷られる。
    //    珍しいほど版が増える (1 枚 → 網点の丸 → 青の版を斜めに重ねて「激レア」の判)。かぶりは ×2 の判を押す
    //  交換が成立した時: 自分の版 (青) と相手の版 (朱) が左右から寄って入れ替わり、「交換成立」の判が押される
    //  画面のどこかを押すと早めに閉じる
    // =====================================================================
    internal static class Fx
    {
        static GameObject root;
        static Transform tf;
        static float startedAt, length;
        static Action<float> animate;
        static readonly List<int> slots = new();

        public static bool Playing => root;

        static Transform Begin(float seconds, string name)
        {
            Stop();
            var hud = HudManager.Instance;
            if (!hud) return null;
            root = Print.Node(name, hud.transform);
            tf = root.transform;
            tf.localPosition = new Vector3(0f, 0f, -70f);
            root.AddComponent<UnityEngine.Rendering.SortingGroup>().sortingOrder = 620;
            startedAt = Time.unscaledTime;
            length = seconds;
            // 黒い地 (押すと閉じる)
            Print.Rect(tf, Vector2.zero, new Vector2(30f, 20f), Print.WithA(Color.black, 0.9f), 0, 0f, "Back");
            var ctx = new SettingsUI.BuildCtx(slots, root.layer);
            new SettingsUI.HitArea(new Vector2(30f, 20f), () => Stop()).Build(tf, ctx, 30f, out _).transform.localPosition = new Vector3(0f, 0f, -1f);
            return tf;
        }

        public static void Stop()
        {
            if (slots.Count > 0) SettingsUI.UiActions.Release(slots);
            if (root) Object.Destroy(root);
            root = null;
            animate = null;
        }

        internal static void Update()
        {
            if (!root) { if (animate != null) animate = null; return; }
            float t = Time.unscaledTime - startedAt;
            if (t > length || Input.GetKeyDown(KeyCode.Escape)) { Stop(); return; }
            animate?.Invoke(t);
        }

        /// <summary>珍しさ: 0 = ふつう (5% 以上・割合不明)・1 = レア (1〜5%)・2 = 激レア (1% 未満)</summary>
        static int TierOf(double chance) => chance <= 0 ? 0 : chance < 1 ? 2 : chance < 5 ? 1 : 0;

        /// <summary>tierOf: 珍しさを直に決める (-1 は割合から)・note: 下の行の割合のかわりの文 (アドベントのマスなど)</summary>
        public static void PlayDraw(Title got, int tierOf = -1, string note = null)
        {
            if (got == null || !GameStates.IsLobby) return;
            int tier = tierOf >= 0 ? Math.Clamp(tierOf, 0, 2) : TierOf(got.Chance);
            var p = Begin(tier switch { 2 => 3.4f, 1 => 2.6f, _ => 2.0f }, "TohlTitleDrawFx");
            if (p == null) return;
            var sheet = Print.Node("Sheet", p).transform;
            sheet.localRotation = Quaternion.Euler(0f, 0f, -2f);

            var ink = Print.InkOf(got.Color, Print.Shu);
            var onInk = Print.TextOn(ink);
            var ghostInk = Mathf.Abs(ink.b - Print.Ai.b) + Mathf.Abs(ink.r - Print.Ai.r) > 0.4f ? Print.Ai : Print.Ki;
            const float W = 8.4f, H = 2.6f;

            // 激レアだけ: 青 (か黄) の版を斜めに重ねて刷る
            SpriteRenderer second = tier == 2 ? Print.Block(p, new Vector2(0.4f, -0.2f), new Vector2(W + 0.8f, H + 1.0f), ghostInk, 2, 8f, 0f, "Second") : null;
            // 網点の丸 (レアから)
            SpriteRenderer dots = tier >= 1 ? Print.Dots(p, new Vector2(3.6f, 0.4f), 4.6f, Print.WithA(ink, 0f), 1) : null;
            var block = Print.Block(sheet, new Vector2(0f, 0.15f), new Vector2(W, H), ink, 4, 0f, 0f, "Plate");
            var mark = Print.Mark(sheet, new Vector2(W / 2f - 0.1f, H / 2f + 0.1f), Print.WithA(onInk, 0f), 9);
            // 名前 (本刷りとずれた 2 版目)
            var nameText = Print.Text(sheet, Print.Plain(got), new Vector2(-W / 2f + 0.55f, 0.35f), 9f, onInk, 8, TextAlignmentOptions.Left, W - 1.1f, 1.6f, true);
            Print.Fit(nameText, 3f, 9f);
            var ghost = Print.Text(sheet, Print.Plain(got), new Vector2(-W / 2f + 0.55f, 0.35f), 9f, ghostInk, 7, TextAlignmentOptions.Left, W - 1.1f, 1.6f, true);
            Print.Fit(ghost, 3f, 9f);
            // 下の行: 何を引いたか・割合
            string tierWord = GetString(tier switch { 2 => "Title.FxEpic", 1 => "Title.FxRare", _ => "Title.FxDrew" });
            var info = note != null ? note : got.Chance > 0 ? string.Format(GetString("Title.FxChance"), got.Chance.ToString("0.##")) : "";
            var sub = Print.Text(sheet, $"{tierWord}　<size=80%>{info}</size>", new Vector2(-W / 2f + 0.6f, -0.85f), 3.2f, onInk, 8, TextAlignmentOptions.Left, W - 1.2f, 0.6f, true);
            // かぶり: ×2 の判
            TextMeshPro dup = null;
            SpriteRenderer dupBlock = null;
            if (got.Count > 1)
            {
                dupBlock = Print.Block(p, new Vector2(3.55f, -1.55f), new Vector2(2.0f, 0.9f), Print.Paper, 10, 6f, -0.2f, "DupBlock");
                dup = Print.Text(dupBlock.transform, "×" + ShortCount(got.Count), Vector2.zero, 5f, Print.Sumi, 11, TextAlignmentOptions.Center, 1.9f, 0.9f, true);
                dup.transform.localPosition = new Vector3(0f, 0f, -0.05f);
            }
            var hint = Print.Text(p, GetString("Title.FxClose"), new Vector2(0f, -2.7f), 1.8f, Print.Dim, 12, TextAlignmentOptions.Center, 8f, 0.4f);

            animate = t =>
            {
                // 1 版目: 左からローラーで刷られる
                float pr = Print.Ease(t / 0.25f);
                block.transform.localScale = new Vector3(Mathf.Max(0.001f, pr), 1f, 1f);
                block.transform.localPosition = new Vector3(-W / 2f * (1f - pr), 0.15f, 0f);
                if (second)
                {
                    float s = Print.Ease((t - 0.05f) / 0.3f);
                    second.color = Print.WithA(ghostInk, s);
                    second.transform.localPosition = new Vector3(0.4f + (1f - s) * 1.5f, -0.2f, 0f);
                }
                if (dots)
                {
                    float d = (t - 0.15f) / 0.35f;
                    float k = Mathf.Lerp(0.6f, 1f, Print.Back(d));
                    dots.transform.localScale = Vector3.one * (4.6f / Print.DotsSize) * k;
                    dots.transform.localRotation = Quaternion.Euler(0f, 0f, 10f - t * (tier == 2 ? 14f : 4f));
                    dots.color = Print.WithA(ink, Mathf.Clamp01(d * 2.5f));
                }
                // 2 版目: ずれた所に出て、刷り直したように寄っていく (少しずれを残す)
                float g = t - 0.2f;
                ghost.gameObject.SetActive(g >= 0f);
                var off = Vector2.Lerp(new Vector2(0.35f, -0.25f), new Vector2(0.08f, -0.06f), Print.Ease(g / 0.5f));
                ghost.transform.localPosition = new Vector3(-W / 2f + 0.55f + off.x, 0.35f + off.y, -0.4f);
                // 本刷り: 少し大きい所から押し付けられる
                float n = (t - 0.3f) / 0.12f;
                nameText.gameObject.SetActive(n >= 0f);
                float nk = Mathf.Lerp(1.12f, 1f, Print.Back(n));
                nameText.transform.localScale = ghost.transform.localScale = new Vector3(nk, nk, 1f);
                nameText.transform.localPosition = new Vector3(-W / 2f + 0.55f, 0.35f, -0.5f);
                float b = Print.Ease((t - 0.45f) / 0.25f);
                sub.alpha = b;
                mark.color = Print.WithA(onInk, Print.Ease((t - 0.55f) / 0.2f) * 0.75f);
                mark.transform.localRotation = Quaternion.Euler(0f, 0f, (1f - Print.Ease((t - 0.55f) / 0.2f)) * 40f);
                if (dupBlock)
                {
                    float st = (t - 0.7f) / 0.15f;
                    dupBlock.gameObject.SetActive(st >= 0f);
                    float sk = Mathf.Lerp(1.6f, 1f, Print.Back(st));
                    dupBlock.transform.localScale = new Vector3(sk, sk, 1f);
                }
                hint.alpha = Print.Ease((t - 0.8f) / 0.3f) * 0.8f;
            };
            animate(0f);
        }

        public static void PlayTrade(Title gave, Title got, string partnerName)
        {
            if (gave == null || got == null || !GameStates.IsLobby) return;
            var p = Begin(2.8f, "TohlTitleTradeFx");
            if (p == null) return;
            const float W = 4.4f, H = 1.5f;
            // 渡した物 (青の版) は右へ抜け、もらった物 (朱の版) が左から入って真ん中に残る
            var give = Slip(p, gave, Print.Ai, W, H, 3);
            var take = Slip(p, got, Print.Shu, W, H, 5);
            var dots = Print.Dots(p, new Vector2(0f, 0.1f), 5.2f, Print.WithA(Print.Shu, 0f), 1);
            var stampBlock = Print.Block(p, new Vector2(2.2f, -1.6f), new Vector2(3.0f, 0.95f), Print.Paper, 9, -7f, -0.3f, "Stamp");
            var stamp = Print.Text(stampBlock.transform, GetString("Title.FxTraded"), Vector2.zero, 4.2f, Print.Shu, 10, TextAlignmentOptions.Center, 2.9f, 0.9f, true);
            stamp.transform.localPosition = new Vector3(0f, 0f, -0.05f);
            Print.Fit(stamp, 2f, 4.2f);
            var who = Print.Text(p, partnerName != null ? string.Format(GetString("Title.FxTradedWith"), partnerName) : "", new Vector2(0f, 1.75f), 2.4f, Print.Paper, 9, TextAlignmentOptions.Center, 9f, 0.5f);
            var hint = Print.Text(p, GetString("Title.FxClose"), new Vector2(0f, -2.7f), 1.8f, Print.Dim, 12, TextAlignmentOptions.Center, 8f, 0.4f);

            animate = t =>
            {
                // 寄る (0〜0.35)・すれ違う (0.35〜0.9)・判 (1.0〜)
                float come = Print.Ease(t / 0.35f);
                float swap = Print.Ease((t - 0.4f) / 0.5f);
                float gx = Mathf.Lerp(-7f, -2.3f, come) + swap * 11.5f;
                float tx = Mathf.Lerp(7f, 2.3f, come) - swap * 2.3f;
                give.transform.localPosition = new Vector3(gx, 0.2f + Mathf.Sin(swap * Mathf.PI) * 0.6f, 0f);
                give.transform.localRotation = Quaternion.Euler(0f, 0f, -3f + swap * 9f);
                take.transform.localPosition = new Vector3(tx, 0.2f - Mathf.Sin(swap * Mathf.PI) * 0.6f, -0.2f);
                take.transform.localRotation = Quaternion.Euler(0f, 0f, 2.5f - swap * 4f);
                float d = (t - 0.8f) / 0.4f;
                dots.color = Print.WithA(Print.Shu, Mathf.Clamp01(d * 2f));
                dots.transform.localScale = Vector3.one * (5.2f / Print.DotsSize) * Mathf.Lerp(0.6f, 1f, Print.Back(d));
                dots.transform.localRotation = Quaternion.Euler(0f, 0f, 12f - t * 5f);
                float st = (t - 1.0f) / 0.15f;
                stampBlock.gameObject.SetActive(st >= 0f);
                float sk = Mathf.Lerp(1.7f, 1f, Print.Back(st));
                stampBlock.transform.localScale = new Vector3(sk, sk, 1f);
                who.alpha = Print.Ease((t - 0.2f) / 0.3f);
                hint.alpha = Print.Ease((t - 1.2f) / 0.3f) * 0.8f;
            };
            animate(0f);
        }

        /// <summary>二つ名 1 つを刷った紙片 (版・名前・数)</summary>
        static Transform Slip(Transform parent, Title t, Color ink, float w, float h, int order)
        {
            var go = Print.Node("Slip", parent).transform;
            Print.Block(go, Vector2.zero, new Vector2(w, h), ink, order);
            var c = Print.TextOn(ink);
            var name = Print.Text(go, Print.Swatch(t) + " " + Print.Plain(t), new Vector2(-w / 2f + 0.3f, 0.12f), 4.4f, c, order + 1, TextAlignmentOptions.Left, w - 0.6f, 0.9f, true);
            Print.Fit(name, 2f, 4.4f);
            Print.Text(go, t.Count > 1 ? "×" + ShortCount(t.Count) : "×1", new Vector2(w / 2f - 0.3f, -0.45f), 2.6f, c, order + 1, TextAlignmentOptions.Right, 2f, 0.5f, true);
            return go;
        }
    }
}
