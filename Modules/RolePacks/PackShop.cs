using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text.Json;
using System.Threading.Tasks;
using TownOfHostL.SettingsUI;
using UnityEngine;

namespace TownOfHostL.Modules;

/// <summary>
/// 役職パックの一覧と受け取り。一覧 (GET /packs) は鯖の bot が持ち、管理者が入れて公開した物と、緊急停止した物が載る。
/// 前に受け取った一覧は TOHL_DATA/packs/list.json に置く (鯖に届かない時も、緊急停止は効いたまま)
/// </summary>
public static class PackShop
{
    private const string Tag = "Packs";
    private const int MaxBytes = 32 * 1024 * 1024;

    public sealed class Item
    {
        public string Id = "", Name = "", Desc = "", By = "", Sha = "", For = "";
        /// <summary>バグの報告が製作者の DM へも届く</summary>
        public bool Dm;
        public int Size;
        public Packs.Kind Kind;
        public Dictionary<string, int> Slots = new();
    }

    private static readonly HttpClient http = new() { Timeout = TimeSpan.FromSeconds(60) };
    private static string CachePath => Path.Combine(Packs.Folder, "list.json");

    private static List<Item> items = new();
    private static HashSet<string> stopped = new();
    private static string last, rev = "";
    private static DateTime nextLoad;
    private static volatile bool loading;
    private static volatile string arrived;
    private static bool changed;

    /// <summary>設定画面に出す、今の様子の文</summary>
    public static string Status { get; private set; } = "";
    public static bool Busy { get; private set; }
    private static Task<(string error, bool ok)> install;
    private static string installing;

    public static IReadOnlyList<Item> Items => items;
    public static IEnumerable<Item> Extras => items.Where(i => !IsOfficial(i.Id));
    public static Item Find(string id) => items.Find(i => i.Id == id);
    public static bool IsStopped(string id) => stopped.Contains(id);
    public static bool IsOfficial(string id) => Packs.IsOfficialFile(id) || Packs.OfficialOf(id) != null;
    public static string Sha256(byte[] bytes) => Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();

    // ---- 一覧 ----

    public static void LoadCache()
    {
        try { if (File.Exists(CachePath)) Parse(last = File.ReadAllText(CachePath)); }
        catch (Exception e) { Logger.Warn($"前の一覧を読めません: {e.Message}", Tag); }
    }

    /// <summary>鯖から読み直す (1 分に 1 回まで)。届いた物は Poll が取り込む</summary>
    public static void Refresh()
    {
        if (!BugReport.SendsToDeveloper || loading || DateTime.UtcNow < nextLoad) return;
        loading = true;
        nextLoad = DateTime.UtcNow.AddMinutes(1);
        var url = $"{Addons.Server}/packs?have={rev}";
        Task.Run(async () =>
        {
            try
            {
                var json = await http.GetStringAsync(url).ConfigureAwait(false);
                if (!json.Contains("\"same\":true")) arrived = json;
            }
            catch (Exception e) { Logger.Warn($"役職パックの一覧を受け取れません: {e.Message}", Tag); }
            finally { loading = false; }
        });
    }

    /// <summary>毎フレーム。緊急停止は試合中も受け取り、次の試合から効く</summary>
    public static void Poll()
    {
        if (arrived is { } json)
        {
            arrived = null;
            if (json != last)
                try
                {
                    var before = stopped;
                    Parse(json);
                    last = json;
                    Directory.CreateDirectory(Packs.Folder);
                    File.WriteAllText(CachePath, json);
                    changed = true;
                    foreach (var id in stopped.Except(before).Where(id => Packs.Of(id) == Packs.State.Loaded))
                    {
                        Logger.Warn($"{id} が緊急停止になりました", Tag);
                        if (AmongUsClient.Instance && AmongUsClient.Instance.AmHost)
                            Logger.SendInGame(string.Format(Translator.GetString(GameStates.IsInGame ? "Packs.StoppedInGame" : "Packs.StoppedNow"), NameOf(id)));
                    }
                }
                catch (Exception e) { Logger.Warn($"役職パックの一覧を読めません: {e.Message}", Tag); }
        }
        // 緊急停止が早く届くよう、部屋を持っている間は 1 分ごとに見る (変わっていなければ、鯖は中身を送らない)
        if (AmongUsClient.Instance && AmongUsClient.Instance.AmHost && GameStates.IsLobby) Refresh();
        if (install is { IsCompleted: true }) FinishInstall();
        PackNeeds.Tick();
        // ファイルの有無まで見るので、毎フレームではなく 1 秒に 1 回 (部屋での MOD の重さの大半がここだった)
        if (UnityEngine.Time.realtimeSinceStartup >= nextCatchUp && Options.IsLoaded && !Busy && !GameStates.IsInGame)
        {
            nextCatchUp = UnityEngine.Time.realtimeSinceStartup + 1f;
            CatchUp();
        }
        if (changed && !GameStates.IsInGame)
        {
            changed = false;
            GameSettingMenuPatch.Restyle();
            AddonsPage.Show();
        }
    }

    private static readonly HashSet<string> tried = new(), warned = new();
    private static bool hinted;
    private static float nextCatchUp;

    // 頼まれなくてもする事: 古くなったパックの入れ直し (本体を新しくした後・作者が新しい版を出した後)、停止が解けた物を読む、パックが無い部屋主への案内
    private static void CatchUp()
    {
        foreach (var id in Packs.Officials.Select(o => o.Id).Where(Packs.IsInstalled).Concat(Extras.Select(i => i.Id).Where(id => File.Exists(Packs.FileOf(id)))))
        {
            if (IsStopped(id)) continue;
            var files = Packs.FilesOf(id);
            bool stale = files.Any(f => Packs.Of(f) == Packs.State.OldVersion) || HasUpdate(id);
            // 緊急停止が解けた物: 公式は DLL をまだ読んでいない、ほかの人の物は Stopped のまま
            bool freed = files.Any(f => File.Exists(Packs.FileOf(f)) && Packs.Of(f) is Packs.State.Stopped or Packs.State.None);
            if (!(stale && files.All(f => UrlOf(f) != null) || freed) || !tried.Add($"{id}{string.Join(",", files.Select(f => Find(f)?.Sha + Packs.Of(f)))}")) continue;
            Install(id);
            return;
        }
        if (!GameStates.IsLobby || !AmongUsClient.Instance.AmHost || !PlayerControl.LocalPlayer) return;
        // 版の合わないパックを使っている (公式は、版が合わないと読めない) 時は、部屋主に 1 回だけ伝える
        foreach (var id in Packs.Officials.Select(o => o.Id).Concat(Packs.Extras.Select(p => p.Id)))
            if (Packs.Mismatch(id) && !IsStopped(id) && (IsOfficial(id) ? Packs.IsInstalled(id) : Packs.IsLoaded(id) && RoleSet.IsOn(id)) && warned.Add(id))
                Logger.SendInGame(string.Format(Translator.GetString(IsOfficial(id) ? "Packs.MismatchStop" : "Packs.MismatchOn"), NameOf(id), Packs.ForOf(id), Main.PluginVersion));
        if (hinted) return;
        hinted = true;
        if (!Packs.LoadedOf(Packs.Kind.Role).Any() && !Packs.Extras.Any(p => p.Kind == Packs.Kind.Role && Packs.IsLoaded(p.Id))) Logger.SendInGame(Translator.GetString("Packs.NoneYet"));
    }

    private static void Parse(string json)
    {
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        var next = new List<Item>();
        if (root.TryGetProperty("packs", out var arr))
            foreach (var e in arr.EnumerateArray())
            {
                var item = new Item { Id = Str(e, "id"), Name = Clean(Str(e, "n"), 40), Desc = Clean(Str(e, "d"), 300), By = Clean(Str(e, "by"), 40), For = Clean(Str(e, "v"), 16), Dm = e.TryGetProperty("dm", out var dm) && dm.ValueKind == JsonValueKind.True, Sha = Str(e, "sha"), Size = e.TryGetProperty("size", out var s) ? s.GetInt32() : 0, Kind = Packs.KindFrom(Str(e, "kind")) };
                // 名前はファイルの名前にも使うので、決まった字だけ
                if (item.Id.Length is 0 or > 24 || item.Sha.Length != 64 || !item.Id.All(c => c < 128 && (char.IsLetterOrDigit(c) || c == '_'))) continue;
                if (e.TryGetProperty("slots", out var slots) && slots.ValueKind == JsonValueKind.Object)
                    foreach (var p in slots.EnumerateObject()) item.Slots[p.Name] = p.Value.GetInt32();
                next.Add(item);
            }
        var stops = new HashSet<string>();
        if (root.TryGetProperty("stop", out var st)) foreach (var e in st.EnumerateArray()) stops.Add(e.GetString() ?? "");
        // 公式のパックの製作者 (管理者が bot で書いた時だけ)
        makers.Clear();
        if (root.TryGetProperty("who", out var who) && who.ValueKind == JsonValueKind.Object)
            foreach (var p in who.EnumerateObject()) makers[p.Name] = (Clean(Str(p.Value, "n"), 40), p.Value.TryGetProperty("dm", out var d) && d.ValueKind == JsonValueKind.True);
        (items, stopped, rev) = (next, stops, Str(root, "rev"));
    }

    private static string Str(JsonElement e, string key) => e.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : "";
    private static string Clean(string s, int max)
    {
        s = s.Replace("<", "＜").Trim();
        return s.Length > max ? s[..max] : s;
    }

    private static readonly Dictionary<string, (string name, bool dm)> makers = new();
    /// <summary>パックの製作者の名前。分からなければ空</summary>
    public static string MakerOf(string id) => Find(id)?.By is { Length: > 0 } by ? by : makers.GetValueOrDefault(id).name is { Length: > 0 } name ? name : Packs.OfficialOf(id) != null ? "Dev" : "";
    /// <summary>このパックのバグの報告が、製作者の DM へも届くか</summary>
    public static bool ReportsToMaker(string id) => !string.IsNullOrEmpty(id) && (Find(id)?.Dm ?? makers.GetValueOrDefault(id).dm);

    public static string NameOf(string id) => id switch
    {
        _ when Packs.OfficialOf(id) != null => Translator.GetString("Packs.Name" + id),
        _ => Find(id)?.Name is { Length: > 0 } n ? n : id,
    };

    // ---- 入れる ----

    /// <summary>鯖の物に更新があるか</summary>
    public static bool HasUpdate(string id) => Array.Exists(Packs.FilesOf(id), f => Find(f) is { } item && Packs.Get(f) is { Removed: false } pack && pack.Sha.Length > 0 && pack.Sha != item.Sha);

    /// <summary>これから受け取る大きさ (まだ無い DLL の分)。分からなければ 0</summary>
    public static int SizeOf(string id) => Packs.FilesOf(id).Where(f => !File.Exists(Packs.FileOf(f))).Sum(f => Find(f)?.Size ?? 0);

    public static void Install(string id)
    {
        if (Busy) return;
        if (GameStates.IsInGame) { Status = Translator.GetString("Packs.InGame"); return; }
        Busy = true;
        installing = id;
        Status = string.Format(Translator.GetString("Packs.Getting"), NameOf(id));
        var wanted = Packs.FilesOf(id); // 参照される方が先
        foreach (var w in wanted)
            try { Packs.TakeBack(w); } catch (Exception e) { Logger.Warn($"{w} を戻せません: {e.Message}", Tag); }
        var jobs = wanted.Where(w => Packs.Of(w) != Packs.State.Loaded || !File.Exists(Packs.FileOf(w)) || HasUpdate(w)).Select(w => (path: Packs.FileOf(w), url: UrlOf(w), sha: Find(w)?.Sha ?? "", stale: Packs.Of(w) == Packs.State.OldVersion)).ToArray();
        install = Task.Run(async () =>
        {
            try
            {
                foreach (var (path, url, sha, stale) in jobs)
                {
                    // 手で置いてある物はそのまま使う
                    if (File.Exists(path) && (sha.Length == 0 ? !stale : Sha256(File.ReadAllBytes(path)) == sha)) continue;
                    if (url == null) return ("Packs.NotYet", false);
                    using var res = await http.GetAsync(url).ConfigureAwait(false);
                    if (!res.IsSuccessStatusCode) return ("Packs.NotYet", false);
                    if (res.Content.Headers.ContentLength > MaxBytes) return ("Packs.Failed", false);
                    var bytes = await res.Content.ReadAsByteArrayAsync().ConfigureAwait(false);
                    if (sha.Length > 0 && Sha256(bytes) != sha) { Logger.Error($"{Path.GetFileName(path)}: 中身が一覧の印と違うので入れません", Tag); return ("Packs.Failed", false); }
                    Directory.CreateDirectory(Path.GetDirectoryName(path));
                    File.WriteAllBytes(path + ".download", bytes);
                    File.Move(path + ".download", path, true);
                }
                return ("", true);
            }
            catch (Exception e) { Logger.Warn($"役職パックを受け取れません: {e.Message}", Tag); return ("Packs.Failed", false); }
        });
    }

    // 鯖に載っている物は鯖から、公式で載っていない物は、同じ版の GitHub のリリースから
    private static string UrlOf(string id) => Find(id) is { } item ? $"{Addons.Server}/packs/{id}.dll?v={item.Sha[..12]}"
        : IsOfficial(id) && !Main.IsPrivateBuild ? $"https://github.com/haru03741-glitch/TownOfHost_L/releases/download/v{Main.PluginVersion}/TOHLPack.{id}.dll" : null;

    private static void FinishInstall()
    {
        var (error, ok) = install.Status == TaskStatus.RanToCompletion ? install.Result : ("Packs.Failed", false);
        install = null;
        Busy = false;
        var id = installing;
        if (ok && GameStates.IsInGame) Status = Translator.GetString("Packs.InGame");
        else if (ok)
        {
            bool again = Packs.Get(id) is { Assembly: not null } old;
            try
            {
                Packs.MarkInstalled(id); // 更新した時は、次の起動から新しい方になる
            }
            catch (Exception e) { Logger.Exception(e, Tag); }
            if (Packs.IsLoaded(id)) AddonStats.Installed(id);
            Status = !Packs.IsLoaded(id) ? string.Format(Translator.GetString("Packs.Broken"), Packs.Trouble(id)?.Error ?? "")
                : Packs.Mismatch(id) ? string.Format(Translator.GetString("Packs.MismatchOn"), NameOf(id), Packs.ForOf(id), Main.PluginVersion)
                : string.Format(Translator.GetString(again && HasUpdate(id) ? "Packs.Updated" : "Packs.Added"), NameOf(id));
        }
        else Status = Translator.GetString(error);
        AddonsPage.Show();
    }
}
