using System;
using System.Collections.Generic;
using System.Linq;
using TownOfHostL.Core;
using TownOfHostL.Roles.Core;
using TownOfHostL.SettingsUI;

namespace TownOfHostL.Modules;

public static class PackNeeds
{
    private const string Key = "#packs=", AddonMark = "a:", Tag = "Packs";
    private const int Max = 40;
    private static readonly (string id, RoleMods.Mods mod)[] Officials = { (Packs.L, RoleMods.Mods.L), (Packs.Pko, RoleMods.Mods.Pko), (Packs.HM, RoleMods.Mods.HM), (Packs.Zero, RoleMods.Mods.Zero) };

    public static string Line()
    {
        try
        {
            var list = Now();
            return list.Count == 0 ? "" : Key + string.Join(",", list.Select(Uri.EscapeDataString)) + "\n";
        }
        catch (Exception e) { Logger.Warn($"使っているパックを書けません: {e.Message}", Tag); return ""; }
    }

    private static List<string> Now()
    {
        var list = new List<string>();
        var shared = new List<RoleMods.Mods>();
        foreach (var (role, chance) in Options.CustomRoleSpawnChances ?? new())
        {
            if (chance.CurrentValue == 0 || !RoleSet.Has(role)) continue;
            if (Packs.OwnerOf(role) is { } extra) { if (!extra.Test) Add(extra.Id); continue; }
            if (Core.RoleCatalog.Get(role).Has(RoleFlags.Vanilla)) continue;
            var from = RoleMods.Of(role) & RoleSet.On;
            var only = Officials.Where(o => (o.mod & from) != 0).ToArray();
            if (only.Length == 1) Add(only[0].id);
            else if (only.Length > 1) shared.Add(from);
        }
        foreach (var from in shared)
            if (!Officials.Any(o => (o.mod & from) != 0 && list.Contains(o.id))) Add(Officials.First(o => (o.mod & from) != 0).id);
        if (RoleAnimView.On && RoleAnimView.Installed) Add(Packs.Anim);
        foreach (var p in Packs.Extras) if (p.Kind == Packs.Kind.Other && !p.Test && Packs.IsLoaded(p.Id)) Add(p.Id);
        foreach (var a in Addons.Active) if (!a.Default) Add(AddonMark + a.Id);
        return list;

        void Add(string id) { if (!list.Contains(id) && list.Count < Max) list.Add(id); }
    }

    public static string ForGuests(bool settings)
    {
        var list = new SortedSet<string>(StringComparer.Ordinal);
        if (Options.CurrentGameMode != CustomGameMode.TaskBattle)
            foreach (var (role, chance) in Options.CustomRoleSpawnChances ?? new())
            {
                if (chance.CurrentValue == 0 || !RoleSet.Has(role)) continue;
                if (Packs.OwnerOf(role) is { } extra) { if (!extra.Test) list.Add(extra.Id); continue; }
                if (Core.RoleCatalog.Get(role).Has(RoleFlags.Vanilla)) continue;
                var from = RoleMods.Of(role) & RoleSet.On;
                if (from != RoleMods.Mods.None) list.Add(string.Join("|", Officials.Where(o => (o.mod & from) != 0).Select(o => o.id)));
            }
        if (settings) foreach (var id in RoleSet.Switches) if (RoleSet.IsOn(id) && Packs.Get(id) is not { Test: true }) list.Add(id);
        foreach (var p in Packs.Extras) if (p.Kind == Packs.Kind.Other && !p.Test && Packs.IsLoaded(p.Id)) list.Add(p.Id);
        return string.Join(",", list);
    }

    public static List<string> MissingFrom(string needs)
    {
        var list = new List<string>();
        foreach (var part in needs.Split(',', StringSplitOptions.RemoveEmptyEntries).Take(Max).OrderBy(p => p.Contains('|')))
        {
            var ids = part.Split('|').Where(id => id.Length is > 0 and <= 24 && id.All(c => c < 128 && (char.IsLetterOrDigit(c) || c == '_'))).ToArray();
            if (ids.Length > 0 && !ids.Any(id => Packs.IsLoaded(id) || list.Contains(id))) list.Add(ids[0]);
        }
        return list;
    }

    public static bool CanGetPack(string id) => CanGet(id);

    public static string LineOf(string text)
    {
        var list = Of(text);
        return list.Count == 0 ? "" : Key + string.Join(",", list.Select(Uri.EscapeDataString)) + "\n";
    }

    private static List<string> Of(string text)
    {
        var list = new List<string>();
        int at = text == null ? -1 : text.IndexOf("\n" + Key, StringComparison.Ordinal);
        if (at < 0) return list;
        at += 1 + Key.Length;
        int end = text.IndexOf('\n', at);
        foreach (var raw in (end < 0 ? text[at..] : text[at..end]).Trim().Split(','))
        {
            string id;
            try { id = Uri.UnescapeDataString(raw); } catch (Exception) { continue; }
            bool ok = id.StartsWith(AddonMark, StringComparison.Ordinal) ? id.Length is > 2 and < 80 : id.Length is > 0 and <= 24 && id.All(c => c < 128 && (char.IsLetterOrDigit(c) || c == '_'));
            if (ok && !list.Contains(id) && list.Count < Max && (id.StartsWith(AddonMark, StringComparison.Ordinal) || Packs.KindOf(id) != Packs.Kind.UI)) list.Add(id);
        }
        return list;
    }

    private static Addons.Addon AddonOf(string id) => id.StartsWith(AddonMark, StringComparison.Ordinal) ? Addons.All.FirstOrDefault(a => a.Id == id[AddonMark.Length..]) : null;
    private static bool IsAddon(string id) => id.StartsWith(AddonMark, StringComparison.Ordinal);
    private static bool Ready(string id) => IsAddon(id) ? AddonOf(id)?.On == true : Packs.IsLoaded(id);
    private static bool CanGet(string id) => IsAddon(id) ? AddonOf(id) is { InPeriod: true } : !PackShop.IsStopped(id) && (PackShop.IsOfficial(id) || PackShop.Find(id) != null);
    private static string NameOf(string id) => IsAddon(id) ? AddonOf(id)?.Name ?? id[AddonMark.Length..] : PackShop.NameOf(id);
    private static string Names(IEnumerable<string> ids) => string.Join(Tr("Packs.NeedJoin"), ids.Select(NameOf));
    private static string Tr(string key) => Translator.GetString(key);

    public static string MissingNote(string text)
    {
        var missing = Of(text).Where(id => !Ready(id)).ToList();
        return missing.Count == 0 ? "" : " " + string.Format(Tr("Packs.NeedMissing"), Names(missing));
    }

    private static List<string> MissingRolePacks(string text)
    {
        var list = Of(text).Where(id => !IsAddon(id) && Packs.KindOf(id) == Packs.Kind.Role && !Ready(id)).ToList();
        var values = PresetStore.ValuesOf(text);
        foreach (var (key, chance) in values)
        {
            if (chance <= 0 || OptionItem.TryGetByKey(key, out _) || !RoleIds.TryParse(key, out var role) || key != role.Key()) continue;
            var from = RoleMods.Of(role);
            var packs = Officials.Where(o => (o.mod & from) != 0 && values.GetValueOrDefault("UsePack" + o.id, 1) != 0).Select(o => o.id).ToArray();
            if (packs.Length > 0 && !packs.Any(p => Packs.IsLoaded(p) || list.Contains(p))) list.Add(packs[0]);
        }
        return list;
    }

    public static string Refusal(string text) => MissingRolePacks(text) is { Count: > 0 } missing ? string.Format(Tr("Packs.MustGet"), Names(missing)) : null;

    public static string MissingOf(string preset) => Names(MissingRolePacks(PresetStore.ReadText(preset)));

    private static Func<string> apply;
    private static Action<string> say;
    private static readonly Queue<string> queue = new();
    private static readonly List<string> wanted = new(), failed = new();
    private static readonly HashSet<string> retried = new();
    private static string getting;
    private static bool must;
    private static string body;

    public static bool Waiting => apply != null && queue.Count == 0 && getting == null;

    public static string Run(string text, Func<string> applyNow, Action<string> sayLater, bool popup, bool ask = false)
    {
        if (!SettingsPages.HostCanEdit()) return Tr("PresetPage.OnlyHost");
        if (getting != null || queue.Count > 0) return Tr("Packs.NeedBusy");
        var roles = MissingRolePacks(text);
        var missing = Of(text).Where(id => !Ready(id)).Union(roles).ToList();
        var can = missing.Where(CanGet).ToList();
        if (roles.Count > 0 && !roles.All(can.Contains)) return Refusal(text);
        if (can.Count == 0) return applyNow() + (missing.Count > 0 ? " " + string.Format(Tr("Packs.NeedMissing"), Names(missing)) : "");
        Cancel();
        (apply, say, must, body) = (applyNow, sayLater, roles.Count > 0, text);
        wanted.AddRange(can);
        failed.AddRange(missing.Except(can));
        if (!ask && can.All(id => !IsAddon(id) && PackShop.IsOfficial(id)))
        {
            foreach (var id in wanted) queue.Enqueue(id);
            return string.Format(Tr("Packs.NeedAuto"), Names(wanted));
        }
        long size = can.Where(id => !IsAddon(id)).Sum(id => (long)PackShop.SizeOf(id));
        var lines = string.Join("\n", can.Select(id => "・" + NameOf(id))) + (size >= 100_000 ? "\n" + string.Format(Tr("Packs.NeedSize"), $"{size / 1048576f:0.#}") : "");
        var get = (Tr("Packs.NeedGet"), new UnityEngine.Color(0.13f, 0.42f, 0.24f), (Action)(() => say(Accept())));
        var skip = (Tr("Packs.NeedSkip"), new UnityEngine.Color(0.2f, 0.27f, 0.4f), (Action)(() => say(Skip())));
        var quit = (Tr("Packs.NeedCancel"), new UnityEngine.Color(0.24f, 0.24f, 0.27f), (Action)Quit);
        var question = string.Format(Tr(must ? "Packs.NeedBodyMust" : "Packs.NeedBody"), lines);
        if (popup && (must ? AskBox.Open(Tr("Packs.NeedTitle"), question, Quit, get, quit) : AskBox.Open(Tr("Packs.NeedTitle"), question, Quit, get, skip, quit))) return Tr("Packs.NeedAsk");
        return string.Format(Tr(must ? "Packs.NeedChatMust" : "Packs.NeedChat"), Names(can));
    }

    private static void Quit()
    {
        var tell = say;
        Cancel();
        tell?.Invoke(Tr("Packs.NeedQuit"));
    }

    public static void Cancel()
    {
        apply = null;
        say = null;
        must = false;
        body = null;
        queue.Clear();
        wanted.Clear();
        failed.Clear();
        retried.Clear();
        getting = null;
    }

    public static string Accept()
    {
        if (!Waiting) return Tr("Packs.NeedNothing");
        foreach (var id in wanted) queue.Enqueue(id);
        return string.Format(Tr("Packs.Getting"), Names(wanted));
    }

    public static string Skip()
    {
        if (!Waiting) return Tr("Packs.NeedNothing");
        if (must) return Refusal(body) ?? Tr("Packs.NeedNothing");
        var (run, left) = (apply, wanted.Concat(failed).ToList());
        Cancel();
        return run() + " " + string.Format(Tr("Packs.NeedMissing"), Names(left));
    }

    public static void Tick()
    {
        if (apply == null || PackShop.Busy || getting == null && queue.Count == 0) return;
        if (getting != null)
        {
            if (!Ready(getting))
            {
                if (IsAddon(getting) || !retried.Add(getting)) failed.Add(getting);
                else queue.Enqueue(getting);
            }
            getting = null;
        }
        if (!SettingsPages.HostCanEdit()) { Cancel(); return; }
        if (queue.Count > 0)
        {
            getting = queue.Dequeue();
            if (IsAddon(getting)) { if (AddonOf(getting) is { } addon) Addons.Set(addon, true); }
            else PackShop.Install(getting);
            return;
        }
        var (run, tell, lost, refused) = (apply, say, failed.ToList(), Refusal(body));
        Cancel();
        if (refused != null) { tell(refused); return; }
        string text;
        try { text = run(); }
        catch (Exception e) { Logger.Exception(e, Tag); text = Tr("SettingCode.NotACode"); }
        tell(text + (lost.Count > 0 ? " " + string.Format(Tr("Packs.NeedMissing"), Names(lost)) : ""));
    }
}
