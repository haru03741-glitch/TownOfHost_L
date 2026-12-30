using System;
using System.Collections.Generic;
using System.Linq;
using AmongUs.GameOptions;
using TownOfHostL.Roles.AddOns;
using TownOfHostL.Roles.Core;

namespace TownOfHostL.Modules;

public sealed class Tuning
{
    private static readonly float[] Rates = { 1f, 0.25f, 0.5f, 0.75f, 1.25f, 1.5f, 2f, 3f };
    private static readonly string[] RateNames = { "Craft.Keep", "CraftRate.025", "CraftRate.05", "CraftRate.075", "CraftRate.125", "CraftRate.15", "CraftRate.2", "CraftRate.3" };
    private readonly OptionItem speed, vision, kill, killSeconds, ability, votes, vent, noReport;

    public Tuning(OptionItem parent, string key, TabGroup tab, bool brief = false)
    {
        OptionItem Rate(string name) => Craft.Choice(name, RateNames, 0, parent, key + name, tab);
        speed = Rate("CraftSpeed");
        vision = Rate("CraftVision");
        if (!brief)
        {
        kill = Rate("CraftKillRate");
        killSeconds = Craft.Number("CraftKillSeconds", 0, 120, 0, parent, key + "CraftKillSeconds", tab).SetValueFormat(OptionFormat.Seconds);
        ability = Rate("CraftAbilityRate");
        }
        votes = Craft.Number("CraftVotes", 0, 10, 0, parent, key + "CraftVotes", tab).SetValueFormat(OptionFormat.Votes);
        if (!brief) vent = Craft.Choice("CraftVent", new[] { "Craft.Keep", "Craft.CanVent", "Craft.CannotVent" }, 0, parent, key + "CraftVent", tab);
        noReport = Craft.Toggle("CraftNoReport", false, parent, key + "CraftNoReport", tab);
    }

    private static float Of(OptionItem o) => o == null ? 1f : Rates[Math.Clamp(o.GetValue(), 0, Rates.Length - 1)];

    private static IEnumerable<Tuning> For(PlayerControl pc)
    {
        if (!pc) yield break;
        if (RoleCopies.TuningOf(pc) is { } copy) yield return copy;
        if (CraftRoles.TuningOf(pc) is { } own) yield return own;
        if (CraftAddOns.Anyone)
            foreach (var t in CraftAddOns.On(pc)) yield return t;
    }

    public void Start(byte id, string key)
    {
        if (Of(speed) != 1f) PlayerSpeed.Multiply(id, key, Of(speed));
    }

    public static void AdjustKillCooldown(PlayerControl pc)
    {
        foreach (var t in For(pc))
        {
            if (!Main.AllPlayerKillCooldown.TryGetValue(pc.PlayerId, out float now)) return;
            Main.AllPlayerKillCooldown[pc.PlayerId] = (t.killSeconds?.GetInt() is > 0 and var s ? s : now) * Of(t.kill);
        }
    }

    public static void ApplyGameOptions(PlayerControl pc, IGameOptions opt)
    {
        foreach (var t in For(pc))
        {
            if (Of(t.vision) is var v && v != 1f)
            {
                opt.SetFloat(FloatOptionNames.CrewLightMod, Math.Min(5f, opt.GetFloat(FloatOptionNames.CrewLightMod) * v));
                opt.SetFloat(FloatOptionNames.ImpostorLightMod, Math.Min(5f, opt.GetFloat(FloatOptionNames.ImpostorLightMod) * v));
            }
            if (Of(t.ability) is var a && a != 1f)
            {
                AURoleOptions.ShapeshifterCooldown *= a;
                AURoleOptions.PhantomCooldown *= a;
                AURoleOptions.EngineerCooldown *= a;
                AURoleOptions.ScientistCooldown *= a;
                AURoleOptions.TrackerCooldown *= a;
            }
        }
    }

    public static int Votes(PlayerControl pc, int votes)
    {
        foreach (var t in For(pc)) votes += t.votes.GetInt();
        return votes;
    }

    public static bool? Vent(PlayerControl pc)
    {
        bool? can = null;
        foreach (var t in For(pc))
            if (t.vent?.GetValue() is > 0 and var v) can = v == 1 && can != false;
        return can;
    }

    public static bool BlocksReport(PlayerControl pc) => For(pc).Any(t => t.noReport.GetBool());
}
