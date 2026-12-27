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

/// <summary>
/// アドオンのうち、DLL で入る物 (役職パック・画面パックなど)。本体の DLL に入れず、TOHL_DATA/packs の DLL を読む。
/// ・公式: Officials の物。1 つのパックは DLL 何枚かで出来ていて、同じ役職を持つパックどうしは同じ DLL を使う (分け方は packs/packs.props)。
///   どの役職を出すかは DLL ではなく、入れてあるパック (installed.txt) と RoleMods の表で決める
/// ・ほかの人の物: 管理者が bot に入れて、鯖の一覧 (PackShop) に載った物だけ。DLL の中身が一覧の印 (sha256) と違えば読まない
/// 起動の時に読み、後から入れた物は、試合の外ならその場で足す (Activate)。
/// 読んだ DLL は外せないので、OFF・緊急停止・削除は「役職を出さない」で効かせる (RoleSet.Has)
/// </summary>
public static class Packs
{
    public const string Basic = "Basic", L = "L", Pko = "Pko", HM = "HM", UI = "UI", UIHM = "UIHM", UIK = "UIK", Anim = "ANIM";
    private const string Tag = "Packs", TestPrefix = "test.";

    /// <summary>アドオンの頁での分け方</summary>
    public enum Kind { Role, UI, Other }

    /// <summary>公式のパック。Files は使う DLL (参照される方が先)</summary>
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
    // 読む順 (参照される方が先)
    private static readonly string[] OfficialFiles = { Basic, L, Pko, HM, UI, UIHM, UIK, Anim };

    public static Official OfficialOf(string id) => Array.Find(Officials, o => o.Id == id);
    /// <summary>公式の DLL の名前か</summary>
    public static bool IsOfficialFile(string id) => Array.IndexOf(OfficialFiles, id) >= 0;
    /// <summary>そのパックが使う DLL</summary>
    public static string[] FilesOf(string id) => OfficialOf(id)?.Files ?? new[] { id };
    public static Kind KindOf(string id) => OfficialOf(id)?.Kind ?? Get(id)?.Kind ?? PackShop.Find(id)?.Kind ?? Kind.Role;

    public enum State { None, Loaded, OldVersion, Broken, Stopped }

    public sealed class Pack
    {
        public string Id;
        public State State;
        public string Error = "";
        public Assembly Assembly;
        /// <summary>読んだ DLL の sha256。鯖の物と違えば更新がある</summary>
        public string Sha = "";
        /// <summary>この起動の間に消した (DLL は読んだまま)</summary>
        public bool Removed;
        /// <summary>どの版の TOH-L に合わせて作られたか (公式は DLL の版・ほかの人の物は AssemblyMetadata の "TOHL")。書いていなければ空</summary>
        public string For = "";
        public bool Official => IsOfficialFile(Id);
        /// <summary>ほかの人のパックの種類 (pack.json の kind)</summary>
        public Kind Kind;
        public bool Test => Id.StartsWith(TestPrefix, StringComparison.Ordinal);
        public readonly HashSet<CustomRoles> Roles = new();
        /// <summary>ほかの人のパックの、クラスの名前 → 役職の番号</summary>
        public Dictionary<string, CustomRoles> Slots = new();
        public Dictionary<string, Dictionary<string, string>> Texts = new();
    }

    private static readonly Dictionary<string, Pack> packs = new(StringComparer.Ordinal);
    private static readonly Dictionary<CustomRoles, Pack> extraRoles = new();
    private static Type[] types;
    private static AssemblyLoadContext context;

    public static string Folder => Path.GetFullPath("./TOHL_DATA/packs");
    public static string FileOf(string id) => IsOfficialFile(id) ? Path.Combine(Folder, $"TOHLPack.{id}.dll") : Path.Combine(Folder, "extra", id + ".dll");
    // 作っている人が、bot に出す前に自分のゲームで試す所
    private static string TestFolder => Path.Combine(Folder, "test");

    public static Pack Get(string id) => packs.GetValueOrDefault(id);
    public static State Of(string id) => Get(id)?.State ?? State.None;

    // 入れてある公式のパック。1 行に 1 つずつ書いておく (同じ DLL を使うパックがあるので、DLL の有無だけでは分からない)
    private static readonly HashSet<string> installed = new();
    private static string InstalledPath => Path.Combine(Folder, "installed.txt");
    public static bool IsInstalled(string id) => installed.Contains(id);

    private static void ReadInstalled()
    {
        installed.Clear();
        try { if (File.Exists(InstalledPath)) installed.UnionWith(File.ReadAllLines(InstalledPath).Select(l => l.Trim()).Where(l => OfficialOf(l) != null)); }
        catch (Exception e) { Logger.Warn($"installed.txt を読めません: {e.Message}", Tag); }
        if (File.Exists(InstalledPath)) return;
        // 手で DLL だけを置いた時は、そろっている物を入れた事にする。大きい方のパックに含まれる物は数えない
        var ready = Officials.Where(o => o.Files.All(f => File.Exists(FileOf(f)))).ToArray();
        installed.UnionWith(ready.Where(o => !ready.Any(big => big != o && o.Files.All(f => big.Files.Contains(f)))).Select(o => o.Id));
    }

    private static void SetInstalled(string id, bool on)
    {
        if (OfficialOf(id) == null || (on ? !installed.Add(id) : !installed.Remove(id))) return;
        Directory.CreateDirectory(Folder);
        File.WriteAllLines(InstalledPath, Officials.Where(o => installed.Contains(o.Id)).Select(o => o.Id));
    }

    /// <summary>設定画面に出す様子。公式のパックは、読めなかった DLL があればその物</summary>
    public static Pack Trouble(string id) => FilesOf(id).Select(Get).FirstOrDefault(p => p is { Removed: false } && p.State is State.OldVersion or State.Broken);
    /// <summary>今使えるか。公式のパックは、使う DLL が全部読めている時だけ</summary>
    public static bool IsLoaded(string id)
    {
        if (PackShop.IsStopped(id)) return false;
        if (OfficialOf(id) is { } official) return installed.Contains(id) && official.Files.All(f => Get(f) is { State: State.Loaded, Removed: false });
        return Get(id) is { State: State.Loaded, Removed: false } && (id.StartsWith(TestPrefix, StringComparison.Ordinal) || PackShop.Find(id) != null);
    }
    // OFF の UI パック。設定の字が変わった時だけ読み直す
    private static string uiOffText = "";
    private static readonly HashSet<string> uiOff = new();
    /// <summary>入れてあって ON の UI パックか (いくつでも同時に ON にできる。どの画面にどれを使うかは別に選ぶ)</summary>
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

    /// <summary>UI パックの ON/OFF を替える。OFF にした時は、その見た目を使っていた所を L に戻す</summary>
    public static void SetUi(string id, bool on)
    {
        if (UiOn(id) == on) return;
        Main.UiPacksOff.Value = string.Join(",", on ? uiOff.Where(o => o != id) : uiOff.Append(id));
        if (!on)
            foreach (var style in new[] { Main.SettingsStyle, Main.MessageStyle, Main.MeetingStyle })
                if (style.Value == id) style.Value = "";
        GameSettingMenuPatch.Restyle();
    }

    /// <summary>入れてある公式のパックのうち、使える物</summary>
    public static IEnumerable<string> LoadedOf(Kind kind) => Officials.Where(o => o.Kind == kind && IsLoaded(o.Id)).Select(o => o.Id);
    /// <summary>ほかの人のパックのうち、読めた物</summary>
    public static IEnumerable<Pack> Extras => packs.Values.Where(p => !p.Official);
    /// <summary>ほかの人のパックの役職なら、そのパック</summary>
    public static Pack OwnerOf(CustomRoles role) => extraRoles.GetValueOrDefault(role);

    /// <summary>本体と、読んだパックの全部の型 (役職・初期化・パッチを集める所が使う)</summary>
    public static Type[] AllTypes => types ??= typeof(Main).Assembly.GetTypes().Concat(packs.Values.Where(p => p.Assembly != null).SelectMany(p => p.Assembly.GetTypes())).ToArray();

    // ---- 読む ----

    /// <summary>起動の時に 1 回、役職を集めるより前に呼ぶ</summary>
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
    // まだ読んでいない DLL を全部読む。読めた物を返す
    private static List<Pack> LoadFiles()
    {
        if (context == null)
        {
            context = AssemblyLoadContext.GetLoadContext(typeof(Main).Assembly) ?? AssemblyLoadContext.Default;
            // パックから本体と共通のパックへの参照は、ファイルを探しに行かせず、先に読んだ物を渡す
            context.Resolving += (_, wanted) => wanted.Name == typeof(Main).Assembly.GetName().Name ? typeof(Main).Assembly
                : packs.Values.FirstOrDefault(p => p.Assembly?.GetName().Name == wanted.Name)?.Assembly;
        }
        var got = new List<Pack>();
        // 使うパックがどれも緊急停止中か、入れていない DLL は読まない
        foreach (var id in OfficialFiles)
            if (Officials.Any(o => installed.Contains(o.Id) && !PackShop.IsStopped(o.Id) && o.Files.Contains(id))) Read(id, FileOf(id), got);
        // 一覧に載っている物だけを読む (フォルダに置いただけの DLL は読まない)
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
        // 参照する DLL が先に読めている事 (どのパックでも、自分より前に書いた物が参照する相手)
        if (pack.Official && FilesOf(id).TakeWhile(f => f != id).FirstOrDefault(f => Of(f) != State.Loaded) is { } missing) { Fail(pack, State.Broken, $"一緒に使う DLL ({missing}) がありません"); return; }
        if (!pack.Official && PackShop.IsStopped(id)) { Fail(pack, State.Stopped, "緊急停止中です"); return; }
        try
        {
            // ファイルをつかんだままにしないよう、中身を読んでから渡す (動いている間も入れ替え・削除ができる)
            var bytes = File.ReadAllBytes(file);
            pack.Sha = PackShop.Sha256(bytes);
            if (!pack.Official && !pack.Test && PackShop.Find(id)?.Sha != pack.Sha) { Fail(pack, State.OldVersion, "一覧にある物と中身が違います"); return; }
            using var stream = new MemoryStream(bytes);
            var asm = context.LoadFromStream(stream);
            var made = asm.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
            pack.For = (pack.Official ? made : asm.GetCustomAttributes<AssemblyMetadataAttribute>().FirstOrDefault(a => a.Key == "TOHL")?.Value) ?? "";
            if (pack.Official && made != Main.PluginVersion) { Fail(pack, State.OldVersion, $"本体 {Main.PluginVersion} 用ではありません ({made})"); return; }
            var found = asm.GetTypes(); // 本体と合わない物は、ここか次で例外になる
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

    // 前の版の本体に合わせて作られた DLL は、呼ぶ先が無くなっていることがある。試合の途中で落ちないよう、先に全部の関数を作ってみる
    private static void CheckReferences(Type[] found)
    {
        foreach (var type in found)
        {
            if (type.ContainsGenericParameters) continue;
            foreach (var m in type.GetMembers(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance | BindingFlags.DeclaredOnly).OfType<MethodBase>())
                if (!m.IsAbstract && !m.ContainsGenericParameters) RuntimeHelpers.PrepareMethod(m.MethodHandle);
        }
    }

    // 役職の番号と文。番号は鯖の一覧が決めた物を使う (人によって番号が違うと、設定の保存や MOD どうしのやり取りがずれる)
    private static void ReadExtra(Pack pack, Assembly asm, Type[] found)
    {
        var names = found.Where(t => !t.IsAbstract && t.GetField("RoleInfo", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly) != null).Select(t => t.Name).OrderBy(n => n, StringComparer.Ordinal).ToArray();
        pack.Kind = KindIn(asm);
        if (names.Length == 0 && pack.Kind == Kind.Role) throw new InvalidDataException("役職が入っていません");
        var given = PackShop.Find(pack.Id)?.Slots;
        // 試している物は、番号の後ろの方を使う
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

    // pack.json の kind (role・ui・other)。書いていなければ役職パック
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

    public static Kind KindFrom(string word) => word switch { "ui" => Kind.UI, "other" => Kind.Other, _ => Kind.Role };

    /// <summary>ほかの人のパックの役職クラスが、自分の番号を引く (SimpleRoleInfo.Create に渡す)</summary>
    public static CustomRoles RoleOf(Type roleClass)
    {
        foreach (var (role, pack) in extraRoles)
            if (pack.Slots.TryGetValue(roleClass.Name, out var mine) && mine == role && (pack.Assembly ?? roleClass.Assembly) == roleClass.Assembly) return role;
        throw new InvalidOperationException($"{roleClass.Name} の番号がありません");
    }

    /// <summary>ほかの人のパックの役職の、並び順の番号 (SimpleRoleInfo.Create に渡す)。公式の役職より後ろに並ぶ</summary>
    public static int ConfigId(Type roleClass) => 90000000 + ((int)RoleOf(roleClass) - (int)CustomRoles.Extra001) * 100;

    // ---- 対応する TOH-L の版 ----

    /// <summary>パックが対応している TOH-L の版。まだ入れていない物は鯖の一覧から。公式は、この版と同じ物だけを受け取る</summary>
    public static string ForOf(string id)
    {
        if (OfficialOf(id) != null) return Trouble(id) is { State: State.OldVersion } old ? old.For : Main.PluginVersion;
        if (Get(id) is { Removed: false } pack && (pack.For.Length > 0 || pack.State == State.Loaded && !pack.Official)) return pack.For;
        return PackShop.Find(id)?.For ?? "";
    }

    /// <summary>対応している版が分かっていて、この TOH-L と違う</summary>
    public static bool Mismatch(string id) => ForOf(id) is { Length: > 0 } version && version != Main.PluginVersion;

    // ---- 不具合の報告 ----

    /// <summary>入っているパックの一覧 (報告に書く)。例: 「L v2.1.0、HM v2.1.0 (OFF)」</summary>
    public static string Summary()
    {
        var list = new List<string>();
        foreach (var id in Officials.Where(o => installed.Contains(o.Id)).Select(o => o.Id).Concat(Extras.Where(p => !p.Removed).Select(p => p.Id)))
        {
            string state = PackShop.IsStopped(id) ? " (緊急停止中)" : !IsLoaded(id) ? " (読めていない)" : KindOf(id) != Kind.Role || RoleSet.IsOn(id) ? "" : " (OFF)";
            string name = PackShop.NameOf(id) + (OfficialOf(id) == null && PackShop.MakerOf(id) is { Length: > 0 } by ? $" [{by}]" : "");
            // 版は、本体と違う時だけ書く
            list.Add(name + (Mismatch(id) ? $" (v{ForOf(id)} 用 ※版違い)" : "") + state);
        }
        // 小さなアドオンのうち、使っている物
        foreach (var a in Addons.Active) list.Add($"{a.Name} (アドオン)");
        return list.Count == 0 ? "なし" : string.Join("、", list);
    }

    /// <summary>報告が、ほかの人のパックの物か。文にパックか役職の名前があるか、試合中の自分の役職がそのパックの物なら、そのパック</summary>
    public static string GuessFor(PlayerControl pc, string text)
    {
        var mine = Extras.Where(p => !p.Test && IsLoaded(p.Id)).ToArray();
        if (mine.Length == 0) return "";
        foreach (var p in mine)
            if (Mentions(text, PackShop.NameOf(p.Id)) || p.Slots.Values.Any(r => Mentions(text, Translator.GetString(r.ToString())))) return p.Id;
        return GameStates.InMatch && pc && OwnerOf(pc.GetCustomRole()) is { Test: false } own && IsLoaded(own.Id) ? own.Id : "";
    }

    private static bool Mentions(string text, string name) => name.Length >= 2 && text != null && text.Contains(name, StringComparison.OrdinalIgnoreCase);

    // ---- 後から足す ----

    /// <summary>
    /// 新しく置かれた DLL をその場で読み、役職・設定・パッチを足す。試合の外でだけ呼ぶ (メインスレッド)。
    /// 設定は、ほかの役職の設定 (シェリフのキルできる相手など) にも新しい役職が入るので、全部を作り直して保存した値を読み直す
    /// </summary>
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
        TownOfHostL.Core.Modes.PatchBundleSet.Add(added);
        LobbyPreJit.Restart();
        RefreshOptions();
        Logger.Info($"役職パックを足しました: {string.Join("・", got.Select(p => p.Id))} ({watch.ElapsedMilliseconds}ms)", Tag);
        return true;
#endif
    }

    /// <summary>設定を作り直し、役職の表を覚えている所に忘れさせる</summary>
    public static void RefreshOptions()
    {
        TownOfHostL.Core.Win.WinTakeOvers.Forget();
        TownOfHostL.Core.Win.GameEndRules.Forget();
        SuddenDeath.ForgetRoles();
        Options.Rebuild();
        RoleDictionary.Forget();
        GameSettingMenuPatch.Restyle();
    }

    /// <summary>役職クラスの RoleInfo を読んで登録する。1 つの失敗で残りを止めない</summary>
    public static void CollectRoles(IEnumerable<Type> from)
    {
        foreach (var type in from)
        {
            if (!type.IsSubclassOf(typeof(RoleBase))) continue;
            try { type.GetField("RoleInfo")?.GetValue(null); }
            catch (TypeInitializationException e) when (e.InnerException is not ArgumentException) { Logger.Error($"{type.Name} を登録できません: {e.InnerException?.Message}", Tag); }
        }
    }

    /// <summary>消す。DLL は次の起動から読まれない。今の起動では役職を出さない</summary>
    public static void Remove(string id)
    {
        try
        {
            SetInstalled(id, false);
            // 残りのパックも使う DLL は消さない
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

    // 公式のパックは、まだ配っていない版だと受け取り直せないので、消さずに removed フォルダへよけておく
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

    /// <summary>よけておいた物があれば戻す (「入れる」を押した時)</summary>
    public static void TakeBack(string file)
    {
        if (IsOfficialFile(file) && VersionOf(KeptOf(file)) == Main.PluginVersion && !File.Exists(FileOf(file)) && File.Exists(KeptOf(file))) File.Move(KeptOf(file), FileOf(file));
    }

    /// <summary>DLL がそろった後に、入れた事にする。前に読んだ物を消してあっただけなら、それをまた使う</summary>
    public static void MarkInstalled(string id)
    {
        SetInstalled(id, true);
        bool back = false;
        foreach (var file in FilesOf(id))
            if (Get(file) is { Removed: true } pack) { pack.Removed = false; back = true; }
        if (!Activate() && (back || OfficialOf(id) != null)) RefreshOptions();
    }

    // ---- 文 ----

    /// <summary>ほかの人のパックの文を訳に足す。本体にある文は変えられない。クラスの名前で始まる鍵は、配られた番号の名前に読み替える</summary>
    public static void ApplyTexts(Dictionary<string, string> map, string lang)
    {
        foreach (var pack in packs.Values)
        {
            if (pack.State != State.Loaded || pack.Texts.Count == 0) continue;
            var texts = pack.Texts.GetValueOrDefault(lang) ?? pack.Texts.GetValueOrDefault("ja_JP") ?? pack.Texts.Values.First();
            foreach (var (key, value) in texts)
            {
                if (string.IsNullOrEmpty(value)) continue;
                var to = key;
                foreach (var (name, role) in pack.Slots)
                    if (key == name || key == name + "Info" || key == name + "InfoLong") to = role + key[name.Length..];
                map.TryAdd(to, value);
            }
        }
    }
}
