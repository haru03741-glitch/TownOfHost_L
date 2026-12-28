using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.Loader;
using System.Text.Json;
using TownOfHostL.Roles.Core;

[assembly: InternalsVisibleTo("TOHLPack.Basic")]
[assembly: InternalsVisibleTo("TOHLPack.L")]
[assembly: InternalsVisibleTo("TOHLPack.Pko")]
[assembly: InternalsVisibleTo("TOHLPack.HM")]
[assembly: InternalsVisibleTo("TOHLPack.UI")]
[assembly: InternalsVisibleTo("TOHLPack.UIHM")]
[assembly: InternalsVisibleTo("TOHLPack.UIK")]
[assembly: InternalsVisibleTo("TOHLPack.ANIM")]

namespace TownOfHostL.Modules;

public static class Packs
{
    public const string Basic = "Basic", L = "L", Pko = "Pko", HM = "HM", UI = "UI", UIHM = "UIHM", UIK = "UIK", Anim = "ANIM";
    private const string Tag = "Packs", TestPrefix = "test.";

    public enum Kind { Role, UI, Other }

    public sealed record Official(string Id, Kind Kind, params string[] Files);

    public static readonly Official[] Officials =
    {
        new(L, Kind.Role, Basic, L),
        new(Pko, Kind.Role, Basic, Pko),
        new(HM, Kind.Role, Basic, Pko, HM),
        new(UIHM, Kind.UI, UI, UIHM),
        new(UIK, Kind.UI, UI, UIK),
        new(Anim, Kind.Other, Anim),
    };
    private static readonly string[] OfficialFiles = { Basic, L, Pko, HM, UI, UIHM, UIK, Anim };

    /// <summary>公式のパックを本体の DLL にまとめてあるか (Android 版)。パックを後から足したり消したりはできない</summary>
#if ALLINONE
    public static bool Bundled => true;
#else
    public static bool Bundled => false;
#endif

    public static Official OfficialOf(string id) => Array.Find(Officials, o => o.Id == id);
    public static bool IsOfficialFile(string id) => Array.IndexOf(OfficialFiles, id) >= 0;
    public static string[] FilesOf(string id) => OfficialOf(id)?.Files ?? new[] { id };
    public static Kind KindOf(string id) => OfficialOf(id)?.Kind ?? Get(id)?.Kind ?? PackShop.Find(id)?.Kind ?? Kind.Role;

    public enum State { None, Loaded, OldVersion, Broken, Stopped }

    public sealed class Pack
    {
        public string Id;
        public State State;
        public string Error = "";
        public Assembly Assembly;
        public string Sha = "";
        public bool Removed;
        public string For = "";
        public bool Official => IsOfficialFile(Id);
        public Kind Kind;
        public bool Test => Id.StartsWith(TestPrefix, StringComparison.Ordinal);
        public readonly HashSet<CustomRoles> Roles = new();
        public Dictionary<string, CustomRoles> Slots = new();
        public Dictionary<string, Dictionary<string, string>> Texts = new();
    }

    private static readonly Dictionary<string, Pack> packs = new(StringComparer.Ordinal);
    private static readonly Dictionary<CustomRoles, Pack> extraRoles = new();
    private static Type[] types;
    private static AssemblyLoadContext context;

    public static string Folder => Path.GetFullPath("./TOHL_DATA/packs");
    public static string FileOf(string id) => IsOfficialFile(id) ? Path.Combine(Folder, $"TOHLPack.{id}.dll") : Path.Combine(Folder, "extra", id + ".dll");
    private static string TestFolder => Path.Combine(Folder, "test");

    public static Pack Get(string id) => packs.GetValueOrDefault(id);
    public static State Of(string id) => Get(id)?.State ?? State.None;

    private static readonly HashSet<string> installed = new();
    private static string InstalledPath => Path.Combine(Folder, "installed.txt");
    public static bool IsInstalled(string id) => installed.Contains(id);

    private static void ReadInstalled()
    {
        installed.Clear();
        try { if (File.Exists(InstalledPath)) installed.UnionWith(File.ReadAllLines(InstalledPath).Select(l => l.Trim()).Where(l => OfficialOf(l) != null)); }
        catch (Exception e) { Logger.Warn($"installed.txt を読めません: {e.Message}", Tag); }
        if (File.Exists(InstalledPath)) return;
        var ready = Officials.Where(o => o.Files.All(f => File.Exists(FileOf(f)))).ToArray();
        installed.UnionWith(ready.Where(o => !ready.Any(big => big != o && o.Files.All(f => big.Files.Contains(f)))).Select(o => o.Id));
    }

    private static void SetInstalled(string id, bool on)
    {
        if (OfficialOf(id) == null || (on ? !installed.Add(id) : !installed.Remove(id))) return;
        Directory.CreateDirectory(Folder);
        File.WriteAllLines(InstalledPath, Officials.Where(o => installed.Contains(o.Id)).Select(o => o.Id));
    }

    public static Pack Trouble(string id) => FilesOf(id).Select(Get).FirstOrDefault(p => p is { Removed: false } && p.State is State.OldVersion or State.Broken);
    public static bool IsLoaded(string id)
    {
        if (PackShop.IsStopped(id)) return false;
        if (OfficialOf(id) is { } official) return installed.Contains(id) && official.Files.All(f => Get(f) is { State: State.Loaded, Removed: false });
        return Get(id) is { State: State.Loaded, Removed: false } && (id.StartsWith(TestPrefix, StringComparison.Ordinal) || PackShop.Find(id) != null);
    }
    private static string uiOffText = "";
    private static readonly HashSet<string> uiOff = new();
    public static bool UiOn(string id)
    {
        var text = Main.UiPacksOff?.Value ?? "";
        if (text != uiOffText)
        {
            uiOffText = text;
            uiOff.Clear();
            uiOff.UnionWith(text.Split(',', StringSplitOptions.RemoveEmptyEntries));
        }
        return !uiOff.Contains(id) && IsLoaded(id);
    }

    public static void SetUi(string id, bool on)
    {
        if (UiOn(id) == on) return;
        Main.UiPacksOff.Value = string.Join(",", on ? uiOff.Where(o => o != id) : uiOff.Append(id));
        if (!on && Main.SettingsStyle.Value == id) Main.SettingsStyle.Value = "";
        GameSettingMenuPatch.Restyle();
    }

    public static IEnumerable<string> LoadedOf(Kind kind) => Officials.Where(o => o.Kind == kind && IsLoaded(o.Id)).Select(o => o.Id);
    public static IEnumerable<Pack> Extras => packs.Values.Where(p => !p.Official);
    public static Pack OwnerOf(CustomRoles role) => extraRoles.GetValueOrDefault(role);

    public static Type[] AllTypes => types ??= typeof(Main).Assembly.GetTypes().Concat(packs.Values.Where(p => p.Assembly != null && p.State == State.Loaded).SelectMany(p => p.Assembly.GetTypes())).ToArray();

    public static void Load()
    {
        PackShop.LoadCache();
#if ALLINONE
        foreach (var id in OfficialFiles) packs[id] = new Pack { Id = id, State = State.Loaded };
        installed.UnionWith(Officials.Select(o => o.Id));
#else
        ReadInstalled();
        LoadFiles();
#endif
    }

#if !ALLINONE
    private static List<Pack> LoadFiles()
    {
        if (context == null)
        {
            context = AssemblyLoadContext.GetLoadContext(typeof(Main).Assembly) ?? AssemblyLoadContext.Default;
            context.Resolving += (_, wanted) => wanted.Name == typeof(Main).Assembly.GetName().Name ? typeof(Main).Assembly
                : packs.Values.FirstOrDefault(p => p.Assembly?.GetName().Name == wanted.Name)?.Assembly;
        }
        var got = new List<Pack>();
        foreach (var id in OfficialFiles)
            if (Officials.Any(o => installed.Contains(o.Id) && !PackShop.IsStopped(o.Id) && o.Files.Contains(id))) Read(id, FileOf(id), got);
        foreach (var item in PackShop.Extras) Read(item.Id, FileOf(item.Id), got);
        if (Directory.Exists(TestFolder))
            foreach (var file in Directory.GetFiles(TestFolder, "*.dll")) Read(TestPrefix + Path.GetFileNameWithoutExtension(file), file, got);
        types = null;
        return got;
    }

    private static void Read(string id, string file, List<Pack> got)
    {
        if (Get(id)?.Assembly != null || !File.Exists(file)) return;
        var pack = packs[id] = new Pack { Id = id };
        if (pack.Official && MadeFor(file) is { Length: > 0 } old && old != Main.PluginVersion) { pack.For = old; Fail(pack, State.OldVersion, $"本体 {Main.PluginVersion} 用ではありません ({old})"); return; }
        if (pack.Official && FilesOf(id).TakeWhile(f => f != id).FirstOrDefault(f => Of(f) != State.Loaded) is { } missing) { Fail(pack, State.Broken, $"一緒に使う DLL ({missing}) がありません"); return; }
        if (!pack.Official && PackShop.IsStopped(id)) { Fail(pack, State.Stopped, "緊急停止中です"); return; }
        try
        {
            var bytes = File.ReadAllBytes(file);
            pack.Sha = PackShop.Sha256(bytes);
            if (!pack.Official && !pack.Test && PackShop.Find(id)?.Sha != pack.Sha) { Fail(pack, State.OldVersion, "一覧にある物と中身が違います"); return; }
            using var stream = new MemoryStream(bytes);
            var asm = context.LoadFromStream(stream);
            var made = asm.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
            pack.For = (pack.Official ? made : asm.GetCustomAttributes<AssemblyMetadataAttribute>().FirstOrDefault(a => a.Key == "TOHL")?.Value) ?? "";
            if (pack.Official && made != Main.PluginVersion) { Fail(pack, State.OldVersion, $"本体 {Main.PluginVersion} 用ではありません ({made})"); return; }
            var found = asm.GetTypes();
            if (!pack.Official)
            {
                CheckReferences(found);
                ReadExtra(pack, asm, found);
            }
            pack.Assembly = asm;
            pack.State = State.Loaded;
            got.Add(pack);
            Logger.Info($"{id}: {found.Length} 型を読みました", Tag);
        }
        catch (Exception e)
        {
            foreach (var role in pack.Slots.Values) extraRoles.Remove(role);
            Fail(pack, State.Broken, e is ReflectionTypeLoadException r ? r.LoaderExceptions.FirstOrDefault()?.Message : (e.InnerException ?? e).Message);
        }
    }

    private static void Fail(Pack pack, State state, string why)
    {
        pack.State = state;
        pack.Error = why ?? "";
        Logger.Warn($"{pack.Id}: 読みません: {why}", Tag);
    }

    private static void CheckReferences(Type[] found)
    {
        foreach (var type in found)
        {
            if (type.ContainsGenericParameters) continue;
            foreach (var m in type.GetMembers(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance | BindingFlags.DeclaredOnly).OfType<MethodBase>())
                if (!m.IsAbstract && !m.ContainsGenericParameters) RuntimeHelpers.PrepareMethod(m.MethodHandle);
        }
    }

    private static void ReadExtra(Pack pack, Assembly asm, Type[] found)
    {
        var names = found.Where(t => !t.IsAbstract && t.GetField("RoleInfo", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly) != null).Select(t => t.Name).OrderBy(n => n, StringComparer.Ordinal).ToArray();
        pack.Kind = KindIn(asm);
        if (names.Length == 0 && pack.Kind == Kind.Role) throw new InvalidDataException("役職が入っていません");
        var given = PackShop.Find(pack.Id)?.Slots;
        int test = (int)CustomRoles.Extra200;
        foreach (var name in names)
        {
            CustomRoles role;
            if (pack.Test)
            {
                while (extraRoles.ContainsKey((CustomRoles)test)) test--;
                role = (CustomRoles)test;
            }
            else if (given != null && given.TryGetValue(name, out int n) && n is >= 1 and <= 200) role = CustomRoles.Extra001 + (n - 1);
            else throw new InvalidDataException($"{name} の番号が一覧にありません");
            if (!extraRoles.TryAdd(role, pack)) throw new InvalidDataException($"{name} の番号が、ほかのパックと重なっています");
            pack.Slots[name] = role;
        }
        if (TextIn(asm, "lang.json") is { } lang) pack.Texts = JsonSerializer.Deserialize<Dictionary<string, Dictionary<string, string>>>(lang) ?? new();
    }

    private static Kind KindIn(Assembly asm)
    {
        if (TextIn(asm, "pack.json") is not { } text) return Kind.Role;
        using var doc = JsonDocument.Parse(text);
        return KindFrom(doc.RootElement.TryGetProperty("kind", out var k) ? k.GetString() : null);
    }

    private static string TextIn(Assembly asm, string file)
    {
        var resource = asm.GetManifestResourceNames().FirstOrDefault(n => n.EndsWith(file, StringComparison.OrdinalIgnoreCase));
        if (resource == null) return null;
        using var stream = asm.GetManifestResourceStream(resource);
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }
#endif

    public static string MadeFor(string file)
    {
        try { return System.Diagnostics.FileVersionInfo.GetVersionInfo(file).ProductVersion?.Trim() ?? ""; }
        catch (Exception e) { Logger.Warn($"{Path.GetFileName(file)} の版を読めません: {e.Message}", Tag); return ""; }
    }

    public static Kind KindFrom(string word) => word switch { "ui" => Kind.UI, "other" => Kind.Other, _ => Kind.Role };

    public static CustomRoles RoleOf(Type roleClass)
    {
        foreach (var (role, pack) in extraRoles)
            if (pack.Slots.TryGetValue(roleClass.Name, out var mine) && mine == role && (pack.Assembly ?? roleClass.Assembly) == roleClass.Assembly) return role;
        throw new InvalidOperationException($"{roleClass.Name} の番号がありません");
    }

    public static int ConfigId(Type roleClass) => 90000000 + ((int)RoleOf(roleClass) - (int)CustomRoles.Extra001) * 100;

    public static string ForOf(string id)
    {
        if (OfficialOf(id) != null) return Trouble(id) is { State: State.OldVersion } old ? old.For : Main.PluginVersion;
        if (Get(id) is { Removed: false } pack && (pack.For.Length > 0 || pack.State == State.Loaded && !pack.Official)) return pack.For;
        return PackShop.Find(id)?.For ?? "";
    }

    public static bool Mismatch(string id) => ForOf(id) is { Length: > 0 } version && version != Main.PluginVersion;

    public static string Summary()
    {
        var list = new List<string>();
        foreach (var id in Officials.Where(o => installed.Contains(o.Id)).Select(o => o.Id).Concat(Extras.Where(p => !p.Removed).Select(p => p.Id)))
        {
            string state = PackShop.IsStopped(id) ? " (緊急停止中)" : !IsLoaded(id) ? " (読めていない)" : KindOf(id) != Kind.Role || RoleSet.IsOn(id) ? "" : " (OFF)";
            string name = PackShop.NameOf(id) + (OfficialOf(id) == null && PackShop.MakerOf(id) is { Length: > 0 } by ? $" [{by}]" : "");
            list.Add(name + (Mismatch(id) ? $" (v{ForOf(id)} 用 ※版違い)" : "") + state);
        }
        foreach (var a in Addons.Active) list.Add($"{a.Name} (アドオン)");
        return list.Count == 0 ? "なし" : string.Join("、", list);
    }

    public static string GuessFor(PlayerControl pc, string text)
    {
        var mine = Extras.Where(p => !p.Test && IsLoaded(p.Id)).ToArray();
        if (mine.Length == 0) return "";
        foreach (var p in mine)
            if (Mentions(text, PackShop.NameOf(p.Id)) || p.Slots.Values.Any(r => Mentions(text, Translator.GetString(r.ToString())))) return p.Id;
        return GameStates.InMatch && pc && OwnerOf(pc.GetCustomRole()) is { Test: false } own && IsLoaded(own.Id) ? own.Id : "";
    }

    private static bool Mentions(string text, string name) => name.Length >= 2 && text != null && text.Contains(name, StringComparison.OrdinalIgnoreCase);

    public static bool Activate()
    {
#if ALLINONE
        return false;
#else
        if (GameStates.IsInGame) return false;
        var watch = System.Diagnostics.Stopwatch.StartNew();
        OptionSaver.Flush();
        var got = LoadFiles();
        if (got.Count == 0) return false;
        var added = got.SelectMany(p => p.Assembly.GetTypes()).ToArray();
        Attributes.InitializerAttributeBase.Add(added);
        CollectRoles(added);
        TownOfHostL.Core.RoleCatalog.Build();
        Translator.LoadLangs();
        TownOfHostL.Core.Modes.PatchBundleSet.Add(added.Where(t => ExtraOf(t) is not { State: State.Broken }).ToArray());
        LobbyPreJit.Restart();
        RefreshOptions();
        Logger.Info($"役職パックを足しました: {string.Join("・", got.Select(p => p.Id))} ({watch.ElapsedMilliseconds}ms)", Tag);
        return true;
#endif
    }

    public static void RefreshOptions()
    {
        TownOfHostL.Core.Win.WinTakeOvers.Forget();
        TownOfHostL.Core.Win.GameEndRules.Forget();
        SuddenDeath.ForgetRoles();
        SettingChangeNotice.ForgetRoles();
        HamoConvenient.ForgetRoles();
        ChatCommands.ForgetRoles();
        Options.Rebuild();
        RoleDictionary.Forget();
        GameSettingMenuPatch.Restyle();
    }

    public static void CollectRoles(IEnumerable<Type> from)
    {
        foreach (var type in from)
        {
            if (!type.IsSubclassOf(typeof(RoleBase))) continue;
            try { type.GetField("RoleInfo", BindingFlags.Public | BindingFlags.Static)?.GetValue(null); }
            catch (Exception e)
            {
                // 静的な初期化で出た例外は、リフレクション越しだと二重に包まれて届く
                var why = e;
                while (why is TargetInvocationException or TypeInitializationException && why.InnerException != null) why = why.InnerException;
                Logger.Error($"{type.Name} を登録できません: {why.Message}", Tag);
                // 番号の重なり (ArgumentException) は本体と公式のパックの不具合なので、起動時に知らせる。別作者のパックは、そのパックだけ使わない
                if (ExtraOf(type) is { } pack) MarkBroken(pack, $"{type.Name}: {why.Message}");
                else if (why is ArgumentException) throw new ArgumentException(why.Message, e);
            }
        }
    }

    /// <summary>その型が入っている別作者のパック。本体と公式のパックの型は null</summary>
    public static Pack ExtraOf(Type type) => packs.Values.FirstOrDefault(p => !p.Official && p.Assembly != null && p.Assembly == type.Assembly);

    /// <summary>読み込んだ後で動かないと分かった別作者のパックを、役職ごと使わないようにする</summary>
    public static void MarkBroken(Pack pack, string why)
    {
        pack.State = State.Broken;
        pack.Error = why ?? "";
        types = null;
        Logger.Error($"{pack.Id}: 使いません: {why}", Tag);
    }

    public static void Remove(string id)
    {
        try
        {
            SetInstalled(id, false);
            foreach (var file in Enumerable.Reverse(FilesOf(id)))
            {
                if (Officials.Any(o => installed.Contains(o.Id) && o.Files.Contains(file))) continue;
                Drop(file);
                if (Get(file) is { } pack) pack.Removed = true;
            }
        }
        catch (Exception e) { Logger.Warn($"{id} を消せません: {e.Message}", Tag); return; }
        GameSettingMenuPatch.Restyle();
    }

    private static string KeptOf(string id) => Path.Combine(Path.GetDirectoryName(FileOf(id)), "removed", Path.GetFileName(FileOf(id)));

    private static void Drop(string id)
    {
        if (!File.Exists(FileOf(id))) return;
        if (!IsOfficialFile(id)) { File.Delete(FileOf(id)); return; }
        Directory.CreateDirectory(Path.GetDirectoryName(KeptOf(id)));
        File.Move(FileOf(id), KeptOf(id), true);
    }

    private static string VersionOf(string path)
    {
        try { return System.Diagnostics.FileVersionInfo.GetVersionInfo(path).ProductVersion; }
        catch (Exception) { return null; }
    }

    public static void TakeBack(string file)
    {
        if (IsOfficialFile(file) && VersionOf(KeptOf(file)) == Main.PluginVersion && !File.Exists(FileOf(file)) && File.Exists(KeptOf(file))) File.Move(KeptOf(file), FileOf(file));
    }

    public static void MarkInstalled(string id)
    {
        SetInstalled(id, true);
        bool back = false;
        foreach (var file in FilesOf(id))
            if (Get(file) is { Removed: true } pack) { pack.Removed = false; back = true; }
        if (!Activate() && (back || OfficialOf(id) != null)) RefreshOptions();
    }

    public static void ApplyTexts(Dictionary<string, string> map, string lang, ICollection<string> keys = null)
    {
        foreach (var pack in packs.Values)
        {
            if (pack.State != State.Loaded || pack.Texts.Count == 0) continue;
            var texts = pack.Texts.GetValueOrDefault(lang) ?? pack.Texts.GetValueOrDefault("ja_JP") ?? pack.Texts.Values.First();
            if (texts == null) continue;
            foreach (var (key, value) in texts)
            {
                if (string.IsNullOrEmpty(value)) continue;
                var to = key;
                foreach (var (name, role) in pack.Slots)
                    if (key == name || key == name + "Info" || key == name + "InfoLong") to = role + key[name.Length..];
                map.TryAdd(to, value);
                keys?.Add(to);
            }
        }
    }
}
