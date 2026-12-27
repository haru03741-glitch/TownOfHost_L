using System;
using System.Collections.Generic;
using System.Linq;
using AmongUs.GameOptions;
using TownOfHostL.Attributes;
using TownOfHostL.Roles.Core;
using UnityEngine;

namespace TownOfHostL.Modules;

public static class RuleEffects
{
    private sealed class Effect
    {
        public string Key, Do;
        public float Number, Left;
    }

    private static readonly Dictionary<byte, List<Effect>> effects = new();

    [GameModuleInitializer]
    public static void Init() => effects.Clear();

    public static bool Any => effects.Count > 0;

    public static bool Has(PlayerControl pc, string what)
        => effects.Count > 0 && pc && effects.TryGetValue(pc.PlayerId, out var list) && list.Exists(e => e.Do == what);

    private static float Rate(byte id, string what)
    {
        float rate = 1f;
        if (effects.TryGetValue(id, out var list)) foreach (var e in list) if (e.Do == what) rate *= e.Number;
        return rate;
    }

    public static void Set(byte id, string key, string what, float number, float seconds)
    {
        if (!effects.TryGetValue(id, out var list)) effects[id] = list = new();
        float left = seconds > 0f && seconds < 9999f ? seconds : -1f;
        var old = list.Find(e => e.Key == key);
        if (old != null && old.Do == what && old.Number == number) { old.Left = left; return; }
        if (old != null) list.Remove(old);
        list.Add(new Effect { Key = key, Do = what, Number = number, Left = left });
        Apply(id, key, what, number, true);
    }

    public static bool Has(byte id, string key) => effects.TryGetValue(id, out var list) && list.Exists(e => e.Key == key);

    public static void Remove(byte id, string key)
    {
        if (!effects.TryGetValue(id, out var list)) return;
        foreach (var e in list.Where(e => e.Key == key).ToArray()) Drop(id, list, e);
    }

    public static void Keep(string key, HashSet<byte> keep)
    {
        foreach (var id in effects.Keys.ToArray()) if (keep == null || !keep.Contains(id)) Remove(id, key);
    }

    private static void Drop(byte id, List<Effect> list, Effect e)
    {
        list.Remove(e);
        if (list.Count == 0) effects.Remove(id);
        Apply(id, e.Key, e.Do, e.Number, false);
    }

    private static void Apply(byte id, string key, string what, float number, bool on)
    {
        switch (what)
        {
            case "speed":
                if (on) PlayerSpeed.Multiply(id, key, number); else PlayerSpeed.Remove(id, key);
                break;
            case "stop":
                if (on) PlayerSpeed.Freeze(id, key); else PlayerSpeed.Remove(id, key);
                break;
            case "vision" or "killcd": break;
            default: return;
        }
        var pc = Utils.GetPlayerById(id);
        if (!pc) return;
        if (what == "killcd" && pc.IsAlive()) pc.ResetKillCooldown();
        pc.MarkDirtySettings();
    }

    public static void Tick(float seconds)
    {
        foreach (var (id, list) in effects.ToArray())
            foreach (var e in list.ToArray())
                if (e.Left >= 0f && (e.Left -= seconds) <= 0f) Drop(id, list, e);
    }

#if DEBUG
    public static string Dump() => string.Join("\n", effects.Select(p => $"{p.Key}: " + string.Join(" / ", p.Value.Select(e => $"{e.Key} {e.Do} {e.Number} {e.Left:0.0}"))));
#endif

    public static void ApplyVision(PlayerControl pc, IGameOptions opt)
    {
        if (effects.Count == 0 || !pc || !pc.IsAlive()) return;
        float rate = Rate(pc.PlayerId, "vision");
        if (rate == 1f) return;
        opt.SetFloat(FloatOptionNames.CrewLightMod, Mathf.Min(opt.GetFloat(FloatOptionNames.CrewLightMod) * rate, 5f));
        opt.SetFloat(FloatOptionNames.ImpostorLightMod, Mathf.Min(opt.GetFloat(FloatOptionNames.ImpostorLightMod) * rate, 5f));
    }

    public static void AdjustKillCooldown(PlayerControl pc)
    {
        if (effects.Count == 0) return;
        float rate = Rate(pc.PlayerId, "killcd");
        if (rate != 1f && Main.AllPlayerKillCooldown.TryGetValue(pc.PlayerId, out var cd)) Main.AllPlayerKillCooldown[pc.PlayerId] = Mathf.Clamp(cd * rate, 0.5f, 560f);
    }

    public static int Votes(byte voter, int votes)
        => votes > 0 && effects.TryGetValue(voter, out var list) && list.FindLast(e => e.Do == "votes") is { } e ? (int)e.Number : votes;

    public static bool Guard(MurderInfo info)
    {
        var (killer, target) = info.AttemptTuple;
        if (effects.Count == 0 || !killer || !target || !effects.TryGetValue(target.PlayerId, out var list)) return false;
        if (killer.GetCustomRole().IsDirectKillRole()) return false;
        var e = list.Find(e => e.Do == "shield");
        if (e == null) return false;
        killer.RpcProtectedMurderPlayer(target);
        info.CanKill = false;
        if (e.Number > 0f && --e.Number <= 0f) Drop(target.PlayerId, list, e);
        Logger.Info($"{killer.GetNameWithRole()}->{target.GetNameWithRole()}: ルールの守りで止めた", "RuleEffects");
        return true;
    }
}
