using System.Collections.Generic;
using System.Globalization;
using System.Text;
using HarmonyLib;
using TownOfHostL.Core.Modes;
using TownOfHostL.Modules;
using TownOfHostL.Modules.Net;
using UnityEngine;

namespace TownOfHostL.Core;

/// <summary>
/// ため (<see cref="ClientEffects.Charge"/>: 波動砲・ノヴァ) を、MOD の無い客にも見えるよう CNO の名前の絵で描く。
///
/// 絵は ■ を 1 つの点にしたドット絵。■ には名前の文字の黒ふちが付くので、点の並んだ昔のゲームのような見た目になる。
/// - 波動砲: 向いている側に浮かぶ砲台 (本家の戦車のように撃ち手の体の色)。砲身の中のエネルギー (ビームの色) が根元から砲口へたまり、たまりきると流れて光る。
///   砲口はビームの出口 (<see cref="HadouHoBeam"/> の門の★) に重なる。
/// - ノヴァ: 向いている側に浮かぶ星。下から光がたまり、たまりきると白と水色で瞬く。
///
/// 組み方は <see cref="PixelArt"/>。どれも 600 バイト (CNO の上限) に収まる。
///
/// 自前の演出 (ClientEffects) が出る設定の時は、MOD を入れた人とホストの画面からは CNO を隠す (同じ物が 2 つ出ないように)。
/// 作るのはホストだけ。絵の切り替えは全 CNO で 0.2 秒に 1 回なので、コマはそれより長くあける。
/// </summary>
[PatchBundle(PatchBundles.Core)]
public static class ChargeAura
{
    public enum Style : byte { Cannon, Star }

    // 名前の書き換えを減らすため 0.3 秒から延ばした (2026-12-12)
    private const float FrameGap = 0.6f;
    private const float FollowStep = 0.08f;
    // 止め忘れた時の上限 (ClientEffects の光と同じ)
    private const float Extra = 12f;
    // 体の色は Palette.PlayerColors の番号。体は画面の外にある
    private const byte BodyColor = 7;

    // 点の大きさ (文字の大きさ) と、点の間隔 (em)。1 点はおよそ 0.09 マス (2026-12-12 実機で測定)
    private const string PixelSize = "1.5";
    // 絵は CNO の位置より少し上に出るので、その分下に置く (2026-12-12 実機で測定)
    private const float Lift = -0.06f;
    // 砲台の真ん中の置き場 (体から向いている側へ、上へ)。砲口がビームの門 (前へ 1.5・上へ 0.3) に重なる
    private static readonly Vector2 CannonAt = new(0.95f, 0.3f);
    private static readonly Vector2 StarAt = new(0.8f, 0.35f);

    private sealed class Aura
    {
        public PlayerControl Owner;
        public CustomNetObject Cno;
        public Style Style;
        public bool FacingLeft;
        public float Duration, StartedAt, NextFrameAt;
        public int Frame;
        public Vector2 Pos;
        public uint Hidden;
        public Colors Colors;
    }

    /// <summary>
    /// 砲台の色。本家 (SuperNewRoles) の波動砲の戦車のように、砲台は撃ち手の体の色で、中にたまるエネルギーはビームの色。
    /// どれも 3 桁の #RGB (バイトを減らす)
    /// </summary>
    internal readonly struct Colors
    {
        public readonly string Body, Rim, Low, High;
        public Colors(Color body, Color energy)
        {
            Body = Hex3(body);
            Rim = Hex3(Color.Lerp(body, Color.black, 0.45f));
            Color.RGBToHSV(energy, out float h, out float s, out _);
            Low = Hex3(Color.HSVToRGB(h, s * 0.75f, 1f));
            High = Hex3(Color.HSVToRGB(h, s * 0.35f, 1f));
        }
        public static readonly Colors Default = new(new Color(0.53f, 0.6f, 0.67f), new Color(0.33f, 0.8f, 1f));
    }

    private static string Hex3(Color c)
    {
        static char D(float x) => "0123456789ABCDEF"[Mathf.Clamp(Mathf.RoundToInt(x * 15f), 0, 15)];
        return $"#{D(c.r)}{D(c.g)}{D(c.b)}";
    }

    private static readonly Dictionary<byte, Aura> auras = new();

    [Attributes.GameModuleInitializer]
    public static void Init()
    {
        foreach (var a in auras.Values) a.Cno?.Despawn();
        auras.Clear();
    }

    /// <summary>ホストで、ためを始めた時に呼ぶ (ClientEffects.Charge から)。<paramref name="facingLeft"/> は絵を出す側、<paramref name="energy"/> はためる光の色</summary>
    public static void Start(PlayerControl owner, float duration, Style style, bool facingLeft, Color energy)
    {
        if (owner == null || !AmongUsClient.Instance || !AmongUsClient.Instance.AmHost || !GameStates.IsInTask) return;
        Stop(owner);
        var pos = Anchor(owner, style, facingLeft);
        var outfit = owner.Data?.DefaultOutfit;
        var body = outfit != null && outfit.ColorId >= 0 && outfit.ColorId < Palette.PlayerColors.Length ? (Color)Palette.PlayerColors[outfit.ColorId] : new Color(0.53f, 0.6f, 0.67f);
        var colors = new Colors(body, energy);
        var cno = CustomNetObject.Create(Art(style, 0f, 0, facingLeft, colors), pos, BodyColor);
        if (cno == null) return;
        auras[owner.PlayerId] = new Aura
        {
            Owner = owner,
            Cno = cno,
            Style = style,
            FacingLeft = facingLeft,
            Duration = Mathf.Max(0.1f, duration),
            StartedAt = Time.realtimeSinceStartup,
            NextFrameAt = Time.realtimeSinceStartup + FrameGap,
            Pos = pos,
            Colors = colors,
        };
    }

    /// <summary>ホストで、ためが終わった・取り消された時に呼ぶ (ClientEffects.ChargeStop から)</summary>
    public static void Stop(PlayerControl owner)
    {
        if (owner == null || !auras.TryGetValue(owner.PlayerId, out var a)) return;
        a.Cno?.Despawn();
        auras.Remove(owner.PlayerId);
    }

    private static Vector2 Anchor(PlayerControl owner, Style style, bool facingLeft)
    {
        var at = style == Style.Cannon ? CannonAt : StarAt;
        return (Vector2)owner.transform.position + new Vector2(facingLeft ? -at.x : at.x, at.y + Lift);
    }

    private static void Update()
    {
        if (auras.Count == 0) return;
        float now = Time.realtimeSinceStartup;
        bool meeting = MeetingHud.Instance || ExileController.Instance;
        List<byte> done = null;
        foreach (var (id, a) in auras)
        {
            float t = now - a.StartedAt;
            if (meeting || a.Cno == null || a.Cno.IsGone || a.Owner == null || a.Owner.Data == null || a.Owner.Data.IsDead || t > a.Duration + Extra)
            {
                (done ??= new()).Add(id);
                continue;
            }
            // 自前の演出で描く人の画面からは隠す
            if (Options.ClientEffects?.GetBool() == true)
            {
                uint netId = a.Cno.NetId;
                if (netId != 0 && netId != a.Hidden && ClientEffects.HideDummy(netId)) a.Hidden = netId;
            }
            var pos = Anchor(a.Owner, a.Style, a.FacingLeft);
            if ((pos - a.Pos).sqrMagnitude > FollowStep * FollowStep)
            {
                a.Pos = pos;
                a.Cno.MoveTo(pos);
            }
            if (now < a.NextFrameAt) continue;
            a.NextFrameAt = now + FrameGap;
            a.Frame = (a.Frame + 1) % 6;
            a.Cno.ChangeSprite(Art(a.Style, Mathf.Clamp01(t / a.Duration), a.Frame, a.FacingLeft, a.Colors));
        }
        if (done == null) return;
        foreach (var id in done)
        {
            auras[id].Cno?.Despawn();
            auras.Remove(id);
        }
    }

    // ---- 絵 ----

    // 点の色 (短い 3 桁の色で書いてバイトを減らす)。. は空き。G・D・O・Y は砲台の色 (体の色・縁・エネルギーの薄い所・濃い所)
    private static string Paint(char c, Colors colors) => c switch
    {
        'G' => colors.Body,
        'D' => colors.Rim,
        'B' => "#334",  // まだたまっていない所
        'O' => colors.Low,
        'Y' => colors.High,
        'W' => "#FFF",
        'C' => "#6DF",  // ノヴァの光
        'L' => "#BEF",
        _ => "#0000",
    };

    // 砲台 (右向き)。e はエネルギーの点 (根元から砲口へ 11 個)、m は砲口の真ん中
    private static readonly string[] Cannon =
    {
        ".GGGG.........",
        "GGGGGG......DD",
        "GGGGGGGGGGGGDD",
        "GeeeeeeeeeeeDm",
        "GGGGGGGGGGGGDD",
        "GGGGGG......DD",
        ".GGGG.........",
    };
    private const int CannonCells = 11;

    // 星
    private static readonly string[] Star =
    {
        "....s....",
        "....s....",
        "...sss...",
        "sssssssss",
        ".sssssss.",
        "..sssss..",
        "..sssss..",
        ".ss...ss.",
        ".s.....s.",
    };

    /// <summary>ための絵。p はため具合 (0〜1)、frame はコマ (0〜5)</summary>
    internal static string Art(Style style, float p, int frame, bool facingLeft) => Art(style, p, frame, facingLeft, Colors.Default);

    internal static string Art(Style style, float p, int frame, bool facingLeft, Colors colors)
        => style == Style.Cannon ? CannonArt(p, frame, facingLeft, colors) : StarArt(p, frame);

    private static string CannonArt(float p, int frame, bool facingLeft, Colors colors)
    {
        bool full = p >= 1f;
        int lit = Mathf.Clamp(Mathf.CeilToInt(p * CannonCells), 0, CannonCells);
        var rows = new string[Cannon.Length];
        for (int r = 0; r < Cannon.Length; r++)
        {
            var row = Cannon[r].ToCharArray();
            int e = 0;
            for (int i = 0; i < row.Length; i++)
            {
                if (row[i] == 'e')
                {
                    char c;
                    // たまりきったら、白い光の帯 (3 点) が砲口へ流れる。色の切り替えを少なくして 600 バイトに収める
                    if (full) c = (e - frame * 2 + CannonCells * 2) % CannonCells is < 3 ? 'W' : 'Y';
                    else if (e >= lit) c = 'B';
                    else if (e == lit - 1 && frame % 2 == 1) c = 'W';               // 先頭は瞬く
                    else c = e < 4 ? 'O' : e < 8 ? 'Y' : 'W';
                    row[i] = c;
                    e++;
                }
                else if (row[i] == 'm') row[i] = full ? (frame % 2 == 0 ? 'W' : 'Y') : lit >= CannonCells - 1 ? 'O' : 'B';
            }
            if (facingLeft) System.Array.Reverse(row);
            rows[r] = new string(row);
        }
        return PixelArt.Build(rows, c => Paint(c, colors), PixelSize);
    }

    private static string StarArt(float p, int frame)
    {
        bool full = p >= 1f;
        int n = Star.Length;
        int litRows = Mathf.Clamp(Mathf.CeilToInt(p * n), 0, n);
        var rows = new string[n];
        for (int r = 0; r < n; r++)
        {
            int fromBottom = n - 1 - r;
            char c = full ? ((r + frame) % 2 == 0 ? 'W' : 'C')                         // たまりきったら瞬く
                : fromBottom >= litRows ? 'B'
                : fromBottom == litRows - 1 ? (frame % 2 == 0 ? 'W' : 'L')            // いちばん上は瞬く
                : 'C';
            rows[r] = Star[r].Replace('s', c);
        }
        return PixelArt.Build(rows, c => Paint(c, Colors.Default), PixelSize);
    }

    [HarmonyPatch(typeof(ModManager), nameof(ModManager.LateUpdate))]
    private static class DrivePatch
    {
        public static void Postfix() => Update();
    }
}
