using System.Collections.Generic;
using TownOfHostL.Attributes;
using TownOfHostL.Core;
using UnityEngine;

namespace TownOfHostL.Modules;

public static class DeathBurst
{
    private const float ReasonDelay = 0.15f;
    private const float MergeDistance = 2.5f, MergeTime = 1.5f;

    private readonly struct Pending
    {
        public readonly byte PlayerId;
        public readonly Vector2 Position;
        public readonly float At;
        public Pending(byte playerId, Vector2 position, float at) { PlayerId = playerId; Position = position; At = at; }
    }

    private sealed class Fx
    {
        private string[] frames;
        public string Main, Light;
        public float Size = 0.75f;
        public string[] Frames { get => ArtStyles.Death == ArtStyles.DeathStyle.Smooth ? frames : ArtStyles.BurstFrames(Main, Light, Size); init => frames = value; }
        public byte BodyColor;
        public float FrameGap, Life, Shake;
    }

    private const byte Red = 0, Green = 2, Orange = 4, White = 7, Purple = 8, Maroon = 12;

    private static Core.VectorArt Dots(this Core.VectorArt art, string color, float spread, float size, params (float x, float y, float d)[] dots)
    {
        foreach (var (x, y, d) in dots) art.Dot(x * spread, y * spread, d * size, color);
        return art;
    }

    private static string[] ExplosionFrames(float r) => new[]
    {
        new Core.VectorArt().Dot(0f, 0f, 1.1f * r, "#FD66").Dot(0f, 0f, 0.8f * r, "#FD6").Dot(0f, 0f, 0.5f * r, "#FFF")
            .Dot(0f, 0f, 0.1f * r, "#FFF", 20f).Dot(0f, 0f, 1.9f * r, "#FFF", 0.05f).Build(),
        new Core.VectorArt().Dots("#F62", r, r, (0f, 0.47f, 0.95f), (0.45f, 0.22f, 0.86f), (0.43f, -0.24f, 0.95f), (0f, -0.45f, 0.86f), (-0.43f, -0.22f, 0.95f), (-0.45f, 0.24f, 0.86f))
            .Dot(0f, 0f, 1.45f * r, "#FA3").Dot(0f, 0f, 1.05f * r, "#FE7").Dot(0.05f * r, 0.05f * r, 0.6f * r, "#FFF").Build(),
        new Core.VectorArt().Dots("#444", r, r, (-0.5f, -0.28f, 0.95f), (0.55f, -0.3f, 0.8f), (-0.62f, 0.3f, 0.7f), (0.62f, 0.32f, 0.95f), (0.02f, 0.68f, 1.05f))
            .Dots("#665", r, r, (-0.2f, 0.1f, 1.05f), (0.3f, -0.05f, 0.95f))
            .Dot(0.05f * r, 0f, 0.75f * r, "#F72").Dot(0f, 0.02f * r, 0.4f * r, "#FC5").Build(),
        new Core.VectorArt().Dots("#6669", r, r, (0f, 0.9f, 0.5f), (0.78f, 0.5f, 0.45f), (0.75f, -0.32f, 0.5f), (0f, -0.68f, 0.45f), (-0.75f, -0.3f, 0.5f), (-0.78f, 0.5f, 0.45f))
            .Dot(-0.1f * r, 0.1f * r, 0.7f * r, "#7776").Dot(0.3f * r, 0.2f * r, 0.4f * r, "#8886").Build(),
    };
    private const float VictimBlastSize = 0.75f;

    private static readonly Fx Explosion = new()
    {
        Frames = ExplosionFrames(VictimBlastSize),
        Main = "#F62", Light = "#FE7", BodyColor = Orange, FrameGap = 0.25f, Life = 1.4f, Shake = 0.12f,
    };
    private static readonly Fx Sniped = new()
    {
        Frames = new[]
        {
            new Core.VectorArt().Dot(0f, 0f, 1f, "#F448").Dot(0f, 0f, 0.13f, "#FFF", 13f).Dot(0f, 0f, 1.3f, "#FFF", 0.08f).Dot(0f, 0f, 0.42f, "#FFF").Build(),
            Core.VectorArt.Splat("#D12", "#F87").Build(),
            Core.VectorArt.Splat("#811C", null, 1.2f).Build(),
        },
        Main = "#D12", Light = "#F87", BodyColor = White, FrameGap = 0.25f, Life = 1.0f,
    };
    private static string Fire(float s)
    {
        var art = new Core.VectorArt();
        void Tongues(string color, float k, float down)
        {
            foreach (var (x, y, d, w) in new[] { (-0.27f, 0.12f, 0.75f, 0.42f), (0.28f, 0.2f, 0.85f, 0.4f), (0f, 0.36f, 1.2f, 0.42f) })
                art.Dot(x * s * k, y * s * k - down, d * s * k, color, w);
        }
        Tongues("#D21", 1f, 0f);
        art.Dot(0f, -0.14f * s, 0.62f * s, "#D21", 1.25f);
        Tongues("#F82", 0.7f, 0.06f);
        return art.Dot(0f, -0.04f * s, 0.55f * s, "#FD5", 0.5f).Build();
    }
    private static readonly Fx Flame = new()
    {
        Frames = new[]
        {
            Fire(0.8f), Fire(1.1f),
            new Core.VectorArt().Dots("#4338", 1f, 1f, (0f, 0.1f, 0.7f), (-0.35f, 0.55f, 0.35f), (0.3f, 0.75f, 0.4f), (0f, 1.1f, 0.25f))
                .Dot(0f, -0.1f, 0.6f, "#D21A", 0.5f).Dot(0f, -0.16f, 0.34f, "#F82", 0.5f).Build(),
        },
        Main = "#D21", Light = "#FD5", BodyColor = Orange, FrameGap = 0.3f, Life = 1.4f, Shake = 0.06f,
    };
    private static string Bubbles(string rim, string fill, params (float x, float y, float d)[] dots)
    {
        var art = new Core.VectorArt().Dots(rim, 1f, 1f, dots).Dots(fill, 1f, 0.84f, dots);
        for (int i = 0; i < dots.Length && i < 3; i++)
        {
            var (x, y, d) = dots[i];
            art.Dot(x - d * 0.2f, y + d * 0.2f, d * 0.22f, "#CFA");
        }
        return art.Build();
    }
    private static readonly Fx Poison = new()
    {
        Frames = new[]
        {
            Bubbles("#163", "#3A4", (0f, 0f, 0.7f), (-0.4f, 0.25f, 0.3f), (0.35f, 0.35f, 0.24f)),
            Bubbles("#163", "#3A4", (-0.1f, 0.05f, 0.85f), (0.45f, 0.3f, 0.42f), (-0.5f, 0.45f, 0.3f), (0.1f, 0.68f, 0.24f)),
            Bubbles("#1639", "#3A49", (-0.35f, 0.4f, 0.34f), (0.3f, 0.55f, 0.44f), (0f, 0.95f, 0.22f), (0.55f, 0.1f, 0.2f)),
        },
        Main = "#3A4", Light = "#CFA", BodyColor = Green, FrameGap = 0.35f, Life = 1.4f,
    };
    private static string Sparkle(float k, float spread, bool halo)
    {
        var art = new Core.VectorArt();
        if (halo) art.Dot(0f, 0f, 1.3f * k, "#94F4").Dot(0f, 0f, 0.85f * k, "#A5F8");
        return art.Dot(0f, 0f, 0.11f, "#FCF", 15f * k).Dot(0f, 0f, 1.6f * k, "#FCF", 0.07f).Dot(0f, 0f, 0.3f * k, "#FFF")
            .Dots("#FAF", spread, 1f, (0.5f, 0.42f, 0.2f), (-0.55f, 0.3f, 0.15f), (0.38f, -0.5f, 0.15f), (-0.42f, -0.45f, 0.2f)).Build();
    }
    private static readonly Fx Magic = new()
    {
        Frames = new[] { Sparkle(0.7f, 0.7f, true), Sparkle(1f, 1f, true), Sparkle(0.75f, 1.25f, false) },
        Main = "#A5F", Light = "#FCF", BodyColor = Purple, FrameGap = 0.3f, Life = 1.2f,
    };
    private static readonly Fx Blood = new()
    {
        Frames = new[] { Core.VectorArt.Splat("#A11", "#E44").Build(), Core.VectorArt.Splat("#711C", null, 1.2f).Build() },
        Main = "#A11", Light = "#E44", BodyColor = Maroon, FrameGap = 0.35f, Life = 1.2f,
    };

    internal static string[] FramesOf(int kind) => (kind switch { 0 => Explosion, 1 => Sniped, 2 => Flame, 3 => Poison, 4 => Magic, _ => Blood }).Frames;

    private static readonly List<Pending> pending = new();
    private static readonly List<(Vector2 pos, float at, float range)> recent = new();

    [GameModuleInitializer]
    public static void Init()
    {
        pending.Clear();
        recent.Clear();
    }

    private static Fx FxOf(CustomDeathReason reason) => reason switch
    {
        CustomDeathReason.Bombed or CustomDeathReason.IgnitionBombed => Explosion,
        CustomDeathReason.Sniped or CustomDeathReason.Shot => Sniped,
        CustomDeathReason.Torched => Flame,
        CustomDeathReason.Poisoned or CustomDeathReason.Poisoning or CustomDeathReason.Infected => Poison,
        CustomDeathReason.Spell or CustomDeathReason.Magic or CustomDeathReason.MagicC or CustomDeathReason.Grim => Magic,
        CustomDeathReason.Bite or CustomDeathReason.Revenge or CustomDeathReason.Counter or CustomDeathReason.CounterAttack
            or CustomDeathReason.Retaliation => Blood,
        _ => null,
    };

    public static void OnDead(byte playerId)
    {
        if (!(Options.DeathBurst?.GetBool() ?? true)) return;
        if (!AmongUsClient.Instance || !AmongUsClient.Instance.AmHost || !GameStates.IsInTask) return;
        var pc = Utils.GetPlayerById(playerId);
        if (pc == null) return;
        pending.Add(new Pending(playerId, pc.transform.position, Time.realtimeSinceStartup));
    }

    public static void Tick()
    {
        if (pending.Count == 0) return;
        float now = Time.realtimeSinceStartup;
        for (int i = pending.Count - 1; i >= 0; i--)
        {
            var p = pending[i];
            if (now - p.At < ReasonDelay) continue;
            pending.RemoveAt(i);
            if (!GameStates.IsInTask) continue;
            var fx = FxOf(PlayerState.GetByPlayerId(p.PlayerId)?.DeathReason ?? CustomDeathReason.etc);
            if (fx == null || IsMerged(p.Position, now)) continue;
            if (CnoBurst.Play(p.Position, fx.Frames, fx.BodyColor, fx.FrameGap, fx.Life, fx.Shake))
                recent.Add((p.Position, now, MergeDistance));
        }
    }

    private static bool IsMerged(Vector2 pos, float now)
    {
        recent.RemoveAll(r => now - r.at > MergeTime);
        foreach (var r in recent)
            if ((r.pos - pos).sqrMagnitude < r.range * r.range) return true;
        return false;
    }

    public static void Bleed(Vector2 pos, bool withPoison)
    {
        if (!AmongUsClient.Instance || !AmongUsClient.Instance.AmHost || !GameStates.IsInTask) return;
        string[] frames = withPoison ? [.. Poison.Frames, .. Blood.Frames] : Blood.Frames;
        CnoBurst.Play(pos, frames, Maroon, 0.35f, withPoison ? 2.2f : 1.2f, withPoison ? 0.05f : 0f);
    }

    private static float BlastSize(float radius) => Mathf.Clamp(radius / 1.1f, 0.6f, 2.2f);

    private static string[] BlastFrames(float radius) => ArtStyles.Death == ArtStyles.DeathStyle.Smooth
        ? ExplosionFrames(BlastSize(radius)) : ArtStyles.BurstFrames(Explosion.Main, Explosion.Light, BlastSize(radius));

    internal static (string[] frames, float drop) BlastFramesFor(float radius) => (BlastFrames(radius), 0f);

    public static void Blast(Vector2 center, float radius)
    {
        if (!(Options.DeathBurst?.GetBool() ?? true)) return;
        if (!AmongUsClient.Instance || !AmongUsClient.Instance.AmHost || !GameStates.IsInTask) return;
        if (CnoBurst.Play(center, BlastFrames(radius), Orange, 0.25f, 1.4f, 0.12f))
            recent.Add((center, Time.realtimeSinceStartup, Mathf.Max(MergeDistance, radius + 0.5f)));
    }
}
