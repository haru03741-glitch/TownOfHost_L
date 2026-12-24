using TownOfHostL.Core;
using UnityEngine;

namespace TownOfHostL.Modules;

/// <summary>
/// 名前の絵 (CNO) で見せている役職の見た目を、設定で選ぶ。どれも 0 が元の見た目で、当たる所や時間は見た目では変わらない。
/// 元の見た目より細い絵でも、当たる所がどこまでかは分かるように薄い帯を敷く。
/// </summary>
public static class ArtStyles
{
    public enum HadouHoStyle { Cannon, Star }
    public enum NovaStyle { Cannon, Star }
    public enum SniperStyle { Rifle, Star, Arrow }
    public enum PortalStyle { Swirl, Star, Ring }
    public enum DeathStyle { Smooth, Star, Ripple }
    public enum MarkStyle { Badge, Star }

    private static OptionItem hadouHo, nova, sniper, portal, death, mark;

    public static HadouHoStyle HadouHo => (HadouHoStyle)(hadouHo?.GetValue() ?? 0);
    public static NovaStyle Nova => (NovaStyle)(nova?.GetValue() ?? 0);
    public static SniperStyle Sniper => (SniperStyle)(sniper?.GetValue() ?? 0);
    public static PortalStyle Portal => (PortalStyle)(portal?.GetValue() ?? 0);
    public static DeathStyle Death => (DeathStyle)(death?.GetValue() ?? 0);
    public static MarkStyle Mark => (MarkStyle)(mark?.GetValue() ?? 0);

    public static void SetupOptions()
    {
        TextOptionItem.Create("Head.ArtStyle", TabGroup.ModMainSettings).SetColorcode("#ffd84d").SetGameMode(CustomGameMode.All);
        hadouHo = Make("ArtStyle.HadouHo", "HadouHo", "ArtStyle.HamoStar");
        nova = Make("ArtStyle.Nova", "Nova", "ArtStyle.HamoStar");
        sniper = Make("ArtStyle.Sniper", "ArtStyle.Rifle", "ArtStyle.Star", "ArtStyle.Arrow");
        portal = Make("ArtStyle.Portal", "ArtStyle.Swirl", "ArtStyle.Star", "ArtStyle.Ring");
        death = Make("ArtStyle.Death", "ArtStyle.Smooth", "ArtStyle.Star", "ArtStyle.Ripple");
        mark = Make("ArtStyle.Mark", "ArtStyle.Badge", "ArtStyle.Star");
        portal.SetGameMode(CustomGameMode.All);
    }

    private static OptionItem Make(string name, params string[] styles)
        => StringOptionItem.Create(name, styles, 0, TabGroup.ModMainSettings, false).SetColorcode("#ffd84d");

    /// <summary>白い星を中に入れた星</summary>
    public static VectorArt BigStar(this VectorArt art, float x, float y, float size, string color, string inner = "#FFF")
        => art.Star(x, y, size, color).Star(x, y, size * 0.5f, inner);

    /// <summary>輪</summary>
    public static VectorArt Hoop(this VectorArt art, float width, float height, string color) => art.Glyph('°', 0f, 0f, width, height, color);

    /// <summary>ポータルの絵。色は濃い・ふつう・明るいの順 (#RGB)</summary>
    public static string PortalArt(string dark, string main, string light) => Portal switch
    {
        PortalStyle.Star => new VectorArt().Dot(0f, 0f, 1.3f, main + "3", 0.8f).Star(0f, 0f, 1.15f, dark).Star(0f, 0f, 0.95f, main)
            .Star(0f, 0f, 0.55f, light).Star(0f, 0f, 0.22f, "#FFF")
            .Star(-0.5f, 0.45f, 0.24f, light).Star(0.52f, 0.36f, 0.18f, light).Star(0.4f, -0.5f, 0.24f, light).Star(-0.46f, -0.42f, 0.18f, light).Build(),
        PortalStyle.Ring => new VectorArt().Dot(0f, 0f, 1.2f, main + "4", 0.72f)
            .Hoop(0.9f, 1.25f, dark).Hoop(0.8f, 1.12f, main).Hoop(0.56f, 0.78f, light).Hoop(0.3f, 0.42f, "#FFF").Build(),
        _ => VectorArt.Portal(dark, main, light),
    };

    /// <summary>死んだ所の演出のコマ。<paramref name="r"/> は大きさ (1 で半径およそ 1.1 マス)</summary>
    public static string[] BurstFrames(string main, string light, float r)
    {
        if (Death == DeathStyle.Star)
        {
            string Scatter(float spread, float size, string a, string b)
            {
                var art = new VectorArt();
                for (int i = 0; i < 8; i++)
                {
                    float rad = (22f + 45f * i) * Mathf.Deg2Rad, at = spread * r * (i % 2 == 0 ? 1f : 0.72f);
                    art.Star(Mathf.Cos(rad) * at, Mathf.Sin(rad) * at, size * r * (i % 2 == 0 ? 1f : 0.75f), i % 2 == 0 ? a : b);
                }
                return art.Build();
            }
            return new[]
            {
                new VectorArt().Dot(0f, 0f, 1.5f * r, light + "5").BigStar(0f, 0f, 1.3f * r, main).Build(),
                Scatter(0.62f, 0.55f, main, light),
                Scatter(1f, 0.38f, main + "9", light + "9"),
            };
        }
        string Ripple(float size, string outer, string inner)
            => new VectorArt().Dot(0f, 0f, size * r, main + "2").Hoop(size * r, size * r, outer).Hoop(size * r * 0.62f, size * r * 0.62f, inner).Build();
        return new[]
        {
            new VectorArt().Dot(0f, 0f, 0.9f * r, light + "6").Dot(0f, 0f, 0.5f * r, "#FFF").Hoop(0.9f * r, 0.9f * r, main).Build(),
            Ripple(1.5f, main, light),
            Ripple(2.1f, main + "8", light + "8"),
        };
    }
}
