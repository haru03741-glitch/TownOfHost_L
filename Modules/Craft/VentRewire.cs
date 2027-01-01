using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using TownOfHostL.Core.Modes;
using UnityEngine;
using static TownOfHostL.Translator;

namespace TownOfHostL.Modules;

public static class VentRewire
{
    private static OptionItem on, mode;
    private static readonly Dictionary<int, List<int>> links = new();
    private static readonly Dictionary<int, int[]> original = new();
    private static readonly Dictionary<byte, int> inside = new();
    private static readonly string[] MapNames = { "Skeld", "Mira", "Polus", "", "Airship", "Fungle" };

    public static void SetupCustomOption()
    {
        on = Craft.Toggle("VentRewire", false).SetAnyMode();
        mode = Craft.Choice("VentRewireMode", new[] { "VentRewire.Random", "VentRewire.OneWay", "VentRewire.Own" }, 0, on);
    }

    internal static string Clean(string text) => string.Join(' ', Parse(text).Select(l => $"{l.a}{(l.both ? "-" : ">")}{l.b}"));

    private static IEnumerable<(int a, int b, bool both)> Parse(string text)
    {
        foreach (var part in (text ?? "").Replace('＞', '>').Replace('→', '>').Replace(',', ' ').Split(' ', StringSplitOptions.RemoveEmptyEntries).Take(60))
        {
            int at = part.IndexOfAny(new[] { '>', '-' });
            if (at > 0 && int.TryParse(part[..at], out int a) && int.TryParse(part[(at + 1)..], out int b) && a != b && a is >= 0 and < 64 && b is >= 0 and < 64)
                yield return (a, b, part[at] == '-');
        }
    }

    public static void Command(ChatCommandContext c, string map, string text)
    {
        int id = Array.FindIndex(MapNames, m => m.Length > 0 && m.Equals(map, StringComparison.OrdinalIgnoreCase));
        if (id < 0 && int.TryParse(map, out int n) && n >= 0 && n < MapNames.Length && MapNames[n].Length > 0) id = n;
        if (id < 0) { Craft.Reply(c, GetString("VentRewire.Usage")); return; }
        if (text is "clear" or "消す") Craft.SetText($"vent{id}", "");
        else if (text.Length > 0)
        {
            var clean = Clean(text);
            if (clean.Length == 0) { Craft.Reply(c, GetString("VentRewire.Usage")); return; }
            Craft.SetText($"vent{id}", clean);
        }
        var now = Craft.TextOf($"vent{id}");
        Craft.Reply(c, $"{MapNames[id]}: {(now.Length > 0 ? now : GetString("VentRewire.Nothing"))}");
    }

    private static bool Active => links.Count > 0;

    public static void Begin()
    {
        links.Clear();
        original.Clear();
        inside.Clear();
        if (on == null || !on.GetBool() || !AmongUsClient.Instance.AmHost || !Craft.Active || ShipStatus.Instance == null) return;
        var vents = ShipStatus.Instance.AllVents.ToArray();
        if (vents.Length < 2) return;
        foreach (var v in vents) original[v.Id] = v.NearbyVents.Select(x => x ? x.Id : -1).ToArray();
        var ids = vents.Select(v => v.Id).ToList();
        foreach (int id in ids) links[id] = new();
        switch (mode.GetValue())
        {
            case 0:
                Shuffle(ids);
                for (int i = 0; i < ids.Count; i++) links[ids[i]].AddRange(ids.Count == 2 ? new[] { ids[1 - i] } : new[] { ids[(i + 1) % ids.Count], ids[(i + ids.Count - 1) % ids.Count] });
                break;
            case 1:
                Shuffle(ids);
                for (int i = 0; i < ids.Count; i++) links[ids[i]].Add(ids[(i + 1) % ids.Count]);
                break;
            default:
                var own = Parse(Craft.TextOf($"vent{GameOptionsManager.Instance.CurrentGameOptions.MapId}")).Where(l => links.ContainsKey(l.a) && links.ContainsKey(l.b)).ToList();
                if (own.Count == 0) { links.Clear(); return; }
                foreach (var (a, b, both) in own)
                {
                    Add(a, b);
                    if (both) Add(b, a);
                }
                break;
        }
        var byId = vents.ToDictionary(v => v.Id);
        foreach (var v in vents)
        {
            var to = links[v.Id];
            v.Left = to.Count > 0 ? byId[to[0]] : null;
            v.Right = to.Count > 1 ? byId[to[1]] : null;
            v.Center = to.Count > 2 ? byId[to[2]] : null;
        }
        Logger.Info(string.Join(" ", links.Select(l => $"{l.Key}>{string.Join("/", l.Value)}")), "VentRewire");
    }

    private static void Add(int a, int b)
    {
        if (links[a].Count < 3 && !links[a].Contains(b)) links[a].Add(b);
    }

    private static void Shuffle(List<int> ids)
    {
        for (int i = ids.Count - 1; i > 0; i--)
        {
            int k = IRandom.Instance.Next(i + 1);
            (ids[i], ids[k]) = (ids[k], ids[i]);
        }
    }

    public static void OnOperation(PlayerControl player, VentilationSystem.Operation op, byte ventId)
    {
        if (!Active) return;
        if (op == VentilationSystem.Operation.Exit) { inside.Remove(player.PlayerId); return; }
        if (op == VentilationSystem.Operation.Enter) { inside[player.PlayerId] = ventId; return; }
        if (op != VentilationSystem.Operation.Move) return;
        bool known = inside.TryGetValue(player.PlayerId, out int from);
        inside[player.PlayerId] = ventId;
        if (player.AmOwner || !known || from == ventId || !links.TryGetValue(from, out var exits)) return;
        int at = original.TryGetValue(from, out var near) ? Array.IndexOf(near, (int)ventId) : -1;
        if (at < 0) return;
        int goal = exits.Count > 0 ? exits[near.Take(at).Count(x => x >= 0) % exits.Count] : from;
        if (goal == ventId) return;
        var vent = ShipStatus.Instance.AllVents.FirstOrDefault(v => v.Id == goal);
        if (vent == null) return;
        Logger.Info($"{player.PlayerId}: ベント {from} → {ventId} を {goal} へ", "VentRewire");
        _ = new LateTask(() =>
        {
            if (!player || !player.IsAlive() || !GameStates.IsInTask) return;
            player.MyPhysics.RpcBootFromVent(ventId);
            _ = new LateTask(() =>
            {
                if (player && player.IsAlive() && GameStates.IsInTask) player.RpcSnapTo((Vector2)vent.transform.position + new Vector2(0f, 0.36f), true);
            }, 0.6f, "VentRewire.Snap");
        }, 0.1f, "VentRewire.Boot");
    }

    [HarmonyPatch(typeof(ShipStatus), nameof(ShipStatus.Start))]
    [PatchBundle(PatchBundles.EveryMode)]
    private static class StartPatch
    {
        public static void Postfix()
        {
            try { Begin(); }
            catch (Exception e) { links.Clear(); Logger.Exception(e, "VentRewire"); }
        }
    }
}
