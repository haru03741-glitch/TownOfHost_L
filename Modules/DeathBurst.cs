using System.Collections.Generic;
using TownOfHostL.Attributes;
using TownOfHostL.Core;
using UnityEngine;

namespace TownOfHostL.Modules;

/// <summary>
/// 死んだ場所に、死因ごとの一瞬の演出 (爆発・狙撃・炎・毒・魔法・血しぶき) を CNO で出す。MOD の無い客にも見える。
/// 死因は死んだ後に書かれることがある (キルの RPC の後で DeathReason を入れる役職がある) ので、少し待ってから読む。
/// 近くで続けて死んだ時 (爆発で何人も巻き込むなど) は 1 つにまとめる。
/// </summary>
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
        public string[] Frames;
        public byte BodyColor;
        public float FrameGap, Life, Shake, Drop;
    }

    // 体の色は Palette.PlayerColors の番号 (体は画面の外にある。出す途中の一瞬に見えても目立たないよう、絵の色に寄せる)
    private const byte Red = 0, Green = 2, Orange = 4, White = 7, Purple = 8, Maroon = 12;

    // 絵は、同じ大きさの記号 (● ◯ ★) を行の高さ 0 の行で重ねて作る (同じ大きさなので真ん中がずれない)。
    // 光る芯・色の玉・広がる輪の順に重ね、コマごとに大きく・淡くして消えていくようにする
    private static string Layers(int size, params string[] layers)
        => $"<size={size}>" + (layers.Length == 1 ? layers[0] : "<line-height=0>" + string.Join("\n", layers) + "</line-height>") + "</size>";
    private static string C(string color, string glyph) => $"<color={color}>{glyph}</color>";

    // 爆発はドット絵: 白い閃光 → 火の玉 → 炎の輪の中に煙 → 煙が散る (W 白・Y 黄・O 橙・R 赤・K 濃い煙・S 薄い煙)。
    // CNO の絵は 600 バイトまでなので、色の多い閃光と火の玉は 7×7 で描く。火の玉は点を大きくして 9×9 の絵と同じ大きさにし、
    // 閃光は点をそのままにして小さく出す (小さい光 → 大きく広がる)
    private static readonly string[][] ExplosionGrids =
    {
        new[] { "...W...", "..YWY..", ".YWWWY.", "WWWWWWW", ".YWWWY.", "..YWY..", "...W..." },
        new[] { "..OOO..", ".OYYYO.", "OYWWWYO", "OYWWWYO", "OYWWWYO", ".OYYYO.", "..OOO.." },
        new[] { "O...R...O", "...OOO...", ".R.....R.", "...KKK...", "O..KKK..O", "...KKK...", ".R.....R.", "...OOO...", "O...R...O" },
        new[] { "S.......S", "....S....", "..S...S..", ".S.S.S.S.", "...SKS...", ".S.S.S.S.", "..S...S..", "....S....", "S.......S" },
    };
    private static readonly bool[] ExplosionStretch = { false, true, false, false };
    private const int ExplosionWidth = 9;
    private static string ExplosionPaint(char c) => c switch { 'W' => "#FFF", 'Y' => "#FD6", 'O' => "#F83", 'R' => "#D21", 'K' => "#555", _ => "#999" };
    private static string[] ExplosionFrames(float size)
    {
        var frames = new string[ExplosionGrids.Length];
        for (int i = 0; i < frames.Length; i++)
        {
            float sz = ExplosionStretch[i] ? size * ExplosionWidth / ExplosionGrids[i].Length : size;
            frames[i] = Core.PixelArt.Build(ExplosionGrids[i], ExplosionPaint, sz.ToString("0.#", System.Globalization.CultureInfo.InvariantCulture));
        }
        return frames;
    }
    // 点の大きさ 1 あたりの 1 点の長さ (マス)。ドット絵は CNO の位置より上に出るので、点の大きさ 1 あたりこれだけ下げて真ん中を合わせる
    private const float PixelUnit = 0.057f, PixelDrop = 0.096f;
    private const float VictimBlastSize = 3f;

    private static readonly Fx Explosion = new()
    {
        Frames = ExplosionFrames(VictimBlastSize),
        BodyColor = Orange, FrameGap = 0.25f, Life = 1.4f, Shake = 0.12f, Drop = VictimBlastSize * PixelDrop,
    };
    private static string SnipedPixels(params string[] rows)
        => Core.PixelArt.Build(rows, c => c switch { 'W' => "#FFF", 'R' => "#E12", _ => "#811" }, "2");

    private static readonly Fx Sniped = new()
    {
        Frames = new[]
        {
            // 撃たれた所: ドット絵で、白い閃光 → 赤く弾ける → 暗い赤の点が散る
            SnipedPixels(".....W.....", "...W.W.W...", "....WWW....", "..WWWWWWW..", "....WWW....", "...W.W.W...", ".....W....."),
            SnipedPixels("R....R....R", "..R.RRR.R..", "...RRWRR...", ".RRRWWWRRR.", "...RRWRR...", "..R.RRR.R..", "R....R....R"),
            SnipedPixels("D.........D", "...D...D...", "..D.....D..", ".....D.....", "..D.....D..", "...D...D...", "D.........D"),
        },
        BodyColor = White, FrameGap = 0.25f, Life = 1.0f, Drop = 2f * PixelDrop,
    };
    private static readonly Fx Flame = new()
    {
        Frames = new[]
        {
            Layers(11, C("#ff401080", "●"), C("#ffe080", "★")),
            Layers(15, C("#ff300090", "●"), C("#ff8a10", "★"), C("#ffe060c0", "◯")),
            Layers(17, C("#ff401050", "◯"), C("#402010b0", "●")),
        },
        BodyColor = Orange, FrameGap = 0.3f, Life = 1.4f, Shake = 0.06f,
    };
    private static readonly Fx Poison = new()
    {
        Frames = new[]
        {
            Layers(11, C("#1f8f3090", "●"), C("#5cf070", "◯")),
            Layers(14, C("#3ccf4e70", "●"), C("#a8ff8090", "◯")),
            Layers(17, C("#8ef06a50", "◯")),
        },
        BodyColor = Green, FrameGap = 0.35f, Life = 1.4f,
    };
    private static readonly Fx Magic = new()
    {
        Frames = new[]
        {
            Layers(12, C("#b45cff80", "●"), C("#f0d0ff", "★")),
            Layers(14, C("#ff9cf0c0", "◯"), C("#b45cff", "★")),
            Layers(10, C("#ff9cf0a0", "★")),
        },
        BodyColor = Purple, FrameGap = 0.3f, Life = 1.2f,
    };
    private static readonly Fx Blood = new()
    {
        Frames = new[]
        {
            Layers(11, C("#ff202060", "◯"), C("#b00000", "●")),
            Layers(12, C("#5c0000c0", "●")),
        },
        BodyColor = Maroon, FrameGap = 0.35f, Life = 1.2f,
    };

    /// <summary>試しに見るための、演出の絵 (0 爆発・1 狙撃・2 炎・3 毒・4 魔法・5 血しぶき)</summary>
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

    /// <summary>ホストで、誰かが死んだ時に呼ぶ (PlayerState.SetDead)。</summary>
    public static void OnDead(byte playerId)
    {
        if (!(Options.DeathBurst?.GetBool() ?? true)) return;
        if (!AmongUsClient.Instance || !AmongUsClient.Instance.AmHost || !GameStates.IsInTask) return;
        var pc = Utils.GetPlayerById(playerId);
        if (pc == null) return;
        pending.Add(new Pending(playerId, pc.transform.position, Time.realtimeSinceStartup));
    }

    // 毎フレーム (ホスト)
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
            if (CnoBurst.Play(p.Position + Vector2.down * fx.Drop, fx.Frames, fx.BodyColor, fx.FrameGap, fx.Life, fx.Shake))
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

    /// <summary>
    /// ホストで、生きている人から血しぶきを出す (毒見役の毒が回った時)。withPoison なら、先に毒の泡を出してから血を出す。
    /// 死んだ時の演出ではないので、近くの演出とはまとめない
    /// </summary>
    public static void Bleed(Vector2 pos, bool withPoison)
    {
        if (!AmongUsClient.Instance || !AmongUsClient.Instance.AmHost || !GameStates.IsInTask) return;
        string[] frames = withPoison ? [.. Poison.Frames, .. Blood.Frames] : Blood.Frames;
        CnoBurst.Play(pos, frames, Maroon, 0.35f, withPoison ? 2.2f : 1.2f, withPoison ? 0.05f : 0f);
    }

    /// <summary>試しに見るための、範囲 radius の爆発の絵と、出す位置のずらし</summary>
    internal static (string[] frames, float drop) BlastFramesFor(float radius)
    {
        float size = Mathf.Clamp(radius * 2f / 9f / PixelUnit, 2.5f, 8f);
        return (ExplosionFrames(size), size * PixelDrop);
    }

    /// <summary>
    /// ホストで、爆弾が爆発した時に呼ぶ (爆弾魔・自爆魔・花火職人・リミッター)。爆心に、範囲 <paramref name="radius"/> の大きさの爆発を出す。
    /// 誰も巻き込まなくても出る。巻き込まれて死んだ人の爆発は、これにまとめる。
    /// </summary>
    public static void Blast(Vector2 center, float radius)
    {
        if (!(Options.DeathBurst?.GetBool() ?? true)) return;
        if (!AmongUsClient.Instance || !AmongUsClient.Instance.AmHost || !GameStates.IsInTask) return;
        // 9 点の幅が範囲の直径になる大きさ
        float size = Mathf.Clamp(radius * 2f / 9f / PixelUnit, 2.5f, 8f);
        if (CnoBurst.Play(center + Vector2.down * (size * PixelDrop), ExplosionFrames(size), Orange, 0.25f, 1.4f, 0.12f))
            recent.Add((center, Time.realtimeSinceStartup, Mathf.Max(MergeDistance, radius + 0.5f)));
    }
}
