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
/// - 波動砲: 向いている側に浮かぶ砲台。本家 (SuperNewRoles) の砲台と同じ、上から見た黒い大砲と 2 つの車輪。
///   砲口はためる光の玉 (<see cref="HadouHoBeam"/> のゲート) に重なる。
/// - ノヴァ: 向いている側に浮かぶ十字の光。ためるほど大きくなり、光の粒が吸い込まれる。
///
/// 組み方は <see cref="VectorArt"/>。どれも 600 バイト (CNO の上限) に収まる。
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

    // 砲台の真ん中の置き場 (体から向いている側へ、上へ)。砲口がビームの門 (前へ 1.5・上へ 0.3) に重なる
    private static readonly Vector2 CannonAt = new(1.5f - CannonMuzzle, 0.3f);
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
        public bool HideFromModded;
    }

    private static readonly Dictionary<byte, Aura> auras = new();

    [Attributes.GameModuleInitializer]
    public static void Init()
    {
        foreach (var a in auras.Values) a.Cno?.Despawn();
        auras.Clear();
    }

    /// <summary>
    /// ホストで、ためを始めた時に呼ぶ (ClientEffects.Charge から)。<paramref name="facingLeft"/> は絵を出す側、
    /// <paramref name="hideFromModded"/> は自前の演出 (ClientEffects) で同じ物を描く人の画面から隠すか
    /// </summary>
    public static void Start(PlayerControl owner, float duration, Style style, bool facingLeft, bool hideFromModded = true)
    {
        if (owner == null || !AmongUsClient.Instance || !AmongUsClient.Instance.AmHost || !GameStates.IsInTask) return;
        Stop(owner);
        var pos = Anchor(owner, style, facingLeft);
        var cno = CustomNetObject.Create(Art(style, 0f, 0, facingLeft), pos, BodyColor);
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
            HideFromModded = hideFromModded,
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
        return (Vector2)owner.transform.position + new Vector2(facingLeft ? -at.x : at.x, at.y);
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
            if (a.HideFromModded && Options.ClientEffects?.GetBool() == true)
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
            // 砲台の絵は変わらない
            if (a.Style == Style.Cannon || now < a.NextFrameAt) continue;
            a.NextFrameAt = now + FrameGap;
            a.Frame = (a.Frame + 1) % 6;
            a.Cno.ChangeSprite(Art(a.Style, Mathf.Clamp01(t / a.Duration), a.Frame, a.FacingLeft));
        }
        if (done == null) return;
        foreach (var id in done)
        {
            auras[id].Cno?.Despawn();
            auras.Remove(id);
        }
    }

    // ---- 絵 ----

    /// <summary>砲台の絵の真ん中から砲口までの長さ</summary>
    internal const float CannonMuzzle = 0.55f;
    private const string Black = "#000", Iron = "#333", Band = "#444";

    /// <summary>ための絵。p はため具合 (0〜1)、frame はコマ (0〜5)</summary>
    internal static string Art(Style style, float p, int frame, bool facingLeft)
        => style == Style.Cannon ? CannonArt(facingLeft, 0f) : StarArt(p, frame);

    /// <summary>砲台。offset は絵の真ん中を、向いている側へどれだけずらすか</summary>
    internal static string CannonArt(bool facingLeft, float offset)
    {
        float dir = facingLeft ? -1f : 1f;
        float X(float x) => dir * (x + offset);
        return new VectorArt()
            // 車輪と、その間の軸
            .Bar(X(-0.07f), 0.43f, 0.5f, 0.09f, Black)
            .Bar(X(-0.07f), -0.43f, 0.5f, 0.09f, Black)
            // 砲身 (後ろは四角、前は丸く細くなる)。黒いふちの上に少し小さい鉄の色を重ねる
            .Bar(X(-0.27f), 0f, 0.54f, 0.52f, Black)
            .Dot(X(0.12f), 0f, 0.52f, Black, 2f)
            .Bar(X(-0.27f), 0f, 0.47f, 0.45f, Iron)
            .Dot(X(0.12f), 0f, 0.45f, Iron, 2.1f)
            // 砲口と、後ろのふた
            .Dot(X(0.52f), 0f, 0.44f, Black, 0.45f)
            .Dot(X(-0.52f), 0f, 0.44f, Black, 0.45f)
            // 車輪をつなぐ帯
            .Glyph('I', X(-0.07f), 0f, 0.14f, 0.88f, Black)
            .Glyph('I', X(-0.07f), 0f, 0.07f, 0.56f, Band)
            .Build();
    }

    private static string StarArt(float p, int frame)
    {
        bool full = p >= 1f;
        float k = 0.45f + 0.55f * p, w = frame % 2 == 1 ? 1.12f : 1f;
        var art = new VectorArt()
            .Dot(0f, 0f, 0.8f * k, "#4AF4")
            .Dot(0f, 0f, 0.5f * k, "#7DF9")
            .Dot(0f, 0f, 0.09f * w, "#8EF", 14f * k)
            .Dot(0f, 0f, 1.25f * k * w, "#8EF", 0.075f)
            .Dot(0f, 0f, 0.05f, "#FFF", 17f * k)
            .Dot(0f, 0f, 0.9f * k, "#FFF", 0.055f)
            .Dot(0f, 0f, 0.24f * k, "#FFF");
        if (full) return art.Build();
        float r = 0.55f - 0.13f * (frame % 3);
        for (int i = 0; i < 3; i++)
        {
            float a = (35f + 120f * i + frame * 25f) * Mathf.Deg2Rad;
            art.Dot(Mathf.Cos(a) * r, Mathf.Sin(a) * r, 0.055f, "#CFF");
        }
        return art.Build();
    }

    [HarmonyPatch(typeof(ModManager), nameof(ModManager.LateUpdate))]
    private static class DrivePatch
    {
        public static void Postfix() => Update();
    }
}
