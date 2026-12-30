using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Text.Json;
using System.Threading.Tasks;
using TownOfHostL.Roles.Core;
using TownOfHostL.SettingsUI;
using UnityEngine;

namespace TownOfHostL.Modules;

public static class Addons
{
    private const string Tag = "Addons";
    private const int MaxAddons = 1000, MaxParts = 200, MaxSteps = 10;

    public sealed class Part
    {
        public string Kind;
        public string Key = "";
        public string Value = "";
        public int Index, Scale = 2;
        public string When = "", Who = "", IfRole = "", IfTeam = "";
        public float Seconds, Delay, Cooldown;
        public int Percent = 100, Uses, AliveMin, AliveMax = 99, DayMin, DayMax = 999;
        public readonly List<Step> Steps = new();
    }

    public sealed class Step
    {
        public string Do = "", Who = "", Value = "", Role = "", OnlyRole = "", OnlyTeam = "";
        public float Number, Lasts;
    }

    public sealed class Addon
    {
        public string Id, Name, Desc = "", By = "";
        public bool Default;
        public long From, To;
        public readonly List<Part> Parts = new();
        public bool Has(string kind) => Parts.Any(p => p.Kind == kind);
        public bool InPeriod
        {
            get
            {
                long now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
                return (From <= 0 || now >= From) && (To <= 0 || now < To);
            }
        }
        public bool On => UseAddons && InPeriod && (Choices.TryGetValue(Id, out bool c) ? c : Default);
        public bool HasSettings => Has("opt") || Has("preset");
    }

    static readonly HttpClient http = new() { Timeout = TimeSpan.FromSeconds(8) };
    static string Dir => Path.Combine(".", "TOHL_DATA");
    static string CachePath => Path.Combine(Dir, "addons.json");
    static string ChoicePath => Path.Combine(Dir, "addons_on.txt");

    static readonly Dictionary<string, bool> Choices = new(StringComparer.Ordinal);
    static List<Addon> list = new();
    static bool loaded;
    static volatile bool loading;
    static volatile string arrived;
    static string last;
    static DateTime nextLoad;
    static string appliedKey = "";
    static volatile string rev = "";
    internal static string Server = BugReport.RelayUrl;
    static string trial = "";

    static Dictionary<CustomRoles, (Color color, string code)> colors;

    static bool UseAddons => Main.UseAddons == null || Main.UseAddons.Value;

    public static IReadOnlyList<Addon> All { get { LoadCache(); return list; } }
    public static IEnumerable<Addon> Active => All.Where(a => a.On);

    public static void Refresh()
    {
        if (!BugReport.SendsToDeveloper || loading || DateTime.UtcNow < nextLoad) return;
        loading = true;
        nextLoad = DateTime.UtcNow.AddMinutes(1);
        Task.Run(async () =>
        {
            try
            {
                var json = await http.GetStringAsync($"{Server}/addons?have={rev}{(trial.Length > 0 ? "&try=" + trial : "")}").ConfigureAwait(false);
                if (!json.Contains("\"same\":true")) arrived = json;
            }
            catch (Exception e) { Logger.Warn($"アドオンを受け取れません: {e.Message}", Tag); }
            finally { loading = false; }
        });
    }

    public static void Poll()
    {
        if (GameStates.IsInGame) return;
        if (arrived is { } json)
        {
            arrived = null;
            Take(json);
        }
        if (Time.frameCount % 120 == 0) Sync();
    }

    static void Take(string json)
    {
        LoadCache();
        if (json == last) return;
        try
        {
            list = Parse(json);
            last = json;
            Directory.CreateDirectory(Dir);
            File.WriteAllText(CachePath, json);
            Logger.Info($"アドオンを受け取りました: {list.Count} 個 (ON: {string.Join("、", list.Where(a => a.On).Take(20).Select(a => a.Name))})", Tag);
            Sync();
            AddonsPage.Show();
        }
        catch (Exception e) { Logger.Warn($"アドオンを読めません: {e.Message}", Tag); }
    }

    static void LoadCache()
    {
        if (loaded) return;
        loaded = true;
        try
        {
            if (File.Exists(ChoicePath))
                foreach (var line in File.ReadAllLines(ChoicePath))
                {
                    int i = line.IndexOf('=');
                    if (i <= 0) continue;
                    Choices[line[..i]] = line[(i + 1)..].Trim() == "1";
                    if (line[(i + 1)..].Trim() == "x") Removed.Add(line[..i]);
                }
            if (File.Exists(CachePath)) list = Parse(last = File.ReadAllText(CachePath));
        }
        catch (Exception e) { Logger.Warn($"前のアドオンを読めません: {e.Message}", Tag); }
        BuildColors();
        appliedKey = KeyNow();
    }

    static readonly HashSet<string> Kinds = new() { "name", "color", "text", "opt", "preset", "say", "rule" };

    static List<Addon> Parse(string json)
    {
        using var doc = JsonDocument.Parse(json);
        var next = new List<Addon>();
        rev = Str(doc.RootElement, "rev");
        if (!doc.RootElement.TryGetProperty("addons", out var arr) || arr.ValueKind != JsonValueKind.Array) return next;
        foreach (var e in arr.EnumerateArray().Take(MaxAddons))
        {
            var a = new Addon { Id = Str(e, "id"), Name = Clean(Str(e, "n"), 40), Desc = Clean(Str(e, "d"), 300), By = Clean(Str(e, "by"), 40), Default = Num(e, "def") != 0, From = (long)Num(e, "from"), To = (long)Num(e, "to") };
            if (a.Id.Length == 0 || a.Id.IndexOfAny(new[] { '=', '\n', '\r' }) >= 0 || a.Name.Length == 0) continue;
            if (e.TryGetProperty("parts", out var ps) && ps.ValueKind == JsonValueKind.Array)
                foreach (var p in ps.EnumerateArray().Take(MaxParts))
                {
                    var kind = Str(p, "k");
                    if (!Kinds.Contains(kind)) continue;
                    var part = new Part
                    {
                        Kind = kind, Key = Str(p, "key"), Value = Str(p, "v"), Index = (int)Num(p, "i"), Scale = (int)Num(p, "s") is >= 2 and var scale ? scale : 2,
                        When = Str(p, "on"), Who = Str(p, "who"), Seconds = Mathf.Clamp((float)Num(p, "sec"), 0f, 600f),
                        Percent = Mathf.Clamp((int)Num(p, "pct", 100), 1, 100), Delay = Mathf.Clamp((float)Num(p, "delay"), 0f, 120f),
                        Cooldown = Mathf.Clamp((float)Num(p, "cool"), 0f, 600f), Uses = Mathf.Clamp((int)Num(p, "uses"), 0, 999),
                    };
                    if (kind == "rule")
                    {
                        if (p.TryGetProperty("if", out var c) && c.ValueKind == JsonValueKind.Object)
                        {
                            (part.IfRole, part.IfTeam) = (Str(c, "role"), Str(c, "team"));
                            (part.AliveMin, part.AliveMax) = ((int)Num(c, "min"), (int)Num(c, "max", 99));
                            (part.DayMin, part.DayMax) = ((int)Num(c, "day"), (int)Num(c, "dayto", 999));
                        }
                        if (p.TryGetProperty("then", out var then) && then.ValueKind == JsonValueKind.Array)
                            foreach (var s in then.EnumerateArray().Take(MaxSteps)) part.Steps.Add(ReadStep(s, Str(s, "who")));
                        else part.Steps.Add(ReadStep(p, ""));
                    }
                    a.Parts.Add(part);
                }
            next.Add(a);
        }
        return next;
    }

    static Step ReadStep(JsonElement e, string who) => new()
    {
        Do = Str(e, "do"), Who = who, Value = Str(e, "v"), Role = Str(e, "role"), OnlyRole = Str(e, "onlyrole"), OnlyTeam = Str(e, "onlyteam"),
        Number = Mathf.Clamp((float)Num(e, "num"), 0f, 100f), Lasts = Mathf.Clamp((float)Num(e, "dur"), 0f, 120f),
    };

    static string Str(JsonElement e, string key) => e.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : "";
    static double Num(JsonElement e, string key, double other = 0) => e.TryGetProperty(key, out var v) ? v.ValueKind switch { JsonValueKind.Number => v.GetDouble(), JsonValueKind.True => 1, JsonValueKind.False => 0, _ => other } : other;
    static string Clean(string s, int max)
    {
        s = s.Replace("<", "＜").Replace("\\n", "\n").Trim();
        return s.Length > max ? s[..max] : s;
    }

    public static bool IsInstalled(Addon a) => Choices.TryGetValue(a.Id, out bool c) ? c || !Removed.Contains(a.Id) : a.Default;
    static readonly HashSet<string> Removed = new(StringComparer.Ordinal);

    public static void Uninstall(Addon a)
    {
        Removed.Add(a.Id);
        Set(a, false);
    }

    public static void Set(Addon a, bool on)
    {
        if (on && !IsInstalled(a)) AddonStats.Installed(a.Id);
        if (on) Removed.Remove(a.Id);
        Choices[a.Id] = on;
        try
        {
            Directory.CreateDirectory(Dir);
            File.WriteAllLines(ChoicePath, Choices.Select(c => $"{c.Key}={(c.Value ? "1" : Removed.Contains(c.Key) ? "x" : "0")}"));
        }
        catch (Exception e) { Logger.Warn($"アドオンの ON/OFF を書けません: {e.Message}", Tag); }
        Logger.Info($"アドオン {a.Name}: {(on ? "ON" : "OFF")}", Tag);
        if (!GameStates.IsInGame) Sync();
    }

    static string KeyNow() => string.Join("|", list.Where(a => a.On).SelectMany(a => a.Parts.Where(p => p.Kind is "name" or "color" or "text").Select(p => $"{a.Id}/{p.Kind}/{p.Key}={p.Value}")));

    static void Sync()
    {
        LoadCache();
        var key = KeyNow();
        if (key == appliedKey) return;
        appliedKey = key;
        BuildColors();
        Translator.LoadLangs();
        foreach (var (role, opt) in Options.CustomRoleSpawnChances ?? new()) opt.SetColor(Utils.GetRoleColor(role));
        SettingsPages.RefreshAllSafe();
        if (AmongUsClient.Instance && AmongUsClient.Instance.AmHost && GameStates.IsLobby) Utils.NotifyRoles();
    }

    static void BuildColors()
    {
        Dictionary<CustomRoles, (Color, string)> next = null;
        foreach (var p in list.Where(a => a.On).SelectMany(a => a.Parts).Where(p => p.Kind == "color"))
        {
            if (!TryRole(p.Key, out var role) || !TownOfHostL.Platform.HtmlColor.TryParse(p.Value, out var c)) continue;
            (next ??= new())[role] = (c, "#" + TownOfHostL.Platform.HtmlColor.ToRgb(c));
        }
        colors = next;
    }

    public static bool TryRole(string key, out CustomRoles role) => RoleIds.TryParse(key, out role) && RoleIds.Exists(role) && char.IsLetter(key[0]);

    public static bool TryColor(CustomRoles role, out Color color, out string code)
    {
        color = default;
        code = null;
        if (colors is not { } map || !map.TryGetValue(role, out var c)) return false;
        (color, code) = c;
        return true;
    }

    public static void ApplyTexts(Dictionary<string, string> map)
    {
        LoadCache();
        foreach (var p in list.Where(a => a.On).SelectMany(a => a.Parts))
        {
            if (p.Kind is not ("name" or "text") || (p.Kind == "name" && !TryRole(p.Key, out _)) || !map.TryGetValue(p.Key, out var old)) continue;
            var text = p.Value.Replace("\\n", "\n");
            if (string.IsNullOrWhiteSpace(text)) continue;
            if (LangGuard.Check(p.Key, new[] { old }, ref text, out _)) map[p.Key] = text;
            else Logger.Warn($"アドオンの文「{p.Key}」は使えない形なので使いません", Tag);
        }
    }

    public static string LobbyText() => Clean(string.Join("\n", Active.SelectMany(a => a.Parts).Where(p => p.Kind == "say").Select(p => Clean(p.Value, 400)).Where(s => s.Length > 0)), LobbyTextMax);
    /// 入室のたびに送るので、部品が多くてもチャットの分割が増えすぎない長さで切る
    private const int LobbyTextMax = 1000;

    public static string ApplySettings(Addon a)
    {
        if (!SettingsPages.HostCanEdit()) return Translator.GetString("PresetPage.OnlyHost");
        foreach (var p in a.Parts.Where(p => p.Kind == "preset"))
            if (PackNeeds.Refusal(PresetStore.TextOfCode(p.Value)) is { } refused) return refused;
        PresetBackup.Auto("auto");
        SettingRewind.KeepBefore();
        int changed = 0, missing = 0;
        foreach (var p in a.Parts.Where(p => p.Kind == "preset"))
        {
            var text = PresetStore.TextOfCode(p.Value);
            int n = text == null ? -1 : PresetStore.ApplyText(text);
            if (n < 0) missing++;
            else changed += n;
        }
        var values = PresetStore.CurrentValues();
        bool any = false;
        foreach (var p in a.Parts.Where(p => p.Kind == "opt"))
        {
            if (!values.ContainsKey(p.Key) || !OptionItem.TryGetByKey(p.Key, out var o) || MenuOpt.Of(o) is not { } m || p.Index < 0 || o.FromVersion(p.Index, p.Scale) is var index && index >= m.Count) { missing++; continue; }
            values[p.Key] = index;
            any = true;
        }
        if (any) changed += PresetStore.ApplyValues(values);
        Logger.Info($"アドオン {a.Name} の設定を当てはめました: {changed} 個 (使えない物 {missing})", Tag);
        return string.Format(Translator.GetString(missing > 0 ? "Addons.AppliedSome" : "Addons.Applied"), changed, missing);
    }

    public static void Command(ChatCommandContext c)
    {
        bool mine = c.Player == null || c.Player.AmOwner;
        void Reply(string text)
        {
            if (mine) HostNote.PostSystem(Translator.GetString("MenuCat.Addon"), text);
            else Utils.SendMessageAutoSplit(text, true, Translator.GetString("MenuCat.Addon"), sendTo: c.Player.PlayerId);
        }
        if (mine && c.Arg(1).Equals("try", StringComparison.OrdinalIgnoreCase))
        {
            trial = new string(c.Arg(2).Where(ch => ch < 128 && char.IsLetterOrDigit(ch)).Take(12).ToArray()).ToUpperInvariant();
            nextLoad = default;
            Refresh();
            Reply(Translator.GetString(trial.Length > 0 ? "Addons.TryOn" : "Addons.TryOff"));
            return;
        }
        Refresh();
        var all = All.Where(a => a.InPeriod).ToList();
        var packs = RoleSet.Switches.Where(Packs.IsLoaded).ToList();
        string note = "";
        string arg = SettingsSearch.Normalize(c.Arg(1));
        if (arg.StartsWith('p') && int.TryParse(arg[1..], out int k))
        {
            if (k < 1 || k > packs.Count) note = Translator.GetString("Addons.NoSuch") + "\n";
            else if (!GameStates.IsLobby) note = Translator.GetString("Addons.InGame") + "\n";
            else
            {
                var id = packs[k - 1];
                RoleSet.Set(id, !RoleSet.IsOn(id));
                note = string.Format(Translator.GetString(RoleSet.IsOn(id) ? "Addons.TurnedOn" : "Addons.TurnedOff"), PackShop.NameOf(id)) + "\n";
                if (!mine) HostNote.Post($"{note.TrimEnd()} ({c.Player.GetPlainName()})");
            }
        }
        else if (int.TryParse(arg, out int n))
        {
            if (n < 1 || n > all.Count) note = Translator.GetString("Addons.NoSuch") + "\n";
            else if (GameStates.IsInGame) note = Translator.GetString("Addons.InGame") + "\n";
            else
            {
                Set(all[n - 1], !all[n - 1].On);
                note = string.Format(Translator.GetString(all[n - 1].On ? "Addons.TurnedOn" : "Addons.TurnedOff"), all[n - 1].Name) + "\n";
                if (!mine) HostNote.Post($"{note.TrimEnd()} ({c.Player.GetPlainName()})");
            }
        }
        string Mark(bool on) => on ? "<color=#6fdc8c>ON</color>" : "<color=#ff7b7b>OFF</color>";
        if (packs.Count > 0)
            note += $"<b>{Translator.GetString("Addons.RolePacks")}</b>\n" + string.Join("\n", packs.Select((id, i) => $"P{i + 1}. {Mark(RoleSet.IsOn(id))} {PackShop.NameOf(id)}")) + $"\n{Translator.GetString("Addons.PackTip")}\n\n";
        var body = all.Count == 0 ? Translator.GetString("Addons.None")
            : string.Join("\n", all.Select((a, i) => $"{i + 1}. {Mark(a.On)} <b>{a.Name}</b>{(a.By.Length > 0 ? $" <size=70%>{string.Format(Translator.GetString("Addons.By"), a.By)}</size>" : "")}{(a.Desc.Length > 0 ? $"\n<size=80%>{a.Desc}</size>" : "")}"))
              + "\n" + Translator.GetString("Addons.CommandTip");
        Reply(note + body);
    }
}
