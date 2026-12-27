using System.Collections.Generic;
using System.Globalization;
using System.Text;
using HarmonyLib;
using TownOfHostL.Core.Modes;
using TownOfHostL.Modules;
using TownOfHostL.Modules.Net;
using UnityEngine;

namespace TownOfHostL.Core;

/// - 波動砲: 向いている側に浮かぶ砲台。本家 (SuperNewRoles) の砲台と同じ、上から見た黒い大砲と 2 つの車輪。
[PatchBundle(PatchBundles.Core)]
public static class ChargeAura
{
    public enum Style : byte { Cannon, Star }

    private const float FrameGap = 0.6f;
    private const float FollowStep = 0.08f;
    private const float Extra = 12f;
    private const byte BodyColor = 7;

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

    internal const float CannonMuzzle = 0.55f;
    private const string Black = "#000", Iron = "#333", Band = "#444";

    internal static string Art(Style style, float p, int frame, bool facingLeft)
        => style == Style.Cannon ? CannonArt(facingLeft, 0f) : StarArt(p, frame);

    internal static string CannonArt(bool facingLeft, float offset)
    {
        float dir = facingLeft ? -1f : 1f;
        float X(float x) => dir * (x + offset);
        return new VectorArt()
            .Bar(X(-0.07f), 0.43f, 0.5f, 0.09f, Black)
            .Bar(X(-0.07f), -0.43f, 0.5f, 0.09f, Black)
            .Bar(X(-0.27f), 0f, 0.54f, 0.52f, Black)
            .Dot(X(0.12f), 0f, 0.52f, Black, 2f)
            .Bar(X(-0.27f), 0f, 0.47f, 0.45f, Iron)
            .Dot(X(0.12f), 0f, 0.45f, Iron, 2.1f)
            .Dot(X(0.52f), 0f, 0.44f, Black, 0.45f)
            .Dot(X(-0.52f), 0f, 0.44f, Black, 0.45f)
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
