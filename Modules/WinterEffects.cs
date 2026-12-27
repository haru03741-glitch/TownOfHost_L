using System;
using System.Collections.Generic;
using UnityEngine;
using Object = UnityEngine.Object;

namespace TownOfHostL.Modules;

/// <summary>
/// 冬 (12〜2 月) の飾り。タイトルとロビーでは画面に雪を降らせ、画面の下とボタン (当たり判定のある UI) の上に積もらせる。
/// タイトルでは本編の流れるクルーの代わりに、冬の服 (12/26〜1/7 はお正月の服) を着たクルーを流し、下の方で雪だるまを作らせる (SnowmanScene)。試合中は出さない。見た目だけで、他の人には何も送らない。
/// 軽くするために: 雪は数を決めて使い回す・積もる所は 1 秒ごとに数えるだけ・当たりは「上の辺を通り過ぎたか」だけを見る
/// </summary>
internal static class WinterEffects
{
    public static bool InSeason
    {
        get { var m = DateTime.Now.Month; return m == 12 || m <= 2; }
    }

    // ===== 降る雪 =====
    sealed class Flake
    {
        public Transform Tf;
        public Vector2 P;
        public float Speed, Sway, Phase;
    }

    const int FlakeCount = 110;
    static readonly List<Flake> flakes = new();
    static GameObject snowRoot;
    static Camera snowCam;
    static Sprite flakeSprite, capSprite;
    static float viewW, viewH;

    // ===== 画面の下に積もる雪 (列ごとの高さ) =====
    const int Columns = 40;
    // 画面の下の版の表示 (本編と TOHL) を隠さない高さまで
    const float GroundMax = 0.12f, GroundAdd = 0.006f;
    static readonly float[] ground = new float[Columns];
    static readonly Transform[] groundTf = new Transform[Columns];
    static bool groundDirty;

    // ===== ボタンの上に積もる雪 =====
    sealed class Cap
    {
        public BoxCollider2D Col;
        public Transform Tf;
        public float X0, X1, Top, Bottom, Height;
        public bool Seen, Sheltered;
    }

    const int MaxCaps = 40;
    const float CapMax = 0.11f, CapAdd = 0.0016f;
    static readonly Dictionary<int, Cap> caps = new();
    static readonly List<int> dropKeys = new();
    static float nextScan;
    static bool logged;

    // ===== 流れる冬のクルー =====
    sealed class Crew
    {
        public PoolablePlayer P;
        public Vector2 Pos, Vel;
        public float Rot, Spin, Scale;
    }

    const int CrewCount = 7;
    /// <summary>12/26〜1/7 (お正月の服を着せる間)</summary>
    public static bool IsNewYear => DateTime.Now is { Month: 12, Day: >= 26 } or { Month: 1, Day: <= 7 };
    // お正月の服の組: 着物・はっぴ・年越しの帽子とめがね・獅子舞・十二支
    static readonly (string skin, string visor, string[] hats)[] NewYearOutfits =
    {
        ("skin_hanami_kimono", "visor_EmptyVisor", new[] { "hat_hanami_mochi", "hat_hanami_blossom", "hat_hanami_crown", "hat_lny_goat", "hat_lny_rabbit" }),
        ("skin_hanami_kimono", "visor_EmptyVisor", new[] { "hat_hanami_pigtails", "hat_hanami_matcha", "hat_lny_lantern", "hat_lny_cat" }),
        ("skin_hanami_matsuri", "visor_EmptyVisor", new[] { "hat_hanami_hachimaki", "hat_hanami_dango", "hat_hanami_mochi", "hat_lny_lantern" }),
        ("skin_hanami_cardigan", "visor_EmptyVisor", new[] { "hat_lny_goat", "hat_hanami_matcha", "hat_hanami_dango" }),
        ("skin_lny_dragonDancer", "visor_EmptyVisor", new[] { "hat_lny_dancerHead", "hat_lny_dancerBody", "hat_lny_dancerTail", "hat_lny_dragon" }),
        ("skin_SuitB", "visor_2027nye", new[] { "hat_2026nye", "hat_NewYear2025", "hat_partyhat" }),
        ("skin_SuitW", "visor_2027nye", new[] { "hat_triplePartyHat", "hat_NewYear2024", "hat_tophat" }),
        ("skin_hanami_kimono", "visor_2027nye", new[] { "hat_NoHat" }),
    };
    // 服の組 (肌着・バイザー・帽子の候補)。帽子は候補から 1 つ選ぶ
    static readonly (string skin, string visor, string[] hats)[] Outfits =
    {
        ("skin_w21_santa", "visor_w21_santabeard", new[] { "hat_w21_present_evil", "hat_pk06_Santa", "hat_w21_santa_white", "hat_w21_present_redwhite" }),
        ("skin_w21_msclaus", "visor_EmptyVisor", new[] { "hat_w21_santa_pink", "hat_pk06_Santa", "hat_w21_holly" }),
        ("skin_w21_elf", "visor_EmptyVisor", new[] { "hat_w21_elf_pink", "hat_w21_elf_swe", "hat_pk06_ElfHat" }),
        ("skin_w21_deer", "visor_EmptyVisor", new[] { "hat_pk06_Reindeer" }),
        ("skin_w21_nutcracker", "visor_w21_nutstache", new[] { "hat_w21_nutcracker" }),
        ("skin_w21_snowmate", "visor_w21_carrot", new[] { "hat_w21_snowman", "hat_pk06_Snowman", "hat_w21_snowman_redgreen", "hat_w21_snowman_swe" }),
        ("skin_w21_tree", "visor_EmptyVisor", new[] { "hat_pk06_tree", "hat_w21_lights_yellow", "hat_w21_lights_white" }),
        ("skin_Winter", "visor_EmptyVisor", new[] { "hat_w21_winterpuff", "hat_w21_mittens", "hat_w21_snowflake", "hat_w21_candycane_mint", "hat_w21_gingerbread" }),
    };
    static readonly List<Crew> crews = new();
    static MainMenuManager menu;
    static GameObject crewRoot;
    static float crewZ;
    static int crewOrder;
    static float time;
    static readonly System.Random rnd = new();

    public static void OnMainMenu(MainMenuManager mm)
    {
        menu = mm;
        baseline = null;
    }

    public static void Tick()
    {
        var onMenu = menu != null;
        var inLobby = LobbyBehaviour.Instance != null;
        // 試合中などは、片付ける物が残っている時だけ片付けて抜ける (毎フレームの探しと片付けを省く)
        if (!onMenu && !inLobby)
        {
            if (snowRoot != null || crewRoot != null || flakes.Count > 0 || caps.Count > 0 || crews.Count > 0) { ClearSnow(); ClearCrew(); }
            return;
        }
        if (!InSeason) { ClearSnow(); ClearCrew(); return; }
        var dt = Mathf.Min(Time.deltaTime, 0.1f);
        time += dt;
        var cam = Camera.main;
        // 設定画面の手前に降ると字が読みにくいので、開いている間は降らせない
        if (cam == null || !(onMenu || inLobby) || Main.HideSnow.Value || SettingsUI.SettingsPages.AnyBuilt) ClearSnow();
        else UpdateSnow(cam, dt, onMenu);
        if (onMenu && cam != null) UpdateCrew(cam, dt);
        else ClearCrew();
    }

    // ---- 絵 ----

    static Sprite MakeSprite(int w, int h, Vector2 pivot, Func<float, float, Color32> px)
    {
        var tex = new Texture2D(w, h, TextureFormat.RGBA32, false) { filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp };
        var p = new Color32[w * h];
        for (var y = 0; y < h; y++)
            for (var x = 0; x < w; x++)
                p[y * w + x] = px((x + 0.5f) / w, (y + 0.5f) / h);
        tex.SetPixels32(p);
        tex.Apply(false, true);
        tex.hideFlags |= HideFlags.HideAndDontSave;
        var s = Sprite.Create(tex, new Rect(0, 0, w, h), pivot, w);
        s.hideFlags |= HideFlags.HideAndDontSave;
        return s;
    }

    static Sprite FlakeSprite() => flakeSprite != null ? flakeSprite : flakeSprite = MakeSprite(32, 32, new Vector2(0.5f, 0.5f), (u, v) =>
    {
        float du = u * 2f - 1f, dv = v * 2f - 1f;
        var a = 1f - Mathf.SmoothStep(0.35f, 1f, Mathf.Sqrt(du * du + dv * dv));
        return new Color32(255, 255, 255, (byte)(Mathf.Clamp01(a) * 255f));
    });

    // 積もった雪のかたまり: 下が平らで上が丸い。下ほど少し青い。幅 1・高さ 0.5 (下の真ん中が原点)
    static Sprite CapSprite() => capSprite != null ? capSprite : capSprite = MakeSprite(64, 32, new Vector2(0.5f, 0f), (u, v) =>
    {
        var du = u * 2f - 1f;
        var top = 1f - Mathf.Pow(Mathf.Abs(du), 3f) * 0.75f;      // 端ほど低い
        var edge = Mathf.Clamp01((top - v) * 10f);                 // 上の縁をなめらかに
        var side = Mathf.Clamp01((1f - Mathf.Abs(du)) * 12f);
        var a = edge * side;
        var shade = Mathf.Lerp(0.86f, 1f, Mathf.Clamp01(v * 1.6f));
        return new Color32((byte)(235 * shade + 20), (byte)(245 * shade + 10), 255, (byte)(a * 255f));
    });

    static float R(float a, float b) => a + (float)rnd.NextDouble() * (b - a);

    static Transform NewSprite(string name, Sprite sp, int order, Transform parent)
    {
        var go = new GameObject(name) { layer = 5 };
        go.transform.SetParent(parent, false);
        var sr = go.AddComponent<SpriteRenderer>();
        sr.sprite = sp;
        sr.sortingOrder = order;
        return go.transform;
    }

    // ---- 雪 ----

    // accumulate: 積もらせるか (タイトルだけ。ロビーでは降るだけにする)
    static void UpdateSnow(Camera cam, float dt, bool accumulate)
    {
        viewH = cam.orthographicSize * 2f;
        viewW = viewH * cam.aspect;
        float w = viewW, h = viewH;
        if (snowRoot == null || snowCam != cam) BuildSnow(cam);

        // 設定などの窓が開いている間は、ボタンに積もらせない (窓のボタンや後ろのボタンの雪が窓の上に出ていた)
        if (accumulate && (PopupOpen() || time < popupUntil)) accumulate = false;
        if (!accumulate)
        {
            // 消さずに隠すだけにして、窓を閉じたら積もっていた分のまま戻す (消すと窓を開くたびに積もりが 0 に戻る)
            foreach (var c in caps.Values) if (c.Tf != null) c.Tf.localScale = Vector3.zero;
        }
        else
        {
            if (time >= nextScan) { nextScan = time + 1f; ScanCaps(cam); }
            UpdateCapPositions(cam);
        }

        var bottom = -h / 2f;
        var colW = w / Columns;
        foreach (var f in flakes)
        {
            if (f.Tf == null) continue;
            var py = f.P.y;
            f.P.y -= f.Speed * dt;
            f.P.x += Mathf.Sin(time * 0.9f + f.Phase) * f.Sway * dt + 0.05f * dt;
            if (f.P.x > w / 2f + 0.2f) f.P.x = -w / 2f - 0.2f;
            else if (f.P.x < -w / 2f - 0.2f) f.P.x = w / 2f + 0.2f;

            var landed = false;
            if (accumulate) foreach (var c in caps.Values)
            {
                if (c.Tf == null || c.Sheltered || f.P.x < c.X0 || f.P.x > c.X1) continue;
                var surface = c.Top + c.Height * 0.6f;
                if (py >= surface && f.P.y < surface)
                {
                    if (c.Height < CapMax) { c.Height = Mathf.Min(CapMax, c.Height + CapAdd); }
                    landed = true;
                    break;
                }
            }
            if (!landed && menu != null)
            {
                var ci = Mathf.Clamp((int)((f.P.x + w / 2f) / colW), 0, Columns - 1);
                if (f.P.y < bottom + ground[ci] * 0.8f)
                {
                    AddGround(ci, GroundAdd);
                    landed = true;
                }
            }
            if (menu == null && f.P.y < bottom - 0.2f) landed = true;
            if (landed) { f.P.y = h / 2f + R(0.1f, 0.6f); f.P.x = R(-w / 2f, w / 2f); }
            f.Tf.localPosition = new Vector3(f.P.x, f.P.y, 0f);
        }

        if (groundDirty)
        {
            groundDirty = false;
            for (var i = 0; i < Columns; i++)
            {
                var t = groundTf[i];
                if (t == null) continue;
                t.localPosition = new Vector3(-w / 2f + colW * (i + 0.5f), bottom - 0.02f, 0.01f);
                t.localScale = ground[i] <= 0f ? Vector3.zero : new Vector3(colW * 2.2f, (ground[i] + 0.02f) * 2f, 1f);
            }
        }
    }

    // 積もった所の隣が低すぎないようにならす (崩れ落ちる感じ)
    static void AddGround(int i, float add)
    {
        ground[i] = Mathf.Min(GroundMax, ground[i] + add);
        for (var k = i - 1; k >= 0 && ground[k] < ground[k + 1] - 0.03f; k--) ground[k] = ground[k + 1] - 0.03f;
        for (var k = i + 1; k < Columns && ground[k] < ground[k - 1] - 0.03f; k++) ground[k] = ground[k - 1] - 0.03f;
        groundDirty = true;
    }

    static void BuildSnow(Camera cam)
    {
        ClearSnow();
        snowCam = cam;
        snowRoot = new GameObject("TOHL_Snow") { layer = 5 };
        snowRoot.transform.SetParent(cam.transform, false);
        snowRoot.transform.localPosition = new Vector3(0f, 0f, 2f);
        float w = viewW, h = viewH;
        var sp = FlakeSprite();
        for (var i = 0; i < FlakeCount; i++)
        {
            var t = NewSprite("Flake", sp, 2000, snowRoot.transform);
            var size = R(0.04f, 0.13f);
            var k = (size - 0.04f) / 0.09f;
            t.GetComponent<SpriteRenderer>().color = new Color(1f, 1f, 1f, Mathf.Lerp(0.55f, 0.95f, k));
            t.localScale = new Vector3(size, size, 1f);
            flakes.Add(new Flake
            {
                Tf = t,
                P = new Vector2(R(-w / 2f, w / 2f), R(-h / 2f, h / 2f)),
                Speed = Mathf.Lerp(0.35f, 1.0f, k) * R(0.85f, 1.15f),
                Sway = R(0.1f, 0.35f),
                Phase = R(0f, 6.28f),
            });
        }
        var cs = CapSprite();
        for (var i = 0; i < Columns; i++)
        {
            ground[i] = 0f;
            groundTf[i] = NewSprite("Ground", cs, 1998, snowRoot.transform);
        }
        groundDirty = true;
        nextScan = 0f;
    }

    static float popupUntil;
    static float popupCheckAt;
    static bool popupCached;
    // メニューを開いた時からある大きな板 (メニューの背景など)。これは窓として数えない
    static HashSet<int> baseline;

    /// <summary>メニューの上に窓 (設定・アカウント・お知らせなど) が開いているか。画面のほとんどを覆う押せない板 (窓の後ろの幕) があれば開いている</summary>
    static bool PopupOpen()
    {
        if (DestroyableSingleton<OptionsMenuBehaviour>.InstanceExists && DestroyableSingleton<OptionsMenuBehaviour>.Instance.IsOpen) return Mark(true);
        if (time < popupCheckAt) return popupCached;
        popupCheckAt = time + 0.25f;
        popupCached = false;
        bool first = baseline == null;
        baseline ??= new HashSet<int>();
        foreach (var col in Object.FindObjectsOfType<BoxCollider2D>())
        {
            if (col == null || !col.isActiveAndEnabled || col.gameObject.layer != 5) continue;
            var size = col.bounds.size;
            if (size.x < viewW * 0.8f || size.y < viewH * 0.6f) continue;
            if (first) { baseline.Add(col.GetInstanceID()); continue; }
            if (!baseline.Contains(col.GetInstanceID())) { popupCached = true; break; }
        }
        return Mark(popupCached);
    }
    static bool Mark(bool open)
    {
        if (open) popupUntil = time + 0.6f;
        return open;
    }

    // 当たり判定のある UI (ボタンなど) を 1 秒ごとに数え直す
    static void ScanCaps(Camera cam)
    {
        foreach (var c in caps.Values) c.Seen = false;
        var all = Object.FindObjectsOfType<BoxCollider2D>();
        var cs = CapSprite();
        foreach (var col in all)
        {
            if (col == null || !col.isActiveAndEnabled || (cam.cullingMask & (1 << col.gameObject.layer)) == 0) continue;
            // ロビーでは画面の部品 (UI) だけ。床や壁の当たり判定には積もらせない
            if (menu == null && col.gameObject.layer != 5) continue;
            var id = col.GetInstanceID();
            if (caps.TryGetValue(id, out var have)) { have.Seen = true; continue; }
            if (caps.Count >= MaxCaps) continue;
            if (!Measure(cam, col, out var x0, out var x1, out var top, out var bottom)) continue;
            var t = NewSprite("Cap", cs, 1999, snowRoot.transform);
            caps[id] = new Cap { Col = col, Tf = t, X0 = x0, X1 = x1, Top = top, Bottom = bottom, Height = 0f, Seen = true };
        }
        if (!logged) { logged = true; Logger.Info($"雪の積もる所: 当たり判定 {all.Length} 個のうち {caps.Count} 個", nameof(WinterEffects)); }
        dropKeys.Clear();
        foreach (var (id, c) in caps) if (!c.Seen) dropKeys.Add(id);
        foreach (var id in dropKeys) DropCap(id);
        MarkSheltered();
    }

    // すぐ上に別の物があって雪がさえぎられる物 (プレイの下の持ち物など) には積もらせない。40 個までなので総当たりで足りる
    static void MarkSheltered()
    {
        foreach (var a in caps.Values)
        {
            a.Sheltered = false;
            var wa = a.X1 - a.X0;
            foreach (var b in caps.Values)
            {
                if (ReferenceEquals(a, b) || b.Top <= a.Top + 0.01f || b.Bottom - a.Top > 0.6f) continue;
                var overlap = Mathf.Min(a.X1, b.X1) - Mathf.Max(a.X0, b.X0);
                if (overlap >= wa * 0.6f) { a.Sheltered = true; break; }
            }
        }
    }

    // カメラから見た上の辺。小さすぎる・大きすぎる (画面を覆う板など)・画面の外の物は積もらせない
    static bool Measure(Camera cam, BoxCollider2D col, out float x0, out float x1, out float top, out float bottom)
    {
        x0 = x1 = top = bottom = 0f;
        var b = col.bounds;
        var lo = cam.transform.InverseTransformPoint(new Vector3(b.min.x, b.max.y, 0f));
        var hi = cam.transform.InverseTransformPoint(new Vector3(b.max.x, b.max.y, 0f));
        var sizeX = hi.x - lo.x;
        if (sizeX < 0.3f || sizeX > viewW * 0.8f || b.size.y > viewH * 0.6f) return false;
        // 画面の端からはみ出す物 (右下の赤いボタンなど) には積もらせない
        if (lo.y > viewH / 2f - 0.15f || lo.y < -viewH / 2f + 0.1f || lo.x < -viewW / 2f - 0.05f || hi.x > viewW / 2f + 0.05f) return false;
        x0 = lo.x; x1 = hi.x; top = lo.y; bottom = lo.y - (cam.transform.InverseTransformVector(new Vector3(0f, b.size.y, 0f))).y;
        return true;
    }

    static void UpdateCapPositions(Camera cam)
    {
        dropKeys.Clear();
        foreach (var (id, c) in caps)
        {
            if (c.Col == null || !c.Col.isActiveAndEnabled || !Measure(cam, c.Col, out var x0, out var x1, out var top, out var bottom)) { dropKeys.Add(id); continue; }
            c.X0 = x0; c.X1 = x1; c.Top = top; c.Bottom = bottom;
            if (c.Sheltered && c.Height > 0f) c.Height = Mathf.Max(0f, c.Height - 0.05f * Time.deltaTime);
            if (c.Height <= 0f) { c.Tf.localScale = Vector3.zero; continue; }
            var width = x1 - x0;
            c.Tf.localPosition = new Vector3((x0 + x1) / 2f, top - 0.015f, 0.005f);
            c.Tf.localScale = new Vector3(width + 0.06f, (c.Height + 0.015f) * 2f, 1f);
        }
        foreach (var id in dropKeys) DropCap(id);
    }

    static void DropCap(int id)
    {
        if (caps.TryGetValue(id, out var c) && c.Tf != null) Object.Destroy(c.Tf.gameObject);
        caps.Remove(id);
    }

    static void ClearSnow()
    {
        if (snowRoot != null) Object.Destroy(snowRoot);
        snowRoot = null;
        snowCam = null;
        flakes.Clear();
        caps.Clear();
        for (var i = 0; i < Columns; i++) { ground[i] = 0f; groundTf[i] = null; }
    }

    // ---- 流れるクルー ----

    static void UpdateCrew(Camera cam, float dt)
    {
        var h = cam.orthographicSize * 2f;
        var w = h * cam.aspect;
        var c = (Vector2)cam.transform.position;
        if (crewRoot == null)
        {
            ClearCrew();
            var prefab = menu.playerCustomizationPrefab != null ? menu.playerCustomizationPrefab.PreviewArea : null;
            if (prefab == null) return;
            // 本編の流れるクルーと同じ奥行き・描く順にして、本編のクルーは止める
            var part = Object.FindObjectOfType<PlayerParticle>();
            crewZ = part != null ? part.transform.position.z : 5f;
            crewOrder = part != null && part.myRend != null ? part.myRend.sortingOrder : 0;
            HideVanillaCrew();
            crewRoot = new GameObject("TOHL_WinterCrew");
            for (var i = 0; i < CrewCount; i++)
            {
                var p = Object.Instantiate(prefab, crewRoot.transform);
                var cr = new Crew { P = p };
                Dress(cr.P);
                p.GetComponent<UnityEngine.Rendering.SortingGroup>().sortingOrder = crewOrder;
                Respawn(cr, c, w, h, true);
                crews.Add(cr);
            }
        }
        if (time >= nextHide) { nextHide = time + 1f; HideVanillaCrew(); }
        int n = 0; // 重なった時に、いつも同じ人が前に来るように
        foreach (var cr in crews)
        {
            if (cr.P == null) continue;
            cr.Pos += cr.Vel * dt;
            cr.Rot += cr.Spin * dt;
            if (cr.Pos.x > c.x + w / 2f + 1.5f || cr.Pos.y > c.y + h / 2f + 1.5f || cr.Pos.y < c.y - h / 2f - 1.5f)
            {
                Respawn(cr, c, w, h, false);
                Dress(cr.P);
            }
            var t = cr.P.transform;
            t.position = new Vector3(cr.Pos.x, cr.Pos.y, crewZ + 0.02f * n++);
            t.localRotation = Quaternion.Euler(0f, 0f, cr.Rot);
            t.localScale = new Vector3(cr.Scale, cr.Scale, 1f);
        }
        SnowmanScene.Tick(menu, CredentialsPatch.TohLogo ? CredentialsPatch.TohLogo.transform : null, crewZ - 0.5f, crewOrder, dt);
    }

    static float nextHide;

    static void HideVanillaCrew()
    {
        try
        {
            foreach (var pp in Object.FindObjectsOfType<PlayerParticles>()) if (pp.enabled) pp.enabled = false;
            foreach (var p in Object.FindObjectsOfType<PlayerParticle>()) if (p.gameObject.activeSelf) p.gameObject.SetActive(false);
        }
        catch (Exception ex) { Logger.Exception(ex, nameof(WinterEffects)); }
    }

    // 同じ服ばかりにならないように、混ぜた順に 1 組ずつ使う
    static readonly List<int> order = new();
    static int Next(int count)
    {
        if (order.Count == 0) for (int i = 0; i < count; i++) order.Insert(rnd.Next(order.Count + 1), i);
        int n = order[^1];
        order.RemoveAt(order.Count - 1);
        return n < count ? n : rnd.Next(count);
    }

    // 体・服・帽子は、ごくわずかな奥行きの差だけで並んでいる。小さくしたり重ねたりすると服が体に隠れたり、ほかの人の服と混ざるので、
    // 1 人ずつまとめて (SortingGroup) その中の順番を、元の奥行きの順のまま数で決める
    static void SetOrders(PoolablePlayer p)
    {
        if (!p.GetComponent<UnityEngine.Rendering.SortingGroup>()) p.gameObject.AddComponent<UnityEngine.Rendering.SortingGroup>();
        var root = p.transform;
        foreach (var sr in p.GetComponentsInChildren<SpriteRenderer>(true))
            sr.sortingOrder = Mathf.Clamp(Mathf.RoundToInt(-root.InverseTransformPoint(sr.transform.position).z * 2000f), -100, 100);
    }

    /// <summary>季節の服を 1 組着せる (色も選び直す)</summary>
    internal static void Dress(PoolablePlayer p)
    {
        try
        {
            var from = IsNewYear ? NewYearOutfits : Outfits;
            var o = from[Next(from.Length)];
            var outfit = new NetworkedPlayerInfo.PlayerOutfit
            {
                PlayerName = "",
                ColorId = (byte)rnd.Next(Palette.PlayerColors.Length),
                HatId = o.hats[rnd.Next(o.hats.Length)],
                SkinId = o.skin,
                VisorId = o.visor,
                PetId = "pet_EmptyPet",
                NamePlateId = "nameplate_NoPlate",
            };
            p.UpdateFromPlayerOutfit(outfit, PlayerMaterial.MaskType.None, false, false);
            p.ToggleName(false);
            p.TogglePet(false);
            SetOrders(p);
        }
        catch (Exception ex) { Logger.Exception(ex, nameof(WinterEffects)); }
    }

    static void Respawn(Crew cr, Vector2 c, float w, float h, bool initial)
    {
        cr.Scale = R(0.35f, 0.6f);
        cr.Pos = initial
            ? new Vector2(R(c.x - w / 2f, c.x + w / 2f), R(c.y - h / 2.5f, c.y + h / 2.5f))
            : new Vector2(c.x - w / 2f - R(1.2f, 4f), R(c.y - h / 2.5f, c.y + h / 2.5f));
        cr.Vel = new Vector2(R(0.35f, 0.8f), R(-0.12f, 0.12f));
        cr.Rot = R(0f, 360f);
        cr.Spin = R(-25f, 25f);
    }

    static void ClearCrew()
    {
        if (crewRoot != null) Object.Destroy(crewRoot);
        crewRoot = null;
        crews.Clear();
        SnowmanScene.Clear();
    }
}
