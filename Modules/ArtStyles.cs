using System.Collections.Generic;
using TownOfHostL.Core;
using TownOfHostL.Roles.Core;
using UnityEngine;

namespace TownOfHostL.Modules;

public static class ArtStyles
{
    public enum HadouHoStyle { Cannon, Star }
    public enum NovaStyle { Cannon, Star }
    public enum SniperStyle { Rifle, Star, Arrow }
    public enum PortalStyle { Swirl, Star, Ring }
    public enum DeathStyle { Smooth, Star, Ripple }
    public enum MarkStyle { Badge, Star }

    private const string Color = "#ffd84d";
    private static readonly string[] CannonLooks = { "ArtStyle.Cannon", "ArtStyle.Star" }, PortalLooks = { "ArtStyle.Swirl", "ArtStyle.Star", "ArtStyle.Ring" },
        MarkLooks = { "ArtStyle.Badge", "ArtStyle.Star" };
    private static readonly Dictionary<CustomRoles, OptionItem> looks = new();
    private static OptionItem death;

    private static int LookOf(CustomRoles role) => looks.TryGetValue(role, out var o) ? o.GetValue() : 0;

    public static HadouHoStyle HadouHo => HadouHoOf(CustomRoles.HadouHo);
    public static HadouHoStyle HadouHoOf(CustomRoles role) => (HadouHoStyle)LookOf(role);
    public static NovaStyle Nova => (NovaStyle)LookOf(CustomRoles.Nova);
    public static SniperStyle Sniper => (SniperStyle)LookOf(CustomRoles.Sniper);
    public static PortalStyle Portal(CustomRoles role) => (PortalStyle)LookOf(role);
    public static MarkStyle Mark(CustomRoles role) => (MarkStyle)LookOf(role == CustomRoles.RaccoonChild ? CustomRoles.RaccoonParent : role);
    public static DeathStyle Death => (DeathStyle)(death?.GetValue() ?? 0);

    public static void AddHadouHo(SimpleRoleInfo info) => Add(info, "ArtStyle.HadouHo", CannonLooks);
    public static void AddNova(SimpleRoleInfo info) => Add(info, "ArtStyle.Nova", CannonLooks);
    public static void AddSniper(SimpleRoleInfo info) => Add(info, "ArtStyle.Sniper", "ArtStyle.Rifle", "ArtStyle.Star", "ArtStyle.Arrow");
    public static void AddPortal(SimpleRoleInfo info) => Add(info, "ArtStyle.Portal", PortalLooks);
    public static void AddMark(SimpleRoleInfo info) => Add(info, "ArtStyle.Mark", MarkLooks);

    private static void Add(SimpleRoleInfo info, string name, params string[] styles)
        => looks[info.RoleName] = StringOptionItem.Create(info, name, styles, 0, false).SetOldKey(name).SetColorcode(Color);

    public static void SetupHidePortal(CustomRoles role)
        => looks[role] = StringOptionItem.Create("ArtStyle.Portal", PortalLooks, 0, TabGroup.ModMainSettings, false).SetParent(Options.CustomRoleSpawnChances[role])
            .SetOldKey("ArtStyle.Portal").SetColorcode(Color).SetGameMode(CustomGameMode.VanillaHideAndSeek);

    public static void SetupDeath(OptionItem parent)
        => death = StringOptionItem.Create("ArtStyle.Death", new[] { "ArtStyle.Smooth", "ArtStyle.Star", "ArtStyle.Ripple" }, 0, TabGroup.ModMainSettings, false)
            .SetParent(parent).SetOldKey("ArtStyle.Death").SetColorcode(Color);

    public static VectorArt BigStar(this VectorArt art, float x, float y, float size, string color, string inner = "#FFF")
        => art.Star(x, y, size, color).Star(x, y, size * 0.5f, inner);

    public static VectorArt Hoop(this VectorArt art, float width, float height, string color) => art.Glyph('°', 0f, 0f, width, height, color);

    public static string PortalArt(string dark, string main, string light, CustomRoles role = CustomRoles.EvilLinker) => Portal(role) switch
    {
        PortalStyle.Star => new VectorArt().Dot(0f, 0f, 1.3f, main + "3", 0.8f).Star(0f, 0f, 1.15f, dark).Star(0f, 0f, 0.95f, main)
            .Star(0f, 0f, 0.55f, light).Star(0f, 0f, 0.22f, "#FFF")
            .Star(-0.5f, 0.45f, 0.24f, light).Star(0.52f, 0.36f, 0.18f, light).Star(0.4f, -0.5f, 0.24f, light).Star(-0.46f, -0.42f, 0.18f, light).Build(),
        PortalStyle.Ring => new VectorArt().Dot(0f, 0f, 1.2f, main + "4", 0.72f)
            .Hoop(0.9f, 1.25f, dark).Hoop(0.8f, 1.12f, main).Hoop(0.56f, 0.78f, light).Hoop(0.3f, 0.42f, "#FFF").Build(),
        _ => VectorArt.Portal(dark, main, light),
    };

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
