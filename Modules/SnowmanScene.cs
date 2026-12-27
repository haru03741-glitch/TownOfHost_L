using System;
using System.Collections.Generic;
using UnityEngine;
using Object = UnityEngine.Object;

namespace TownOfHostL.Modules;

/// <summary>
/// タイトルの板の下の方で、クルーが雪玉を転がして雪だるまを作る小さなお芝居。冬 (WinterEffects) の間だけ出て、くり返す。
/// 絵は起動して最初に出す時に 1 回だけ描く。見た目だけで、他の人には何も送らない
/// </summary>
internal static class SnowmanScene
{
    // 1 回のお芝居の長さと、場所 (板の真ん中の下からの、本編の座標)
    const float Loop = 34f, GroundY = -2.22f, CrewScale = 0.34f, CrewFeet = 0.27f;
    const float BaseR = 0.33f, HeadR = 0.23f;
    const float HeadY = BaseR * 1.72f + HeadR * 0.78f;

    sealed class Actor
    {
        public PoolablePlayer P;
        public Transform Tf;
        public float X, Y, Rot, Size = 1f, Stretch = 1f;
        public bool Left;
    }

    static GameObject root;
    static Transform baseBall, baseMarks, headBall, headMarks, face, nose, topper, scarf, armL, armR, held;
    static readonly Transform[] puffs = new Transform[10];
    static readonly Vector4[] puffMove = new Vector4[10]; // 場所 x・y と速さ x・y
    static readonly float[] puffAt = new float[10];
    static readonly Actor[] actors = new Actor[3];
    static float at, lastAt;
    static int nextPuff;
    static readonly System.Random rnd = new();

    /// <summary>12/26〜1/7 はお正月 (雪だるまの頭にみかんを乗せる)</summary>
    static bool NewYear => WinterEffects.IsNewYear;

    public static void Tick(MainMenuManager menu, Transform home, float z, int order, float dt)
    {
        if (!home || !home.gameObject.activeInHierarchy) { if (root && root.activeSelf) root.SetActive(false); return; }
        if (!root && !Build(menu, z, order)) return;
        if (!root.activeSelf) root.SetActive(true);
        root.transform.position = new Vector3(home.parent.position.x, GroundY, z);
        lastAt = at;
        at += dt;
        if (at >= Loop)
        {
            at = 0f; lastAt = -1f;
            foreach (var a in actors) Dress(a);
        }
        Play(at);
        MovePuffs(dt);
    }

    public static void Clear()
    {
        if (root) Object.Destroy(root);
        root = null;
        for (int i = 0; i < actors.Length; i++) actors[i] = null;
    }

    // ===== お芝居 =====

    static float Seg(float t, float a, float b) => Mathf.Clamp01((t - a) / (b - a));
    static float Smooth(float p) => p * p * (3f - 2f * p);
    static float Pop(float p) => p <= 0f ? 0f : p >= 1f ? 1f : 1f + 1.9f * Mathf.Pow(p - 1f, 3f) + 0.9f * Mathf.Pow(p - 1f, 2f); // 少し行き過ぎて戻る
    static bool Passed(float t) => lastAt < t && at >= t;

    // 歩く・押す: ぴょこぴょこ
    static void Walk(Actor a, float x, float speed, float lean = 0f)
    {
        float s = Mathf.Abs(Mathf.Sin(at * speed));
        a.Left = x < a.X - 0.0001f || (Mathf.Abs(x - a.X) < 0.0001f && a.Left);
        a.X = x; a.Y = s * 0.05f; a.Rot = lean + Mathf.Sin(at * speed) * 4f; a.Stretch = 1f + (s - 0.5f) * 0.06f;
    }
    static void Stand(Actor a, float x, bool left, float beat = 0f)
    {
        a.X = x; a.Left = left; a.Y = 0f; a.Rot = 0f; a.Stretch = 1f + Mathf.Sin(at * 3f + beat) * 0.015f;
    }
    // その場で跳ぶ (from から始めて 1 回)
    static void Hop(Actor a, float from, float seconds, float height)
    {
        float p = Seg(at, from, from + seconds);
        if (p <= 0f || p >= 1f) return;
        a.Y = Mathf.Sin(p * Mathf.PI) * height;
        a.Stretch = p < 0.15f || p > 0.85f ? 0.9f : 1.06f;
    }
    static void Cheer(Actor a, float phase, float height)
    {
        float p = Mathf.Repeat(at * 1.5f + phase, 1f);
        a.Y = Mathf.Sin(p * Mathf.PI) * height;
        a.Stretch = p < 0.12f || p > 0.88f ? 0.9f : 1.04f;
        a.Rot = Mathf.Sin(at * 9f + phase * 6f) * 6f;
    }

    static void Play(float t)
    {
        Actor a = actors[0], b = actors[1], c = actors[2];

        // ---- 大きい雪玉: 1 人目が左から転がしてくる (途中で 1 回すべる) ----
        const float slip = 3f, up = 4.1f, there = 7.6f;
        float roll = t < slip ? Seg(t, 0f, slip) * 0.42f : 0.42f + Smooth(Seg(t, up, there)) * 0.58f;
        float ballX = Mathf.Lerp(-3.4f, 0f, roll), r = Mathf.Lerp(0.11f, BaseR, roll);
        float squash = 1f - 0.12f * Bump(t, 11.1f, 0.35f);
        Ball(baseBall, baseMarks, ballX, r * 0.94f, r, -(ballX + 3.4f) / 0.24f * Mathf.Rad2Deg * 0.8f, squash);

        float behind = ballX - r - 0.2f;
        if (t < slip) Walk(a, behind, 9f, -14f);
        else if (t < up)
        {
            // すべって転ぶ → 起き上がる
            float fall = Smooth(Seg(t, slip, slip + 0.28f)), rise = Smooth(Seg(t, up - 0.35f, up));
            a.X = behind - 0.12f * fall; a.Left = false; a.Stretch = 1f;
            a.Rot = Mathf.Lerp(-14f, 88f, fall) * (1f - rise);
            a.Y = 0.1f * Mathf.Sin(fall * Mathf.PI) - 0.1f * fall * (1f - rise);
            if (Passed(slip + 0.25f)) Puffs(a.X, 0.05f, 4);
        }
        else if (t < there) Walk(a, behind, 9f, -14f);
        else if (t < 10f) Walk(a, Mathf.Lerp(behind, -0.72f, Seg(t, there, 8.4f)), t < 8.4f ? 8f : 0f);
        else Stand(a, -0.72f, false);

        // ---- 小さい雪玉: 2 人目が右から転がしてきて、2 人でかけ声をかけて乗せる ----
        const float bIn = 3.6f, bThere = 9.2f, lift = 10.2f, land = 11.1f;
        float headRoll = Smooth(Seg(t, bIn, bThere)), hr = Mathf.Lerp(0.09f, HeadR, headRoll), hx = Mathf.Lerp(3.5f, 0.72f, headRoll), hy = hr * 0.94f;
        float fly = Seg(t, lift, land);
        if (fly > 0f) { hx = Mathf.Lerp(0.72f, 0f, fly); hy = Mathf.Lerp(hr * 0.94f, HeadY, fly) + Mathf.Sin(fly * Mathf.PI) * 0.3f; }
        Ball(headBall, headMarks, hx, hy, hr, (3.5f - hx) / 0.17f * Mathf.Rad2Deg * 0.8f, 1f - 0.1f * Bump(t, land, 0.3f));
        headBall.gameObject.SetActive(t >= bIn);
        if (Passed(land)) Puffs(0f, BaseR * 1.8f, 6);

        if (t < bIn) Stand(b, 4.2f, true);
        else if (t < bThere) Walk(b, hx + hr + 0.2f, 9f, 14f);
        else if (t < lift) { Stand(b, 0.72f + HeadR + 0.2f, true); a.Stretch = b.Stretch = 1f - 0.16f * Smooth(Seg(t, 9.6f, lift)); }
        else Stand(b, 1.15f, true);
        Hop(a, lift, 0.6f, 0.2f);
        Hop(b, lift, 0.6f, 0.26f);

        // ---- 飾り: 小さい子が、頭にのせて持ってくる ----
        const float cIn = 10.5f, cThere = 14f, put = 16.4f;
        c.Size = 0.8f;
        if (t < cIn) Stand(c, -4f, false);
        else if (t < cThere) Walk(c, Mathf.Lerp(-3.8f, -0.42f, Seg(t, cIn, cThere)), 11f);
        else Stand(c, -0.42f, false);
        // 1 人目は場所をあける
        if (t > 12.2f) Walk(a, Mathf.Lerp(-0.72f, -1.12f, Smooth(Seg(t, 12.2f, 13f))), t < 13f ? 8f : 0f);
        if (t > 13f) Stand(a, -1.12f, false);

        // 顔 → 鼻 → 枝の手 → マフラー → 頭の物
        Show(face, Pop(Seg(t, 14.5f, 14.8f)));
        Show(nose, Pop(Seg(t, 15.3f, 15.6f)));
        Show(armR, Pop(Seg(t, 13.2f, 13.5f)));
        Show(armL, Pop(Seg(t, 13.8f, 14.1f)));
        Show(scarf, Pop(Seg(t, 12.4f, 12.75f)));
        Hop(b, 12.1f, 0.5f, 0.2f); Hop(b, 12.95f, 0.45f, 0.14f);
        Hop(a, 13.55f, 0.45f, 0.14f);
        Hop(c, 14.25f, 0.5f, 0.24f); Hop(c, 15.05f, 0.5f, 0.24f); Hop(c, put - 0.35f, 0.7f, 0.42f);
        bool carried = t >= cIn && t < put;
        held.gameObject.SetActive(carried);
        if (carried) held.localPosition = new Vector3(c.X, c.Y + 0.46f, 0f);
        Show(topper, t < put ? 0f : 1f + 0.25f * Bump(t, put, 0.3f));
        if (Passed(put)) Puffs(0f, HeadY + HeadR, 4);

        // ---- できた ----
        const float bye = 25.5f, melt = 30.5f;
        if (t > 17.3f && t < bye)
        {
            Cheer(a, 0f, 0.2f); Cheer(b, 0.35f, 0.22f); Cheer(c, 0.7f, 0.26f);
        }
        if (t >= bye)
        {
            Walk(a, Mathf.Lerp(-1.12f, -4f, Seg(t, bye, 30f)), 9f);
            Walk(c, Mathf.Lerp(-0.42f, -4f, Seg(t, bye + 0.6f, 31f)), 11f);
            Walk(b, Mathf.Lerp(1.15f, 4.2f, Seg(t, bye + 0.3f, 30f)), 9f);
        }

        // 雪だるまは、少しゆれて、最後は雪に沈む
        float sink = Smooth(Seg(t, melt, Loop - 0.6f)), sway = t > 17.3f ? Mathf.Sin(t * 3f) * 2.5f * (1f - sink) : 0f;
        body.localPosition = new Vector3(0f, -sink * (HeadY + HeadR + 0.45f), 0f);
        body.localRotation = Quaternion.Euler(0f, 0f, sway);
        if (Passed(melt) || Passed(melt + 0.7f) || Passed(melt + 1.4f)) Puffs(0f, 0.05f, 4);

        foreach (var x in actors) Place(x);
    }

    static float Bump(float t, float from, float seconds) { float p = Seg(t, from, from + seconds); return p <= 0f || p >= 1f ? 0f : Mathf.Sin(p * Mathf.PI); }

    static void Ball(Transform ball, Transform marks, float x, float y, float r, float rot, float squash)
    {
        ball.localPosition = new Vector3(x, y * squash, 0f);
        ball.localScale = new Vector3(r * 2f / squash, r * 2f * squash, 1f);
        marks.localRotation = Quaternion.Euler(0f, 0f, rot);
    }

    static void Show(Transform t, float scale) => t.localScale = scale <= 0f ? Vector3.zero : new Vector3(scale, scale, 1f);

    static void Place(Actor a)
    {
        if (!a.Tf) return;
        float s = CrewScale * a.Size;
        a.Tf.localPosition = new Vector3(a.X, a.Y + CrewFeet * a.Size * a.Stretch, 0f);
        a.Tf.localRotation = Quaternion.Euler(0f, 0f, a.Rot);
        a.Tf.localScale = new Vector3(a.Left ? -s : s, s * a.Stretch, 1f);
    }

    // ---- 雪けむり ----

    static void Puffs(float x, float y, int n)
    {
        for (int i = 0; i < n; i++)
        {
            int k = nextPuff++ % puffs.Length;
            float side = i % 2 == 0 ? -1f : 1f;
            puffAt[k] = 0f;
            puffMove[k] = new Vector4(x + side * 0.08f, y, side * (0.3f + (float)rnd.NextDouble() * 0.5f), 0.25f + (float)rnd.NextDouble() * 0.45f);
        }
    }

    static void MovePuffs(float dt)
    {
        for (int i = 0; i < puffs.Length; i++)
        {
            if (puffAt[i] > 1f) { if (puffs[i].gameObject.activeSelf) puffs[i].gameObject.SetActive(false); continue; }
            if (!puffs[i].gameObject.activeSelf) puffs[i].gameObject.SetActive(true);
            puffAt[i] += dt * 1.7f;
            var m = puffMove[i];
            m.w -= dt * 1.1f;
            m.x += m.z * dt; m.y = Mathf.Max(0f, m.y + m.w * dt);
            puffMove[i] = m;
            puffs[i].localPosition = new Vector3(m.x, m.y, 0f);
            Show(puffs[i], 0.13f * (1f - puffAt[i] * puffAt[i]));
        }
    }

    // ===== 作る =====

    static Transform body;

    static bool Build(MainMenuManager menu, float z, int order)
    {
        var prefab = menu.playerCustomizationPrefab ? menu.playerCustomizationPrefab.PreviewArea : null;
        if (!prefab) return false;
        Draw();
        root = new GameObject("TOHL_Snowman");
        // 全体を 1 枚の絵として並べる (板の枠より奥・流れてくるキャラより手前)
        root.AddComponent<UnityEngine.Rendering.SortingGroup>().sortingOrder = order;
        root.transform.position = new Vector3(0f, GroundY, z);

        body = new GameObject("Body").transform;
        body.SetParent(root.transform, false);
        Transform New(string name, Sprite sprite, int o, Transform parent, float size = 1f)
        {
            var go = new GameObject(name) { layer = menu.gameObject.layer };
            go.transform.SetParent(parent, false);
            go.transform.localScale = new Vector3(size, size, 1f);
            var sr = go.AddComponent<SpriteRenderer>();
            sr.sprite = sprite;
            sr.sortingOrder = o;
            return go.transform;
        }
        armL = New("ArmL", stick, 52, body); armL.localPosition = new Vector3(-0.27f, 0.36f, 0f); armL.localRotation = Quaternion.Euler(0f, 180f, 0f);
        armR = New("ArmR", stick, 52, body); armR.localPosition = new Vector3(0.27f, 0.36f, 0f);
        baseBall = New("Base", ball, 53, body); baseMarks = New("Marks", marks, 54, baseBall);
        headBall = New("Head", ball, 55, body); headMarks = New("Marks", marks, 56, headBall);
        scarf = New("Scarf", scarfArt, 57, body); scarf.localPosition = new Vector3(0.02f, BaseR * 1.72f + 0.01f, 0f);
        face = New("Face", faceArt, 58, body); face.localPosition = new Vector3(0f, HeadY, 0f);
        nose = New("Nose", carrot, 59, body); nose.localPosition = new Vector3(0.02f, HeadY - 0.005f, 0f);
        topper = New("Top", NewYear ? orange : bucket, 60, body); topper.localPosition = new Vector3(0f, HeadY + HeadR * 0.8f, 0f);
        held = New("Held", NewYear ? orange : bucket, 72, root.transform);

        int[] orders = { 61, 62, 70 };
        for (int i = 0; i < actors.Length; i++)
        {
            var p = Object.Instantiate(prefab, root.transform);
            actors[i] = new Actor { P = p, Tf = p.transform };
            Dress(actors[i]);
            p.GetComponent<UnityEngine.Rendering.SortingGroup>().sortingOrder = orders[i];
        }
        for (int i = 0; i < puffs.Length; i++) { puffs[i] = New("Puff", puff, 74, root.transform); puffAt[i] = 2f; puffs[i].gameObject.SetActive(false); }
        New("Ground", ground, 75, root.transform).localPosition = new Vector3(0f, 0.07f, 0f);
        at = 0f; lastAt = -1f;
        return true;
    }

    static void Dress(Actor a)
    {
        if (a?.P == null) return;
        WinterEffects.Dress(a.P);
    }

    // ===== 絵 (太い線と平らな色だけ) =====

    static Sprite ball, marks, stick, carrot, orange, bucket, scarfArt, faceArt, puff, ground;
    static readonly Color32 Ink = new(28, 32, 46, 255), Snow = new(250, 252, 255, 255), Shade = new(201, 218, 238, 255);

    static float Circle(float x, float y, float cx, float cy, float r) => Mathf.Sqrt((x - cx) * (x - cx) + (y - cy) * (y - cy)) - r;
    static float Line(float x, float y, float ax, float ay, float bx, float by, float r0, float r1 = -1f)
    {
        float dx = bx - ax, dy = by - ay, h = Mathf.Clamp01(((x - ax) * dx + (y - ay) * dy) / (dx * dx + dy * dy));
        return Circle(x, y, ax + dx * h, ay + dy * h, r1 < 0f ? r0 : Mathf.Lerp(r0, r1, h));
    }
    static float Box(float x, float y, float cx, float cy, float w, float h, float r)
    {
        float qx = Mathf.Abs(x - cx) - w + r, qy = Mathf.Abs(y - cy) - h + r;
        return Mathf.Sqrt(Mathf.Max(qx, 0f) * Mathf.Max(qx, 0f) + Mathf.Max(qy, 0f) * Mathf.Max(qy, 0f)) + Mathf.Min(Mathf.Max(qx, qy), 0f) - r;
    }

    /// <summary>形 (符号付きの距離) を下から順に塗る。line = 形の外側に付ける線の太さ (0 なら線なし)</summary>
    static Sprite Paint(float w, float h, float pxPerUnit, Vector2 pivot, params (Func<float, float, float> shape, Color32 fill, float line)[] parts)
    {
        int tw = Mathf.CeilToInt(w * pxPerUnit), th = Mathf.CeilToInt(h * pxPerUnit);
        var px = new Color32[tw * th];
        float aa = 1f / pxPerUnit;
        for (int j = 0; j < th; j++)
            for (int i = 0; i < tw; i++)
            {
                float x = (i + 0.5f) / pxPerUnit - w * pivot.x, y = (j + 0.5f) / pxPerUnit - h * pivot.y;
                float r = 0f, g = 0f, b = 0f, al = 0f;
                void Lay(Color32 c, float cover)
                {
                    if (cover <= 0f) return;
                    float rest = al * (1f - cover), sum = cover + rest;
                    r = (c.r * cover + r * rest) / sum; g = (c.g * cover + g * rest) / sum; b = (c.b * cover + b * rest) / sum; al = sum;
                }
                foreach (var (shape, fill, line) in parts)
                {
                    float d = shape(x, y);
                    if (line > 0f) Lay(Ink, Mathf.Clamp01(0.5f - (d - line) / aa));
                    Lay(fill, Mathf.Clamp01(0.5f - d / aa));
                }
                px[j * tw + i] = new Color32((byte)r, (byte)g, (byte)b, (byte)(al * 255f));
            }
        var tex = new Texture2D(tw, th, TextureFormat.RGBA32, false) { filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp };
        tex.SetPixels32(px);
        tex.Apply(false, true);
        tex.hideFlags |= HideFlags.HideAndDontSave;
        var s = Sprite.Create(tex, new Rect(0, 0, tw, th), pivot, pxPerUnit);
        s.hideFlags |= HideFlags.HideAndDontSave;
        return s;
    }

    static void Draw()
    {
        if (ball) return;
        var mid = new Vector2(0.5f, 0.5f);
        // 雪玉 (直径 1)。影は右下に三日月の形で
        ball = Paint(1.1f, 1.1f, 230f, mid,
            ((x, y) => Circle(x, y, 0f, 0f, 0.455f), Shade, 0.045f),
            ((x, y) => Mathf.Max(Circle(x, y, 0f, 0f, 0.455f), Circle(x, y, -0.09f, 0.1f, 0.44f)), Snow, 0f));
        // 転がっているのが分かるように、玉と一緒に回る雪のくぼみ
        marks = Paint(1f, 1f, 200f, mid,
            ((x, y) => Mathf.Min(Mathf.Min(Line(x, y, -0.24f, 0.17f, -0.1f, 0.24f, 0.022f), Line(x, y, 0.18f, 0.2f, 0.26f, 0.1f, 0.022f)),
                Mathf.Min(Line(x, y, -0.16f, -0.2f, -0.02f, -0.26f, 0.022f), Circle(x, y, 0.2f, -0.14f, 0.03f))), Shade, 0f));
        stick = Paint(0.5f, 0.42f, 320f, new Vector2(0.1f, 0.3f),
            ((x, y) => Mathf.Min(Line(x, y, -0.02f, -0.03f, 0.36f, 0.17f, 0.02f, 0.014f), Mathf.Min(Line(x, y, 0.24f, 0.11f, 0.27f, 0.24f, 0.012f), Line(x, y, 0.27f, 0.12f, 0.38f, 0.1f, 0.012f))), new Color32(122, 78, 48, 255), 0.018f));
        carrot = Paint(0.34f, 0.18f, 380f, new Vector2(0.2f, 0.5f),
            ((x, y) => Line(x, y, 0f, 0f, 0.2f, -0.02f, 0.042f, 0.006f), new Color32(240, 126, 38, 255), 0.018f),
            ((x, y) => Mathf.Min(Line(x, y, 0.05f, 0.03f, 0.055f, 0.005f, 0.005f), Line(x, y, 0.1f, -0.03f, 0.105f, -0.01f, 0.005f)), new Color32(190, 88, 20, 255), 0f));
        // 目と口 (炭)
        faceArt = Paint(0.4f, 0.4f, 320f, mid,
            ((x, y) => Mathf.Min(Circle(x, y, -0.08f, 0.06f, 0.024f), Circle(x, y, 0.09f, 0.06f, 0.024f)), Ink, 0f),
            ((x, y) => Mathf.Min(Mathf.Min(Circle(x, y, -0.09f, -0.055f, 0.012f), Circle(x, y, -0.045f, -0.085f, 0.012f)),
                Mathf.Min(Circle(x, y, 0.01f, -0.095f, 0.012f), Mathf.Min(Circle(x, y, 0.065f, -0.085f, 0.012f), Circle(x, y, 0.11f, -0.055f, 0.012f)))), Ink, 0f));
        orange = Paint(0.34f, 0.34f, 380f, new Vector2(0.5f, 0.2f),
            ((x, y) => Line(x, y, 0.01f, 0.17f, 0.09f, 0.21f, 0.018f, 0.03f), new Color32(74, 158, 74, 255), 0.018f),
            ((x, y) => Circle(x * 0.9f, y, 0f, 0.075f, 0.095f), new Color32(224, 118, 24, 255), 0.02f),
            ((x, y) => Mathf.Max(Circle(x * 0.9f, y, 0f, 0.075f, 0.095f), Circle(x, y, -0.03f, 0.1f, 0.095f)), new Color32(250, 156, 48, 255), 0f));
        bucket = Paint(0.44f, 0.38f, 320f, new Vector2(0.5f, 0.12f),
            ((x, y) => Mathf.Max(Box(x, y, 0f, 0.13f, 0.15f, 0.12f, 0.02f), Mathf.Abs(x) - 0.155f + y * 0.2f), new Color32(206, 58, 52, 255), 0.02f),
            ((x, y) => Mathf.Max(Box(x, y, 0.08f, 0.13f, 0.05f, 0.115f, 0.01f), Mathf.Abs(x) - 0.15f + y * 0.2f), new Color32(160, 38, 40, 255), 0f),
            ((x, y) => Box(x, y, 0f, 0.015f, 0.17f, 0.022f, 0.02f), new Color32(206, 58, 52, 255), 0.018f));
        scarfArt = Paint(0.62f, 0.44f, 300f, new Vector2(0.5f, 0.7f),
            ((x, y) => Line(x, y, 0.11f, -0.02f, 0.14f, -0.19f, 0.045f), new Color32(196, 44, 48, 255), 0.02f),
            ((x, y) => Mathf.Min(Line(x, y, -0.18f, 0.02f, 0f, -0.02f, 0.045f), Line(x, y, 0f, -0.02f, 0.18f, 0.02f, 0.045f)), new Color32(222, 62, 58, 255), 0.02f),
            ((x, y) => Mathf.Min(Line(x, y, 0.1f, -0.13f, 0.17f, -0.14f, 0.012f), Mathf.Min(Line(x, y, -0.1f, -0.04f, -0.09f, 0.035f, 0.012f), Line(x, y, 0.07f, -0.045f, 0.06f, 0.03f, 0.012f))), Snow, 0f));
        puff = Paint(1.1f, 1.1f, 64f, mid, ((x, y) => Circle(x, y, 0f, 0f, 0.42f), Snow, 0.1f));
        // 雪の地面。上はなだらかな山、少し下から平らな影
        static float Hill(float x) => 0.05f * Mathf.Sin(x * 1.3f + 0.6f) + 0.022f * Mathf.Sin(x * 3.7f) + 0.012f * Mathf.Sin(x * 8.3f + 1f);
        ground = Paint(9f, 0.6f, 110f, new Vector2(0.5f, 0.8f),
            ((x, y) => y - Hill(x), Snow, 0.03f),
            ((x, y) => y - Hill(x * 1.4f + 2f) * 0.7f + 0.16f, Shade, 0f));
    }
}
