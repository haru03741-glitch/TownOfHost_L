using System;
using System.Collections.Generic;
using System.IO;
using System.Net.Http;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using TownOfHostL.Roles.Core;

namespace TownOfHostL.Modules;

public static class RoleDicText
{
    private const string Tag = "RoleDicText";
    sealed class Entry { public string S, L, X; }

    static readonly HttpClient http = new() { Timeout = TimeSpan.FromSeconds(8) };
    static string CachePath => Path.Combine(".", "TOHL_DATA", "roledic.json");
    static volatile Dictionary<string, Entry> map;
    static volatile bool loading, changed;
    static string last;
    static DateTime nextLoad;

    public static void Refresh()
    {
        if (!BugReport.SendsToDeveloper || loading || DateTime.UtcNow < nextLoad) return;
        loading = true;
        nextLoad = DateTime.UtcNow.AddMinutes(1);
        bool first = map == null;
        Task.Run(async () =>
        {
            try
            {
                if (first && File.Exists(CachePath)) try { Apply(File.ReadAllText(CachePath)); } catch { }
                var json = await http.GetStringAsync(BugReport.RelayUrl + "/roledic").ConfigureAwait(false);
                if (json == last) return;
                Apply(json);
                Directory.CreateDirectory(Path.GetDirectoryName(CachePath));
                File.WriteAllText(CachePath, json);
            }
            catch (Exception e) { Logger.Warn($"直した説明を受け取れません: {e.Message}", Tag); }
            finally { map ??= new(); loading = false; }
        });
    }

    public static bool TakeChanged()
    {
        if (!changed) return false;
        changed = false;
        return true;
    }

    static void Apply(string json)
    {
        using var doc = JsonDocument.Parse(json);
        var next = new Dictionary<string, Entry>(StringComparer.Ordinal);
        foreach (var p in doc.RootElement.GetProperty("roles").EnumerateObject())
            next[p.Name] = new Entry { S = Text(p.Value, "s"), L = Text(p.Value, "l"), X = Text(p.Value, "x") };
        map = next;
        last = json;
        changed = true;
    }
    static string Text(JsonElement e, string key) => e.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

    static Entry Of(CustomRoles role) => map is { Count: > 0 } m && Translator.EditLang == SupportedLangs.Japanese && m.TryGetValue(role.Key(), out var e) ? e : null;
    static bool Mine(string key) => Translator.IsChanged(key, SupportedLangs.Japanese);

    public static string Summary(CustomRoles role) => Of(role)?.S is { } s && !Mine(role.Key() + "Info") ? Format(s) : null;
    public static string Detail(CustomRoles role, string key) => Of(role)?.L is { } s && !Mine(key) ? Format(s) : null;
    public static string Tips(CustomRoles role) => Of(role)?.X is { Length: > 0 } s ? Format(s) : null;

    static readonly Regex Image = new(@"!\[[^\]\n]*\]\([0-9a-f]{24}\.\w+\)", RegexOptions.Compiled);
    static readonly Regex Link = new(@"\[([^\]\n]+)\]\(https?:[^)\s]+\)", RegexOptions.Compiled);
    static readonly Regex Role = new(@"\[\[([^\]\n]+)\]\]", RegexOptions.Compiled);
    static readonly Regex Bold = new(@"\*\*([^*\n]+)\*\*", RegexOptions.Compiled);
    static readonly Regex Fence = new(@"^\s*```\w*[ \t]*\n?", RegexOptions.Compiled | RegexOptions.Multiline);
    static readonly Regex Head = new(@"^#{1,3}[ \t]+(.+)$", RegexOptions.Compiled | RegexOptions.Multiline);
    static readonly Regex Quote = new(@"^>[ \t]?", RegexOptions.Compiled | RegexOptions.Multiline);
    static readonly Regex Item = new(@"^([ \t]*)[-*][ \t]+", RegexOptions.Compiled | RegexOptions.Multiline);
    static readonly Regex Marks = new(@"__|~~|\|\||`", RegexOptions.Compiled);

    static string Format(string s)
    {
        s = s.Replace("<", "＜").Replace("\\n", "\n");
        s = Image.Replace(s, $"<color=#8f9ab3>{Translator.GetString("RoleDictionary.ImageOnSite")}</color>");
        s = Role.Replace(s, "<color=#ffd36b>$1</color>");
        s = Link.Replace(s, "$1");
        s = Fence.Replace(s, "");
        s = Marks.Replace(s, "");
        s = Head.Replace(s, m => $"<b><color=#9fd7ff>{m.Groups[1].Value.Replace("**", "")}</color></b>");
        s = Bold.Replace(s, "<b>$1</b>");
        s = Quote.Replace(s, "<color=#ffd36b>┃</color> ");
        return Item.Replace(s, "$1・").Trim();
    }
}
