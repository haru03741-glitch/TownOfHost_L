using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.Loader;
using System.Text;
using BepInEx;
using BepInEx.Unity.IL2CPP;
using Mono.Cecil;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace TownOfHostL.Modules.GuestMods;

// 試験機能。TOHL_DATA/guests に置いた他の MOD の DLL を、パッチと送信を切ってから横に読み込み、選んだ役職を TOHL の役職として足す。
// ゲームへ手を出すのは TOHL だけで、MOD の側は役職の判断だけをする。DLL を置かなければ何も動かない。
public class GuestLoader : MonoBehaviour
{
    private const string Tag = "GuestMods";
    private const float LoadLimit = 60f;
    private static readonly Dictionary<string, (string Id, string Tested)> Known = new()
    {
        ["TownOfHost_Y"] = ("toh-y", "2026.12.24"),
        ["EHR"] = ("ehr", "8.0.2"),
        ["EndKnot"] = ("ek", "1.1.1"),
    };

    public static string Folder => Path.GetFullPath("./TOHL_DATA/guests");
    private static string RolesFile => Path.Combine(Folder, "roles.txt");

    private float wait = 5f, limit;
    private bool done;
    private Queue<string> files;
    private Guest now;

    public GuestLoader(IntPtr ptr) : base(ptr) { }

    public static bool Wanted => Directory.Exists(Folder) && Directory.EnumerateFiles(Folder, "*.dll").Any();

    public static Exception Unwrap(Exception e)
    {
        while (e is TargetInvocationException or TypeInitializationException && e.InnerException != null) e = e.InnerException;
        return e;
    }

    private void Update()
    {
        if (done || SceneManager.GetActiveScene().name != "MainMenu" && now == null && files == null) return;
        if ((wait -= Time.unscaledDeltaTime) > 0f) return;
        if (now != null)
        {
            bool late = Time.realtimeSinceStartup > limit;
            if (!now.Ready && !late) return;
            try { now.Finish(late); } catch (Exception e) { Logger.Error($"{now.Name}: {Unwrap(e)}", Tag); }
            now = null;
            return;
        }
        files ??= new(Directory.GetFiles(Folder, "*.dll").OrderBy(f => new FileInfo(f).Length));
        if (files.Count == 0)
        {
            // 設定の作り直しは試合の外でだけできる
            if (GameStates.IsInGame) return;
            done = true;
            try { GuestHub.Register(ReadChoices()); } catch (Exception e) { Logger.Error(Unwrap(e).ToString(), Tag); }
            int count = GuestHub.Mods.Sum(m => m.Mine.Count);
            if (count > 0) Main.credentialsText += $"\r\n<#ffb84d>{string.Format(Translator.GetString("GuestMods.Mark"), count)}</color>";
            return;
        }
        var file = files.Dequeue();
        var name = Path.GetFileNameWithoutExtension(file);
        if (!Known.TryGetValue(name, out var known)) { Logger.Warn($"{name}: 対応していない MOD なので読みません", Tag); return; }
        limit = Time.realtimeSinceStartup + LoadLimit;
        now = new Guest(file, name, known.Id, known.Tested);
        try { now.Begin(); } catch (Exception e) { Logger.Error($"{name}: {Unwrap(e)}", Tag); now = null; }
    }

    /// 選べる役職の一覧を roles.txt に書き、頭の # が無い行を使う役職として返す
    private static string[] ReadChoices()
    {
        var chosen = File.Exists(RolesFile)
            ? File.ReadAllLines(RolesFile).Select(l => l.Trim()).Where(l => l.Length > 0 && l[0] != '#').Select(l => l.Split(' ', '\t')[0]).Where(l => l.Contains(':')).Distinct().ToArray()
            : Array.Empty<string>();
        var text = new StringBuilder(Translator.GetString("GuestMods.FileHead").Replace("\r", "")).Append('\n');
        var listed = new HashSet<string>();
        foreach (var mod in GuestHub.Mods)
        {
            text.Append("\n# ---- ").Append(mod.Id).Append(" ----\n");
            foreach (var name in mod.AllNames.OrderBy(n => n, StringComparer.Ordinal))
            {
                var key = mod.Id + ":" + name;
                listed.Add(key);
                string shown;
                try { shown = mod.Text(name).RemoveHtmlTags().Replace('\n', ' '); } catch { shown = name; }
                text.Append(chosen.Contains(key) ? "" : "#").Append(key).Append("  ").Append(shown).Append('\n');
            }
        }
        // 今は読めなかった MOD の役職も、選んだことを忘れない
        foreach (var key in chosen.Where(k => !listed.Contains(k))) text.Append(key).Append('\n');
        File.WriteAllText(RolesFile, text.ToString(), new UTF8Encoding(true));
        return chosen.Where(listed.Contains).ToArray();
    }

    private sealed class Guest
    {
        private const BindingFlags Any = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance;
        public readonly string Name;
        private readonly string file, id, tested;
        private readonly System.Diagnostics.Stopwatch watch = System.Diagnostics.Stopwatch.StartNew();
        private Type[] types;

        public Guest(string file, string name, string id, string tested) { this.file = file; Name = name; this.id = id; this.tested = tested; }

        private Type T(string n) => types.FirstOrDefault(t => t.Name == n && t.DeclaringType == null);
        private FieldInfo Loaded => T("Options").GetField("IsLoaded", Any);
        public bool Ready => Loaded?.GetValue(null) is not false;

        public void Begin()
        {
            byte[] bytes;
            var report = new GuestRewriter.Report();
            using (var resolver = new DefaultAssemblyResolver())
            {
                resolver.AddSearchDirectory(Paths.BepInExAssemblyDirectory);
                resolver.AddSearchDirectory(Path.Combine(Paths.BepInExRootPath, "interop"));
                resolver.AddSearchDirectory(Path.GetDirectoryName(typeof(object).Assembly.Location));
                bytes = GuestRewriter.Rewrite(File.ReadAllBytes(file), resolver, report, GuestHub.Mods.Count);
            }
            var context = AssemblyLoadContext.GetLoadContext(typeof(Main).Assembly) ?? AssemblyLoadContext.Default;
            var assembly = context.LoadFromStream(new MemoryStream(bytes));
            try { types = assembly.GetTypes(); }
            catch (ReflectionTypeLoadException e) { types = e.Types.Where(t => t != null).ToArray(); }
            Logger.Info($"{assembly.GetName()} (確かめたバージョン {tested}) 型 {types.Length}・つないだ {report.Wired.Values.Sum()}・止めた {report.Cut.Values.Sum()}", Tag);

            ((BasePlugin)Activator.CreateInstance(T("Main"))).Load();
            var translator = T("Translator");
            var maps = translator.GetFields(Any).FirstOrDefault(f => f.IsStatic && f.Name.Contains("translatemaps", StringComparison.OrdinalIgnoreCase));
            if (maps?.GetValue(null) is not ICollection { Count: > 0 })
                (translator.GetMethod("Init", Any, Type.EmptyTypes) ?? translator.GetMethod("LoadLangs", Any, Type.EmptyTypes)).Invoke(null, null);
            // メニューへ着いた印は当てていないパッチが付けるので、代わりに付ける
            T("BootTimeline")?.GetField("_menuStarted", Any)?.SetValue(null, true);
            if (Loaded?.GetValue(null) is not true) T("Options").GetMethod("OptionsLoadStart", Any).Invoke(null, null);
        }

        public void Finish(bool late)
        {
            if (late) { Logger.Warn($"{Name}: 設定の組み立てが {LoadLimit} 秒で終わらないので使いません", Tag); return; }
            GuestHub.Mods.Add(GuestMod.Create(id, GuestHub.Mods.Count, types));
            Logger.Info($"{Name}: 読み込みました ({watch.ElapsedMilliseconds}ms)", Tag);
        }
    }
}
