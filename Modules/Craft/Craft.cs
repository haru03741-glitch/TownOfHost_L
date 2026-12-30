using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using HarmonyLib;
using TownOfHostL.Core.Modes;
using TownOfHostL.Roles.Core;
using UnityEngine;
using static TownOfHostL.Translator;

namespace TownOfHostL.Modules;

public static class Craft
{
    public const int Teams = 3, AddOns = 3, Copies = 5, MaxName = 14;
    private const string FilePath = "./TOHL_DATA/SaveData/Workshop.txt";
    private static readonly string[] OnOff = { "ColoredOff", "ColoredOn" };
    internal static readonly List<OptionItem> Options = new();
    private static readonly Dictionary<string, string> texts = new();
    private static Dictionary<string, string> shared;
    private static Dictionary<string, string> Shown => shared ?? texts;
    private static bool sharePending;
    private static readonly (string name, string code)[] Colors =
    {
        ("CraftColor.Red", "#ff5a5a"), ("CraftColor.Orange", "#ff9b3d"), ("CraftColor.Yellow", "#ffe14d"), ("CraftColor.Lime", "#a6f04a"),
        ("CraftColor.Green", "#3fcf6b"), ("CraftColor.Cyan", "#4be3dc"), ("CraftColor.Blue", "#5b9bff"), ("CraftColor.Purple", "#b27bff"),
        ("CraftColor.Pink", "#ff8ad0"), ("CraftColor.Brown", "#b5835a"), ("CraftColor.White", "#f2f2f2"), ("CraftColor.Gray", "#9aa3ad"),
    };
    private static readonly string[] ColorNames = Colors.Select(c => c.name).ToArray();
    internal static readonly Color32 Tint = new(255, 196, 92, 255);

    public static bool Active => TownOfHostL.Options.CurrentGameMode == CustomGameMode.Standard && !SuddenDeath.Active;

    public static void SetupCustomOption()
    {
        Load();
        TextOptionItem.Create("Head.RoleWorkshop", TabGroup.ModMainSettings).SetColor(Tint).SetGameMode(CustomGameMode.Standard);
        RoleMoves.SetupCustomOption();
        RoleEvolve.SetupCustomOption();
        RoleMerge.SetupCustomOption();
        RoleCopies.SetupCustomOption();
        VentRewire.SetupCustomOption();
    }

    internal static OptionItem Toggle(string name, bool on, OptionItem parent = null, string key = null, TabGroup tab = TabGroup.ModMainSettings)
        => Under(StringOptionItem.Create(name, OnOff, on ? 1 : 0, tab, false), parent, key);
    internal static OptionItem Choice(string name, string[] choices, int value, OptionItem parent, string key = null, TabGroup tab = TabGroup.ModMainSettings)
        => Under(StringOptionItem.Create(name, choices, value, tab, false), parent, key);
    internal static OptionItem Number(string name, int min, int max, int value, OptionItem parent, string key = null, TabGroup tab = TabGroup.ModMainSettings)
        => Under(IntegerOptionItem.Create(name, new(min, max, 1), value, tab, false).KeepRule(), parent, key);
    internal static OptionItem ColorOf(string name, int value, OptionItem parent, string key, TabGroup tab = TabGroup.ModMainSettings)
        => Choice(name, ColorNames, value, parent, key, tab);
    internal static string Code(OptionItem color) => Colors[Math.Clamp(color?.GetValue() ?? 0, 0, Colors.Length - 1)].code;

    internal static FilterOptionItem Pick(string name, string key, OptionItem parent, Func<CustomRoles[]> not = null)
    {
        var o = new FilterOptionItem(name, 0, TabGroup.ModMainSettings, false, true, true, true, true, false, () => not == null ? Units : Units.Concat(not()).ToArray());
        Under(o, parent, key);
        return o;
    }

    private static CustomRoles[] units;
    private static CustomRoles[] Units => units ??= CustomRoleManager.AllRolesInfo.Values.Where(i => i.CustomRoleType == CustomRoleTypes.Unit).Select(i => i.RoleName).ToArray();

    private static T Under<T>(T o, OptionItem parent, string key) where T : OptionItem
    {
        if (parent != null) o.SetParent(parent);
        else o.SetColor(Tint);
        if (key != null) o.SetKeyName(key);
        o.SetGameMode(CustomGameMode.Standard);
        Options.Add(o);
        return o;
    }

    internal static string Label(string key, int n, string nameKey = null)
        => string.Format(GetString(key), n) + (nameKey != null && Shown.TryGetValue(nameKey, out var t) ? $"「{t}」" : "");
    internal static string NameOf(string kind, int n)
        => Shown.TryGetValue($"{kind}{n}", out var t) ? t : string.Format(GetString($"Craft.{kind}"), n);
    internal static bool HasName(string kind, int n) => Shown.ContainsKey($"{kind}{n}");
    internal static string TextOf(string key) => Shown.GetValueOrDefault(key, "");

    internal static void SetText(string key, string value)
    {
        if (string.IsNullOrWhiteSpace(value)) texts.Remove(key);
        else texts[key] = value;
        Save();
        if (sharePending) return;
        sharePending = true;
        _ = new LateTask(() => { sharePending = false; Share(); }, 1f, "Craft.Share", true);
    }

    private const int SharePerMessage = 3;
    internal static void Share(int clientId = -1)
    {
        if (!AmongUsClient.Instance || !AmongUsClient.Instance.AmHost) return;
        var all = texts.Where(t => !t.Key.StartsWith("vent", StringComparison.Ordinal)).ToArray();
        for (int from = 0; from == 0 || from < all.Length; from += SharePerMessage)
        {
            bool first = from == 0;
            var part = all.Skip(from).Take(SharePerMessage).ToArray();
            ClientEffects.SendCraftTexts(w =>
            {
                w.Write(first);
                w.Write((byte)part.Length);
                foreach (var (key, value) in part) { w.Write(key); w.Write(value); }
            }, clientId);
        }
    }

    internal static void ReadShared(Hazel.MessageReader reader)
    {
        if (reader.ReadBoolean() || shared == null) shared = new();
        for (int n = reader.ReadByte(); n > 0; n--)
        {
            var key = reader.ReadString();
            var value = Clean(reader.ReadString(), MaxOf(key));
            if (Known(key) && value.Length > 0) shared[key] = value;
        }
        CraftRoles.OnRenamed();
    }

    internal static void ForgetShared()
    {
        if (shared == null) return;
        shared = null;
        CraftRoles.OnRenamed();
    }

    internal static string Clean(string name, int max = MaxName)
    {
        name = new string((name ?? "").Where(c => c is not ('<' or '>' or '=' or '\n' or '\r' or '\t') && !char.IsControl(c)).ToArray()).Trim();
        return name.Length > max ? name[..max] : name;
    }

    private static readonly string[] Kinds = { "team", "addon", "copy", "roleinfo", "role" };
    private static bool Known(string key)
        => key.StartsWith("vent", StringComparison.Ordinal) && int.TryParse(key[4..], out int map) && map is >= 0 and <= 5
           || Kinds.Any(k => key.StartsWith(k, StringComparison.Ordinal) && int.TryParse(key[k.Length..], out int n) && n >= 1 && n <= Count(k));
    private static int Count(string kind) => kind switch { "team" => Teams, "addon" => AddOns, "role" or "roleinfo" => CraftRoles.Count, _ => Copies };

    private static int MaxOf(string key) => key.StartsWith("roleinfo", StringComparison.Ordinal) ? CraftRoles.MaxInfo : MaxName;

    private static void Load()
    {
        texts.Clear();
        try { if (File.Exists(FilePath)) Read(File.ReadAllLines(FilePath)); }
        catch (Exception e) { Logger.Warn($"工房の名前を読めません: {e.Message}", "Craft"); }
    }

    private static void Read(IEnumerable<string> lines)
    {
        foreach (var line in lines)
        {
            int eq = line.IndexOf('=');
            if (eq <= 0) continue;
            var key = line[..eq].Trim();
            if (!Known(key)) continue;
            string value;
            try { value = Uri.UnescapeDataString(line[(eq + 1)..].Trim()); }
            catch (Exception) { continue; }
            value = key.StartsWith("vent", StringComparison.Ordinal) ? VentRewire.Clean(value) : Clean(value, MaxOf(key));
            if (value.Length > 0) texts[key] = value;
        }
    }

    private static void Save()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(FilePath));
            File.WriteAllLines(FilePath, texts.OrderBy(t => t.Key, StringComparer.Ordinal).Select(t => $"{t.Key}={Uri.EscapeDataString(t.Value)}"));
        }
        catch (Exception e) { Logger.Warn($"工房の名前を保存できません: {e.Message}", "Craft"); }
    }

    private const string TextLine = "#craft.";
    private static string MakeCode()
    {
        var sb = new System.Text.StringBuilder(SettingsUI.PresetStore.Header + "\n");
        foreach (var o in Options)
            if (o.CurrentValue != o.DefaultValue) SettingsUI.PresetStore.AppendValue(sb, o.Key, o.CurrentValue);
        foreach (var (key, value) in texts.OrderBy(t => t.Key, StringComparer.Ordinal)) sb.Append(TextLine).Append(key).Append('=').Append(Uri.EscapeDataString(value)).Append('\n');
        return SettingsUI.PresetStore.CodeOf(sb.ToString());
    }

    private static bool LoadCode(string code)
    {
        var text = SettingsUI.PresetStore.ValuesOfCode(code, out var values);
        if (text == null) return false;
        var mine = text.Split('\n').Where(l => l.StartsWith(TextLine, StringComparison.Ordinal)).Select(l => l[TextLine.Length..]).ToList();
        if (mine.Count == 0 && !Options.Any(o => values.ContainsKey(o.Key))) return false;
        SettingsUI.PresetStore.ApplyOnly(Options, values);
        texts.Clear();
        Read(mine);
        Save();
        Share();
        CraftRoles.OnRenamed();
        return true;
    }

    private static string Title => Utils.ColorString(Tint, GetString("Head.RoleWorkshop"));
    internal static void Reply(ChatCommandContext c, string text) => Utils.SendMessageAutoSplit(text, true, Title, (c.Player ? c.Player : PlayerControl.LocalPlayer).PlayerId);

    public static void Command(ChatCommandContext c)
    {
        var rest = string.Join(' ', c.Args.Skip(3)).Trim();
        switch (c.Arg(1).ToLowerInvariant())
        {
            case "name" or "名前":
                var key = c.Arg(2).ToLowerInvariant().Replace("陣営", "team").Replace("属性", "addon").Replace("コピー", "copy").Replace("役職説明", "roleinfo").Replace("役職", "role");
                if (key.StartsWith("vent", StringComparison.Ordinal) || !Known(key)) { Reply(c, GetString("Craft.NameUsage")); return; }
                var name = Clean(rest, MaxOf(key));
                SetText(key, name);
                CraftRoles.OnRenamed();
                Reply(c, name.Length == 0 ? GetString("Craft.NameCleared") : string.Format(GetString("Craft.Named"), key, name));
                return;
            case "vent" or "ベント":
                VentRewire.Command(c, c.Arg(2), rest);
                return;
            case "code" or "コード":
                var code = MakeCode();
                SettingShare.Clipboard = code;
                Reply(c, string.Format(GetString("Craft.Code"), code));
                return;
            case "load" or "読み込み":
                if (!GameStates.IsLobby) { Reply(c, GetString("Craft.LobbyOnly")); return; }
                var from = string.IsNullOrWhiteSpace(c.Arg(2)) ? SettingShare.Clipboard : c.Arg(2) + rest;
                Reply(c, GetString(LoadCode((from ?? "").Trim()) ? "Craft.Loaded" : "Craft.BadCode"));
                return;
            default:
                Reply(c, GetString("Craft.Help"));
                return;
        }
    }

    [Attributes.GameModuleInitializer]
    public static void Apply()
    {
        Restore();
        if (!AmongUsClient.Instance.AmHost || !Active) return;
        CraftRoles.Prepare();
        try { RoleMerge.Apply(); }
        catch (Exception e) { Logger.Exception(e, "RoleMerge.Apply"); }
        try { RoleMoves.Apply(); }
        catch (Exception e) { Logger.Exception(e, "RoleMoves.Apply"); }
        RoleEvolve.Begin();
        Core.RoleCatalog.Build();
    }

    private readonly record struct Kept(CustomRoleTypes Type, CountTypes Count, bool Desync, Func<AmongUs.GameOptions.RoleTypes> Base, CustomRoles? Team, bool AsCrew, bool Shows);
    private static readonly Dictionary<SimpleRoleInfo, Kept> kept = new();
    internal static void Keep(SimpleRoleInfo i)
        => kept.TryAdd(i, new(i.CustomRoleType, i.CountType, i.IsDesyncImpostor, i.BaseRoleType, i.IntroTeam, i.IntroAsCrewmate, i.IntroShowsImpostorCount));

    public static void Restore()
    {
        RoleMoves.Clear();
        RoleMerge.Clear();
        RoleCopies.Clear();
        if (kept.Count == 0) return;
        foreach (var (i, k) in kept)
        {
            i.CustomRoleType = k.Type;
            i.CountType = k.Count;
            i.IsDesyncImpostor = k.Desync;
            i.BaseRoleType = k.Base;
            i.SetIntro(k.Team, k.AsCrew, k.Shows);
        }
        kept.Clear();
        Core.RoleCatalog.Build();
    }

    internal static bool IsKillerBase(AmongUs.GameOptions.RoleTypes r) => RoleView.IsKillerRole(r);

    [HarmonyPatch(typeof(LobbyBehaviour), nameof(LobbyBehaviour.Start))]
    [PatchBundle(PatchBundles.Host)]
    private static class LobbyPatch
    {
        public static void Postfix() => Restore();
    }
}
