using System;
using System.Globalization;
using UnityEngine;

namespace TownOfHostL.Core;

/// <summary>
/// 役職の小さな演出 (時限爆弾・灯台の光・漂流の水しぶき・灯台守への知らせ)。どれも <see cref="CnoBurst"/> の一発物で、
/// CNO の名前のドット絵 (<see cref="PixelArt"/>) なので MOD を入れていない人にも見える。
/// 一発物は全体で 1 秒に 1 つ・同時に 3 つまで (<see cref="CnoBurst"/> の決まり) なので、出せない時は黙って出さない。
/// </summary>
public static class RoleFx
{
    // 点の大きさ 1 あたり、ドット絵は CNO の位置より上に出る。その分下げて真ん中を合わせる (DeathBurst と同じ値)
    private const float PixelDrop = 0.096f;
    private const byte BodyRed = 0, BodyBlue = 1, BodyYellow = 5, BodyBlack = 6;

    private static string[] Frames(float size, Func<char, string> paint, params string[][] grids)
    {
        var sz = size.ToString("0.#", CultureInfo.InvariantCulture);
        var frames = new string[grids.Length];
        for (int i = 0; i < grids.Length; i++) frames[i] = PixelArt.Build(grids[i], paint, sz);
        return frames;
    }

    private static bool Play(Vector2 at, float size, string[] frames, byte body, float gap, float life, float shake = 0f, byte onlyTo = byte.MaxValue)
        => CnoBurst.Play(at + Vector2.down * (size * PixelDrop), frames, body, gap, life, shake, onlyTo);

    // ---- 時限爆弾 (黒い玉と火花。2 コマ目は赤く光る)
    private const float BombSize = 2f;
    private static string[] bomb;
    private static string[] BombFrames => bomb ??= Frames(BombSize, c => c switch { 'K' => "#222", 'W' => "#FFF", 'Y' => "#FD3", _ => "#E33" },
        new[] { "....Y.", "...K..", ".KKKK.", "KWKKKK", "KKKKKK", ".KKKK." },
        new[] { "...W.W", "....W.", ".RRRR.", "RWRRRR", "RRRRRR", ".RRRR." },
        new[] { "....Y.", "...K..", ".KKKK.", "KWKKKK", "KKKKKK", ".KKKK." });
    /// <summary>時限爆弾を付けた・移った所に、爆弾の絵を出す (onlyTo を決めるとその人にだけ)</summary>
    public static bool Bomb(Vector2 at, byte onlyTo = byte.MaxValue) => Play(at + new Vector2(0.55f, 0.3f), BombSize, BombFrames, BodyBlack, 0.3f, 1.0f, 0f, onlyTo);

    // ---- 灯台の光 (小さな光 → 広がる輪 → 淡い輪)
    private const float LightSize = 3f;
    private static string[] light;
    private static string[] LightFrames => light ??= Frames(LightSize, c => c switch { 'W' => "#FFF", 'Y' => "#FE6", _ => "#FFC" },
        new[] { "...Y...", "...Y...", "..YWY..", "YYWWWYY", "..YWY..", "...Y...", "...Y..." },
        new[] { "...YYY...", ".Y.....Y.", ".........", "Y.......Y", "Y...W...Y", "Y.......Y", ".........", ".Y.....Y.", "...YYY..." },
        new[] { "...LLL...", ".L.....L.", ".........", "L.......L", "L.......L", "L.......L", ".........", ".L.....L.", "...LLL..." });
    /// <summary>灯台守が灯をともした所に、広がる光を出す</summary>
    public static bool Light(Vector2 at) => Play(at, LightSize, LightFrames, BodyYellow, 0.3f, 1.2f);

    // ---- 光の中のキルの知らせ (灯台守にだけ・赤い「!」)
    private const float AlertSize = 3f;
    private static string[] alert;
    private static string[] AlertFrames => alert ??= Frames(AlertSize, c => c == 'W' ? "#FFF" : "#F33",
        new[] { "..R..", ".RWR.", ".RWR.", "..R..", ".....", "..R.." },
        new[] { "..W..", ".WRW.", ".WRW.", "..W..", ".....", "..W.." });
    public static bool KillAlert(Vector2 at, byte onlyTo) => Play(at, AlertSize, AlertFrames, BodyRed, 0.3f, 1.2f, 0f, onlyTo);

    // ---- 水しぶき (漂流者が流された所・流れ着いた所)
    private const float SplashSize = 2.5f;
    private static string[] splash;
    private static string[] SplashFrames => splash ??= Frames(SplashSize, c => c switch { 'W' => "#DFF", 'B' => "#4AE", _ => "#8CF" },
        new[] { "...B...", ".B.B.B.", "..BWB..", "BBWWWBB", ".BBBBB." },
        new[] { "B.....B", "..B.B..", "B.....B", ".BBBBB.", "BWWWWWB" },
        new[] { ".........", "..LLLLL..", ".L.....L.", "..LLLLL.." });
    public static bool Splash(Vector2 at) => Play(at, SplashSize, SplashFrames, BodyBlue, 0.3f, 1.1f, 0.06f);

    // ---- 突き飛ばし (プッシャー: 白い衝撃の星 → 砂ぼこり)
    private const float PushSize = 2.5f;
    private static string[] push;
    private static string[] PushFrames => push ??= Frames(PushSize, c => c switch { 'W' => "#FFF", 'Y' => "#FE8", _ => "#B98" },
        new[] { "W..W..W", ".W.W.W.", "..WYW..", "WWYYYWW", "..WYW..", ".W.W.W.", "W..W..W" },
        new[] { "D.....D", "...D...", ".D...D.", "D.....D", ".D...D.", "...D...", "D.....D" });
    public static bool Push(Vector2 at) => Play(at + Vector2.up * 0.3f, PushSize, PushFrames, 7, 0.3f, 0.9f, 0.08f);

    // ---- 氷 (ペンギンが連れ去った所: 雪の結晶が光って散る)
    private const float IceSize = 2.4f;
    private static string[] ice;
    private static string[] IceFrames => ice ??= Frames(IceSize, c => c switch { 'W' => "#FFF", 'C' => "#9EF", _ => "#CEF" },
        new[] { "...C...", ".C.C.C.", "..CWC..", "CCWWWCC", "..CWC..", ".C.C.C.", "...C..." },
        new[] { "L..L..L", ".......", "...W...", "L.WWW.L", "...W...", ".......", "L..L..L" });
    public static bool Ice(Vector2 at) => Play(at + Vector2.up * 0.3f, IceSize, IceFrames, BodyBlue, 0.35f, 1.0f, 0.05f);

    // ---- 守られた (キルが守りで止まった時。守られた人にだけ・水色の盾が光る)
    private const float ShieldSize = 2.2f;
    private static string[] shield;
    private static string[] ShieldFrames => shield ??= Frames(ShieldSize, c => c switch { 'W' => "#FFF", 'C' => "#6DF", _ => "#ACF" },
        new[] { ".CCCCC.", "CWWWWWC", "CWCCCWC", "CWWWWWC", ".CWWWC.", "..CWC..", "...C..." },
        new[] { ".LLLLL.", "L.....L", "L.....L", "L.....L", ".L...L.", "..L.L..", "...L..." });
    public static bool Shield(Vector2 at, byte onlyTo) => Play(at + Vector2.up * 0.5f, ShieldSize, ShieldFrames, BodyBlue, 0.4f, 1.2f, 0f, onlyTo);
}
