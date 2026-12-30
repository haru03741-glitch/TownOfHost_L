using System;
using System.Globalization;
using UnityEngine;

namespace TownOfHostL.Core;

public static class RoleFx
{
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

    private const float BombSize = 2f;
    private static string[] bomb;
    private static string[] BombFrames => bomb ??= Frames(BombSize, c => c switch { 'K' => "#222", 'W' => "#FFF", 'Y' => "#FD3", _ => "#E33" },
        new[] { "....Y.", "...K..", ".KKKK.", "KWKKKK", "KKKKKK", ".KKKK." },
        new[] { "...W.W", "....W.", ".RRRR.", "RWRRRR", "RRRRRR", ".RRRR." },
        new[] { "....Y.", "...K..", ".KKKK.", "KWKKKK", "KKKKKK", ".KKKK." });
    public static bool Bomb(Vector2 at, byte onlyTo = byte.MaxValue) => Play(at + new Vector2(0.55f, 0.3f), BombSize, BombFrames, BodyBlack, 0.3f, 1.0f, 0f, onlyTo);

    private const float LightSize = 3f;
    private static string[] light;
    private static string[] LightFrames => light ??= Frames(LightSize, c => c switch { 'W' => "#FFF", 'Y' => "#FE6", _ => "#FFC" },
        new[] { "...Y...", "...Y...", "..YWY..", "YYWWWYY", "..YWY..", "...Y...", "...Y..." },
        new[] { "...YYY...", ".Y.....Y.", ".........", "Y.......Y", "Y...W...Y", "Y.......Y", ".........", ".Y.....Y.", "...YYY..." },
        new[] { "...LLL...", ".L.....L.", ".........", "L.......L", "L.......L", "L.......L", ".........", ".L.....L.", "...LLL..." });
    public static bool Light(Vector2 at) => Play(at, LightSize, LightFrames, BodyYellow, 0.3f, 1.2f);

    private const float AlertSize = 3f;
    private static string[] alert;
    private static string[] AlertFrames => alert ??= Frames(AlertSize, c => c == 'W' ? "#FFF" : "#F33",
        new[] { "..R..", ".RWR.", ".RWR.", "..R..", ".....", "..R.." },
        new[] { "..W..", ".WRW.", ".WRW.", "..W..", ".....", "..W.." });
    public static bool KillAlert(Vector2 at, byte onlyTo) => Play(at, AlertSize, AlertFrames, BodyRed, 0.3f, 1.2f, 0f, onlyTo);

    private const float SplashSize = 2.5f;
    private static string[] splash;
    private static string[] SplashFrames => splash ??= Frames(SplashSize, c => c switch { 'W' => "#DFF", 'B' => "#4AE", _ => "#8CF" },
        new[] { "...B...", ".B.B.B.", "..BWB..", "BBWWWBB", ".BBBBB." },
        new[] { "B.....B", "..B.B..", "B.....B", ".BBBBB.", "BWWWWWB" },
        new[] { ".........", "..LLLLL..", ".L.....L.", "..LLLLL.." });
    public static bool Splash(Vector2 at) => Play(at, SplashSize, SplashFrames, BodyBlue, 0.3f, 1.1f, 0.06f);

    private const float PushSize = 2.5f;
    private static string[] push;
    private static string[] PushFrames => push ??= Frames(PushSize, c => c switch { 'W' => "#FFF", 'Y' => "#FE8", _ => "#B98" },
        new[] { "W..W..W", ".W.W.W.", "..WYW..", "WWYYYWW", "..WYW..", ".W.W.W.", "W..W..W" },
        new[] { "D.....D", "...D...", ".D...D.", "D.....D", ".D...D.", "...D...", "D.....D" });
    public static bool Push(Vector2 at) => Play(at + Vector2.up * 0.3f, PushSize, PushFrames, 7, 0.3f, 0.9f, 0.08f);

    private const float IceSize = 2.4f;
    private static string[] ice;
    private static string[] IceFrames => ice ??= Frames(IceSize, c => c switch { 'W' => "#FFF", 'C' => "#9EF", _ => "#CEF" },
        new[] { "...C...", ".C.C.C.", "..CWC..", "CCWWWCC", "..CWC..", ".C.C.C.", "...C..." },
        new[] { "L..L..L", ".......", "...W...", "L.WWW.L", "...W...", ".......", "L..L..L" });
    public static bool Ice(Vector2 at) => Play(at + Vector2.up * 0.3f, IceSize, IceFrames, BodyBlue, 0.35f, 1.0f, 0.05f);

    private const float ThunderSize = 3f;
    private static string[] thunder;
    private static string[] ThunderFrames => thunder ??= Frames(ThunderSize, c => c switch { 'W' => "#FFF", 'O' => "#E80", _ => "#FD3" },
        new[] { "...YYY", "..YYY.", ".YYY..", "YYYYY.", "..YYY.", ".YYY..", ".YY...", "YY....", "Y....." },
        new[] { "...WWW", "..WWW.", ".WWW..", "WWWWW.", "..WWW.", ".WWW..", ".WW...", "WW....", "WO...." },
        new[] { "......", "......", "......", "......", "......", "......", "O...O.", ".Y.Y..", "O.Y..O" });
    public static bool Thunder(Vector2 at) => Play(at + Vector2.up * 1.2f, ThunderSize, ThunderFrames, BodyYellow, 0.25f, 0.9f, 0.05f);

    private const float ShieldSize = 2.2f;
    private static string[] shield;
    private static string[] ShieldFrames => shield ??= Frames(ShieldSize, c => c switch { 'W' => "#FFF", 'C' => "#6DF", _ => "#ACF" },
        new[] { ".CCCCC.", "CWWWWWC", "CWCCCWC", "CWWWWWC", ".CWWWC.", "..CWC..", "...C..." },
        new[] { ".LLLLL.", "L.....L", "L.....L", "L.....L", ".L...L.", "..L.L..", "...L..." });
    public static bool Shield(Vector2 at, byte onlyTo) => Play(at + Vector2.up * 0.5f, ShieldSize, ShieldFrames, BodyBlue, 0.4f, 1.2f, 0f, onlyTo);
}
