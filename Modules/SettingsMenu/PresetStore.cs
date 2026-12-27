// Based on https://github.com/haru03741-glitch/More-Roles-Plus src/Options/PresetStore.cs and src/Options/SettingCode.cs (GPL-3.0)
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using AmongUs.GameOptions;
using SpawnEditorKit;
using UnityEngine;

namespace TownOfHostL.SettingsUI;

// 設定のプリセット (TOHL の設定値と本編のゲーム設定に名前を付けて保存した物) と、設定のコード (同じ中身を 1 行の文字にした物)。
// 保存先 = TOHL_DATA/Presets/<名前>.txt。人に渡す・人からもらう時は受け渡しのフォルダ (デスクトップの TOHL_Presets) を通す:
// 書き出し = そのフォルダへ写す・取り込み = そのフォルダにある物を全部写してくる (同じ名前は上書きしない)。
// 中身は 1 行目が版の印、続いて初期値と違う設定だけを「鍵=値」で 1 行ずつ、最後に本編の設定を 1 行。
// 読む時は最後の '=' で割り、知らない鍵は飛ばし、書かれていない設定は初期値に戻す
internal static class PresetStore
{
    // 2: 秒の設定を 0.5 秒刻み・∞ の目盛りにした。1 のファイル・コードは、読む時に値を今の目盛りへ読み替える
    private const string Header = "#TOHL-preset 2";
    private const string HeaderV1 = "#TOHL-preset 1";
    private static bool IsHeader(string line) => line.Trim() is Header or HeaderV1;
    private const string VanillaKey = "vanilla.options";
    // スポーンのピン: 「spawn.<マップの番号>=x,y,重さ,使う(1/0),色,名前;…」。値が数でないので、古い版は読み飛ばす
    private const string SpawnKey = "spawn.";
    // 説明文: 「#desc=<URL の形で包んだ文>」。# の行なので古い版は読み飛ばす (Modules/PresetDescription)
    private const string DescKey = "#desc=";
    // 他の MOD から取り込んだ時の結果: 「#import=<URL の形で包んだ文>」。# の行なので古い版は読み飛ばす (ForeignImport)
    private const string ImportKey = "#import=";
    private const int MaxPins = 40;
    private const string CodePrefix = "TOHL1.";
    private const int MaxCodeChars = 64 * 1024;   // 受け取るコードの上限 (大きな物でメモリを食わせない)
    private const int MaxText = 512 * 1024;       // 展開した後の上限

    public static string Dir => Path.GetFullPath("./TOHL_DATA/Presets/");
    // スマホにはデスクトップが無いので、ゲームのフォルダの中に置く
    public static string ShareDir => OperatingSystem.IsAndroid() ? Path.GetFullPath("TOHL_Presets") : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), "TOHL_Presets");

    private static string PathOf(string name) => Path.Combine(Dir, name + ".txt");

    // 名前に使えるのは文字・数字・_ と - だけ (置き場の外を指せないように)。Windows が予約している名前 (CON・NUL など) は使わない
    public static bool ValidName(string s) => s != null && s.Length is > 0 and <= 30 && Regex.IsMatch(s, @"^[\w\-]+\z") && !Reserved.IsMatch(s);

    private static readonly Regex Reserved = new(@"^(CON|PRN|AUX|NUL|COM[0-9]|LPT[0-9])\z", RegexOptions.IgnoreCase);

    public static bool Exists(string name) => ValidName(name) && File.Exists(PathOf(name));

    private static bool CanLoad => SettingsPages.HostCanEdit();

    // 保存した日時 (読めなければ null)
    public static DateTime? SavedAt(string name)
    {
        try { return Exists(name) ? File.GetLastWriteTime(PathOf(name)) : null; }
        catch (Exception) { return null; }
    }

    public static List<string> Names()
    {
        var list = new List<string>();
        try
        {
            if (Directory.Exists(Dir))
                foreach (var f in Directory.GetFiles(Dir, "*.txt"))
                {
                    var name = Path.GetFileNameWithoutExtension(f);
                    if (ValidName(name)) list.Add(name);
                }
        }
        catch (Exception e) { Logger.Warn($"プリセットの一覧を読めません: {e.Message}", "PresetStore"); }
        list.Sort(StringComparer.OrdinalIgnoreCase);
        return list;
    }

    // ---- 中身 ----

    // プリセットに入れる設定 (枠をまたいで 1 つの値を持つ設定は入れない)
    private static IEnumerable<OptionItem> Stored()
    {
        foreach (var o in OptionItem.AllOptions)
            if (!o.IsSingleValue && o is not PresetOptionItem) yield return o;
    }

    // 役職に付ける属性の中身が入っていない頃のプリセットか (付けるスイッチだけが入っている)。読む時は今の中身を残す
    private static bool LacksAddons(OptionItem o, Dictionary<string, int> values, Dictionary<OptionItem, bool> seen)
    {
        if (o.Parent is not { } parent || !(parent.Name.StartsWith("AddOnBuffAssign", StringComparison.Ordinal) || parent.Name.StartsWith("AddOnDebuffAssign", StringComparison.Ordinal))) return false;
        if (seen.TryGetValue(parent, out bool lacks)) return lacks;
        lacks = values.TryGetValue(parent.Key, out int on) && on != 0;
        if (lacks)
            foreach (var c in parent.Children)
                if (values.ContainsKey(c.Key)) { lacks = false; break; }
        return seen[parent] = lacks;
    }

    // 役職を選ぶ設定の、役職の名前の行の頭。前のバージョンは # の行を飛ばし、番号の行を読む
    private const string RoleKey = "#role.";

    // 設定 1 つの行。番号は役職が増えるとずれるので、役職を選ぶ設定には名前の行も付ける
    internal static void AppendValue(StringBuilder sb, string key, int value)
    {
        sb.Append(key).Append('=').Append(value.ToString(CultureInfo.InvariantCulture)).Append('\n');
        if (value != 0 && OptionItem.TryGetByKey(key, out var o) && o is FilterOptionItem f) sb.Append(RoleKey).Append(key).Append('=').Append(f.NameAt(value)).Append('\n');
    }

    internal static string MakeText(string description = null)
    {
        var sb = new StringBuilder();
        sb.Append(Header).Append('\n');
        AppendDescription(sb, description);
        sb.Append(TownOfHostL.Modules.PackNeeds.Line());
        foreach (var o in Stored())
            if (o.CurrentValue != o.DefaultValue) AppendValue(sb, o.Key, o.CurrentValue);
        var vanilla = VanillaLine();
        if (vanilla != null) sb.Append(VanillaKey).Append('=').Append(vanilla).Append('\n');
        try
        {
            var maps = SpawnStore.Library.Current.Maps;
            var pins = new Dictionary<int, List<SpawnPoint>>();
            foreach (var (id, m) in maps) if (m?.Points is { Count: > 0 }) pins[id] = m.Points;
            AppendSpawns(sb, pins);
        }
        catch (Exception e) { Logger.Warn($"スポーンのピンを入れられません: {e.Message}", "PresetStore"); }
        return sb.ToString();
    }

    private static readonly int[] SpawnMaps = [0, 1, 2, 4, 5];

    internal static void AppendSpawns(StringBuilder sb, Dictionary<int, List<SpawnPoint>> pins)
    {
        if (pins == null) return;
        foreach (var id in SpawnMaps)
        {
            if (!pins.TryGetValue(id, out var list) || list == null) continue;
            sb.Append(SpawnKey).Append(id.ToString(CultureInfo.InvariantCulture)).Append('=');
            for (int i = 0; i < list.Count && i < MaxPins; i++)
            {
                var p = list[i];
                if (i > 0) sb.Append(';');
                sb.Append(p.X.ToString("0.###", CultureInfo.InvariantCulture)).Append(',')
                  .Append(p.Y.ToString("0.###", CultureInfo.InvariantCulture)).Append(',')
                  .Append(p.Weight.ToString(CultureInfo.InvariantCulture)).Append(',')
                  .Append(p.Enabled ? '1' : '0').Append(',')
                  .Append(p.Color.ToString(CultureInfo.InvariantCulture)).Append(',')
                  .Append(Uri.EscapeDataString(p.Name ?? ""));
            }
            sb.Append('\n');
        }
    }

    // 「spawn.<番号>=…」の値を読む。読めない物は飛ばす
    private static bool ParseSpawn(string key, string value, out int mapId, out List<SpawnPoint> list)
    {
        list = null;
        if (!int.TryParse(key[SpawnKey.Length..], NumberStyles.Integer, CultureInfo.InvariantCulture, out mapId) || Array.IndexOf(SpawnMaps, mapId) < 0) return false;
        list = new List<SpawnPoint>();
        foreach (var part in value.Split(';', StringSplitOptions.RemoveEmptyEntries))
        {
            if (list.Count >= MaxPins) break;
            var f = part.Split(',');
            if (f.Length < 6) continue;
            if (!float.TryParse(f[0], NumberStyles.Float, CultureInfo.InvariantCulture, out float x) || !float.TryParse(f[1], NumberStyles.Float, CultureInfo.InvariantCulture, out float y)) continue;
            if (float.IsNaN(x) || float.IsNaN(y) || Math.Abs(x) > 200 || Math.Abs(y) > 200) continue;
            int.TryParse(f[2], NumberStyles.Integer, CultureInfo.InvariantCulture, out int w);
            int.TryParse(f[4], NumberStyles.Integer, CultureInfo.InvariantCulture, out int c);
            string name;
            try { name = Uri.UnescapeDataString(f[5]); } catch (Exception) { name = ""; }
            if (name.Length > 24) name = name[..24];
            list.Add(new SpawnPoint
            {
                Name = name,
                Color = SpawnPalette.Wrap(c),
                X = x,
                Y = y,
                Weight = Math.Clamp(w == 0 ? SpawnPoint.DefaultRoomWeight : w, SpawnPoint.MinWeight, SpawnPoint.MaxWeight),
                Enabled = f[3] != "0"
            });
        }
        return true;
    }

    // 書いてあったマップのピンだけを今のピンと置き換える
    private static void ApplySpawns(Dictionary<int, List<SpawnPoint>> spawns)
    {
        if (spawns == null || spawns.Count == 0) return;
        try
        {
            var cur = SpawnStore.Library.Current;
            foreach (var (id, list) in spawns)
            {
                var pts = cur.GetPoints(id, true);
                pts.Clear();
                pts.AddRange(list);
            }
            SpawnStore.Save();
        }
        catch (Exception e) { Logger.Warn($"スポーンのピンを当てられません: {e.Message}", "PresetStore"); }
    }

    private static void AppendDescription(StringBuilder sb, string description)
    {
        if (string.IsNullOrWhiteSpace(description)) return;
        var d = description.Trim();
        if (d.Length > TownOfHostL.Modules.PresetDescription.MaxLength) d = d[..TownOfHostL.Modules.PresetDescription.MaxLength];
        sb.Append(DescKey).Append(Uri.EscapeDataString(d)).Append('\n');
    }

    // 中身の文から説明文を読む (無ければ "")
    private static string DescriptionOf(string text) => NoteOf(text, DescKey);

    private static string NoteOf(string text, string key)
    {
        if (string.IsNullOrEmpty(text)) return "";
        foreach (var raw in text.Split('\n'))
        {
            var line = raw.Trim();
            if (!line.StartsWith(key, StringComparison.Ordinal)) continue;
            try { return Uri.UnescapeDataString(line[key.Length..]); }
            catch (Exception) { return ""; }
        }
        return "";
    }

    /// <summary>保存したプリセットの説明文 (無ければ "")</summary>
    public static string Description(string name)
    {
        try { return Exists(name) ? DescriptionOf(File.ReadAllText(PathOf(name))) : ""; }
        catch (Exception) { return ""; }
    }

    /// <summary>他の MOD から取り込んだプリセットの、取り込んだ時の結果 (ほかのプリセットは "")</summary>
    public static string ImportNote(string name)
    {
        try { return Exists(name) ? NoteOf(File.ReadAllText(PathOf(name)), ImportKey) : ""; }
        catch (Exception) { return ""; }
    }

    // ---- 他の MOD から取り込む物 (ForeignImport) ----

    internal static string ForeignText(string body, string note) => $"{Header}\n{ImportKey}{Uri.EscapeDataString(note)}\n{body}";

    internal static void AppendVanilla(StringBuilder sb, string vanilla)
    {
        // base64 でない物は書かない (改行などを混ぜられないように)
        if (!string.IsNullOrEmpty(vanilla) && (Regex.IsMatch(vanilla, @"^[A-Za-z0-9+/]+={0,2}\z") || VanillaPatch.Read(vanilla) != null)) sb.Append(VanillaKey).Append('=').Append(vanilla).Append('\n');
    }

    // 空いている名前で書く。同じ中身の物が同じ名前の並びに既にあれば書かない (exists)。書いた名前を返す (書けなければ null)
    internal static string SaveForeign(string name, string text, out bool exists)
    {
        exists = false;
        if (!ValidName(name)) name = "Import";
        var free = name;
        for (int n = 2; File.Exists(PathOf(free)); n++)
        {
            if (Settings(File.ReadAllText(PathOf(free))) == Settings(text)) { exists = true; return null; }
            if (n > 99) return null;
            free = $"{name}_{n}";
        }
        Directory.CreateDirectory(Dir);
        File.WriteAllText(PathOf(free), text);
        return free;

        // 後から説明文を付けた物も同じ物とみなすよう、# の行を除いて比べる
        static string Settings(string s) => string.Join('\n', s.Replace("\r", "").Split('\n').Where(l => l.Length > 0 && l[0] != '#'));
    }

    /// <summary>保存したプリセットの説明文を書き換える ("" で消す)。中身の設定はそのまま</summary>
    public static bool SetDescription(string name, string description)
    {
        try
        {
            if (!Exists(name)) return false;
            var lines = File.ReadAllText(PathOf(name)).Split('\n');
            if (lines.Length == 0 || !IsHeader(lines[0])) return false;
            var sb = new StringBuilder();
            // 中身の値は書き換えないので、版の印もそのまま
            sb.Append(lines[0].Trim()).Append('\n');
            AppendDescription(sb, description);
            for (int i = 1; i < lines.Length; i++)
            {
                var line = lines[i].TrimEnd('\r');
                if (line.Length == 0 || line.TrimStart().StartsWith(DescKey, StringComparison.Ordinal)) continue;
                sb.Append(line).Append('\n');
            }
            File.WriteAllText(PathOf(name), sb.ToString());
            return true;
        }
        catch (Exception e) { Logger.Warn($"説明文を書けません: {e.Message}", "PresetStore"); return false; }
    }

    // 中身の文を読む。版の印が無ければ false
    private static bool Parse(string text, out Dictionary<string, int> values, out string vanilla) => Parse(text, out values, out vanilla, out _);

    private static bool Parse(string text, out Dictionary<string, int> values, out string vanilla, out Dictionary<int, List<SpawnPoint>> spawns)
    {
        values = new Dictionary<string, int>();
        vanilla = null;
        var roles = new Dictionary<string, string>();
        spawns = new Dictionary<int, List<SpawnPoint>>();
        if (string.IsNullOrEmpty(text)) return false;
        var lines = text.Split('\n');
        if (!IsHeader(lines[0])) return false;
        bool legacy = lines[0].Trim() == HeaderV1;
        for (int i = 1; i < lines.Length; i++)
        {
            var line = lines[i].Trim();
            if (line.StartsWith(RoleKey, StringComparison.Ordinal) && line.LastIndexOf('=') is var at && at > RoleKey.Length) roles[line[RoleKey.Length..at]] = line[(at + 1)..];
            if (line.Length == 0 || line[0] == '#') continue;
            // 本編の設定の行は base64 の末尾に '=' が付くので、頭の鍵で見分ける
            if (line.StartsWith(VanillaKey + "=", StringComparison.Ordinal)) { vanilla = line[(VanillaKey.Length + 1)..]; continue; }
            if (line.StartsWith(SpawnKey, StringComparison.Ordinal))
            {
                int se = line.IndexOf('=');
                if (se > 0 && ParseSpawn(line[..se], line[(se + 1)..], out int mapId, out var pins)) spawns[mapId] = pins;
                continue;
            }
            // 鍵の中に '=' が入りうるので、最後の '=' で割る
            int eq = line.LastIndexOf('=');
            if (eq <= 0) continue;
            if (int.TryParse(line[(eq + 1)..], NumberStyles.Integer, CultureInfo.InvariantCulture, out int v))
                // 前に読めなかった設定 (~印) が、この版にはある
                if (SettingCode.Unknown(line[..eq]) is { } hash && KeyOfHash(hash) is { } found) values[found] = v;
                else values[line[..eq]] = legacy ? OptionItem.UpgradeLegacy(line[..eq], v) : v;
        }
        foreach (var key in values.Keys.ToList())
            if (OptionItem.TryGetByKey(key, out var o) && o is FilterOptionItem f)
            {
                var name = roles.GetValueOrDefault(key);
                values[key] = f.Restore(values[key], name != null && SettingCode.UnknownRole(name) is { } hash ? f.NameByHash(hash) ?? name : name);
            }
        return true;
    }

    // 値を当てる。書かれていない設定は初期値・範囲の外の値は端に寄せる。変わった数を返す。
    // TOHL の設定は 1 回の「元に戻す」で戻る。本編の設定は丸ごと置き換えるので「元に戻す」には入らない
    // exact = 今の版が書いた控えをそのまま戻す時 (役職に付ける属性の中身が無ければ、古い版の物ではなく初期値だったという意味)
    private static int Apply(Dictionary<string, int> values, string vanilla, Dictionary<int, List<SpawnPoint>> spawns = null, bool exact = false)
    {
        int changed = 0;
        if (vanilla != null) LoadVanilla(vanilla);
        ApplySpawns(spawns);
        SettingsPages.Batch(() =>
        {
            OptHistory.BeginGroup();
            try
            {
                var seen = new Dictionary<OptionItem, bool>();
                foreach (var o in Stored())
                {
                    if (!exact && LacksAddons(o, values, seen)) continue;
                    int target = values.TryGetValue(o.Key, out int v) ? v : o.DefaultValue;
                    int count = MenuOpt.Of(o).Count;
                    if (count > 0) target = Math.Clamp(target, 0, count - 1);
                    int before = o.CurrentValue;
                    if (target == before) continue;
                    o.SetValue(target);
                    OptHistory.Push(MenuOpt.Of(o), before);
                    changed++;
                }
            }
            finally { OptHistory.EndGroup(); }
        });
        return changed;
    }

    // 今の TOHL の設定の値を全部 (おまかせ・バックアップで使う)
    internal static Dictionary<string, int> CurrentValues()
    {
        var d = new Dictionary<string, int>();
        foreach (var o in Stored()) d[o.Key] = o.CurrentValue;
        return d;
    }

    // 値を丸ごと当てる (書かれていない設定は初期値に戻る)。本編の設定とスポーンのピンはそのまま
    internal static int ApplyValues(Dictionary<string, int> values) => Apply(values, null, null);

    // 保存したプリセットの中身の文 (無ければ null)
    internal static string ReadText(string name)
    {
        try { return Exists(name) ? File.ReadAllText(PathOf(name)) : null; }
        catch (Exception) { return null; }
    }

    // 中身の文を今の設定に当てる (SettingShare)。読めなければ -1
    internal static int ApplyText(string text) => Parse(text, out var values, out var vanilla, out var spawns) ? Apply(values, vanilla, spawns) : -1;

    // この版が MakeText で書いた控えの通りに戻す (SettingRewind)。書いていないマップのピンは無かったので消す
    internal static void ApplyExact(string text)
    {
        if (!Parse(text, out var values, out var vanilla, out var spawns)) return;
        var maps = SpawnStore.Library.Current.Maps;
        foreach (var id in SpawnMaps)
            if (!spawns.ContainsKey(id) && maps.TryGetValue(id, out var m) && m?.Points is { Count: > 0 }) spawns[id] = new List<SpawnPoint>();
        Apply(values, vanilla, spawns, true);
    }

    internal static string MakeCode() => Encode(MakeText());

    internal static string TextOfCode(string code)
    {
        try { return Decode(code); }
        catch (Exception) { return null; }
    }

    internal static bool IsPresetText(string text) => Parse(text, out _, out _);

    /// <summary>今の設定の値と保存先のフォルダの様子をまとめた数。同じなら、照らし合わせの結果も変わらない</summary>
    public static int State()
    {
        var h = new HashCode();
        foreach (var o in OptionItem.AllOptions)
            if (!o.IsSingleValue) h.Add(o.CurrentValue);
        try { h.Add(Directory.Exists(Dir) ? Directory.GetLastWriteTimeUtc(Dir).Ticks : 0L); }
        catch (Exception) { }
        return h.ToHashCode();
    }

    // 今の値がこのプリセットと同じか (本編の設定は見ない)
    public static bool Matches(string name)
    {
        try
        {
            if (!Exists(name) || !Parse(File.ReadAllText(PathOf(name)), out var values, out _)) return false;
            var seen = new Dictionary<OptionItem, bool>();
            foreach (var o in Stored())
            {
                if (LacksAddons(o, values, seen)) continue;
                int want = values.TryGetValue(o.Key, out int v) ? v : o.DefaultValue;
                if (o.CurrentValue != want) return false;
            }
            return true;
        }
        catch (Exception) { return false; }
    }

    // ---- 本編のゲーム設定 (本編の形式のまま 1 行) ----

    private static string VanillaLine()
    {
        try
        {
            var gm = GameOptionsManager.Instance;
            // 試合中の CurrentGameOptions はホスト自身の人ごとの設定 (暗転中は視界 0 など) に置き換わっているので、部屋の設定を書く
            var opts = gm?.GameHostOptions ?? gm?.CurrentGameOptions;
            if (opts == null) return null;
            // 反転スケルドの部屋はロビーでは 0 番と印で持っているので、写しの方に 3 番と書く
            if (DleksMap.Pending && opts.MapId == 0)
            {
                opts = gm.gameOptionsFactory.FromBytes(gm.gameOptionsFactory.ToBytes(opts, false));
                opts.SetByte(ByteOptionNames.MapId, DleksMap.MapId);
            }
            return Convert.ToBase64String(gm.gameOptionsFactory.ToBytes(opts, false));
        }
        catch (Exception e) { Logger.Warn($"本編の設定を書けません: {e.Message}", "PresetStore"); return null; }
    }

    // 本編の設定を置き換え、閉じた時と同じ道で本編の保存と同期を回す。ゲームモードが違う物は当てない
    private static void LoadVanilla(string b64)
    {
        try
        {
            var gm = GameOptionsManager.Instance;
            if (gm == null || string.IsNullOrEmpty(b64)) return;
            // 試合の間は今の設定が試合用の写しなので、部屋の設定は置き換えない (試合を出る時に入った時の値へ戻る)
            if (TownOfHostL.Modules.RoomOptions.Entered) { Logger.Warn("試合の間は本編の設定を読み込みません", "PresetStore"); return; }
            var some = VanillaPatch.Read(b64);
            // 書いてある項目だけを変える時は、今の部屋の設定を写した物に当てる
            var opts = gm.gameOptionsFactory.FromBytes(some == null ? Convert.FromBase64String(b64) : gm.gameOptionsFactory.ToBytes(gm.GameHostOptions ?? gm.CurrentGameOptions, false));
            if (opts == null || gm.CurrentGameOptions == null || opts.GameMode != gm.CurrentGameOptions.GameMode) return;
            if (some != null && !VanillaPatch.Apply(opts, some)) return;
            // マップは入口を通して書く (直に書くと、前に選んだ反転スケルドの印が残る)
            if (some == null || some.TryGetValue("MapId", out double map) && map != DleksMap.MapId) DleksMap.SetLobbyMap(opts, opts.MapId);
            // 人が入った時に本編のおすすめの値で上書きされないように
            VanillaGame.MarkCustom(opts);
            VanillaGame.KeepRoomLanguage(opts, gm.CurrentGameOptions);
            // 保存されるのはホストの設定の方 (今の設定と別に持っている) なので両方を置き換える
            gm.GameHostOptions = opts; // ロビーで部屋の設定を置き換える
            gm.CurrentGameOptions = opts; // ロビーで部屋の設定を置き換える
            // 試合の進行側が持つ設定も差し替える (同期はこれを読んで送る)
            if (GameManager.Instance) GameManager.Instance.LogicOptions.SetGameOptions(opts); // ロビーで部屋の設定を置き換える
            VanillaGame.Dirty = true;
            VanillaGame.OnMenuClosed();
        }
        catch (Exception e) { Logger.Warn($"本編の設定を読めません: {e.Message}", "PresetStore"); }
    }

    // 枠を 1 つにする前の保存の 1 枠をプリセットのファイルにする。初期値のままの枠と、同じ名前が既にある時は書かない。
    // 書いた名前を返す (書かなかったら null)
    internal static string WriteMigrated(string name, string fallback, Dictionary<string, int> values)
    {
        try
        {
            if (!ValidName(name) || File.Exists(PathOf(name))) name = fallback;
            for (int n = 2; ValidName(name) && File.Exists(PathOf(name)) && n < 100; n++) name = $"{fallback}_{n}";
            if (!ValidName(name) || File.Exists(PathOf(name))) return null;
            var sb = new StringBuilder();
            sb.Append(Header).Append('\n');
            int lines = 0;
            foreach (var (key, value) in values)
            {
                if (!OptionItem.TryGetByKey(key, out var o) || o.IsSingleValue || o is PresetOptionItem || value == o.DefaultValue) continue;
                AppendValue(sb, key, o is FilterOptionItem f ? f.Restore(value, null) : value);
                lines++;
            }
            if (lines == 0) return null;
            Directory.CreateDirectory(Dir);
            File.WriteAllText(PathOf(name), sb.ToString());
            return name;
        }
        catch (Exception e)
        {
            Logger.Warn($"枠の設定をプリセットに書き出せません: {e.Message}", "PresetStore");
            return null;
        }
    }

    // ---- 名前を付けた保存 ----

    // 説明文が空なら、同じ名前の前の説明文を残す
    public static string Save(string name, string description = null)
    {
        if (!ValidName(name)) return Tr("PresetStore.BadName");
        try
        {
            if (string.IsNullOrWhiteSpace(description)) description = Description(name);
            // 上書きする前に、前の中身をバックアップへ残す
            if (File.Exists(PathOf(name))) TownOfHostL.Modules.PresetBackup.Auto("save");
            Directory.CreateDirectory(Dir);
            File.WriteAllText(PathOf(name), MakeText(description));
            return string.Format(Tr("PresetStore.Saved"), name);
        }
        catch (Exception e) { return string.Format(Tr("PresetStore.CouldntSave"), e.Message); }
    }

    public static string Load(string name)
    {
        if (!CanLoad) return Tr("PresetPage.OnlyHost");
        if (!Exists(name)) return string.Format(Tr("PresetStore.NoPreset"), name);
        string text;
        try { text = File.ReadAllText(PathOf(name)); }
        catch (Exception) { text = null; }
        if (!Parse(text, out var values, out var vanilla, out var spawns)) return string.Format(Tr("PresetStore.CouldntRead"), name);
        int changed = Apply(values, vanilla, spawns);
        TownOfHostL.Modules.PresetDescription.OnLoaded(name);
        var note = NoteOf(text, ImportKey);
        return string.Format(Tr("PresetStore.Loaded"), name, changed) + (note.Length > 0 ? " " + note : "") + TownOfHostL.Modules.PackNeeds.MissingNote(text);
    }

    /// <summary>自分で選んで読み込む時。足りないパックがあれば、受け取るかを小窓で聞いてから読み込む</summary>
    public static string LoadAsking(string name, Action<string> later)
    {
        string text = null;
        try { if (Exists(name)) text = File.ReadAllText(PathOf(name)); }
        catch (Exception) { }
        return text == null ? Load(name) : TownOfHostL.Modules.PackNeeds.Run(text, () => Load(name), later, true);
    }

    public static string Delete(string name)
    {
        if (!Exists(name)) return string.Format(Tr("PresetStore.NoPreset"), name);
        try
        {
            TownOfHostL.Modules.PresetBackup.Auto("delete");
            File.Delete(PathOf(name));
            return string.Format(Tr("PresetStore.Deleted"), name);
        }
        catch (Exception e) { return string.Format(Tr("PresetStore.CouldntDelete"), e.Message); }
    }

    public static string Export(string name)
    {
        if (!Exists(name)) return string.Format(Tr("PresetStore.NoPreset"), name);
        try
        {
            Directory.CreateDirectory(ShareDir);
            File.Copy(PathOf(name), Path.Combine(ShareDir, name + ".txt"), true);
            return string.Format(Tr("PresetStore.Exported"), name, ShareDir);
        }
        catch (Exception e) { return string.Format(Tr("PresetStore.CouldntExport"), e.Message); }
    }

    // 受け渡しのフォルダにある物を全部取り込む (同じ名前が既にある物と、プリセットでない物は飛ばす)
    public static string Import()
    {
        try
        {
            Directory.CreateDirectory(ShareDir);
            Directory.CreateDirectory(Dir);
            int added = 0, skipped = 0;
            foreach (var f in Directory.GetFiles(ShareDir, "*.txt"))
            {
                var name = Path.GetFileNameWithoutExtension(f);
                if (!ValidName(name) || File.Exists(PathOf(name)) || new FileInfo(f).Length > MaxText) { skipped++; continue; }
                if (!Parse(File.ReadAllText(f), out _, out _)) { skipped++; continue; }
                File.Copy(f, PathOf(name), false);
                added++;
            }
            return string.Format(Tr("PresetStore.Imported"), added, skipped, ShareDir);
        }
        catch (Exception e) { return string.Format(Tr("PresetStore.CouldntImport"), e.Message); }
    }

    public static string OpenShare()
    {
        try
        {
            Directory.CreateDirectory(ShareDir);
            System.Diagnostics.Process.Start("explorer.exe", "\"" + ShareDir + "\"");
            return string.Format(Tr("PresetPage.ShareFolder"), ShareDir);
        }
        catch (Exception e) { return e.Message; }
    }

    // ---- 設定のコード (短い形 TOHL2. = SettingCode・前の形 TOHL1. = 中身を縮めて base64 にした物。どちらも読める) ----

    /// <summary>コードをコピーする。鯖につながれば短い形 (TOHL-XXXX-XXXX) に替わり、その時の文は later へ来る</summary>
    public static string CopyCode(Action<string> later)
    {
        try { return TownOfHostL.Modules.SettingShare.Copy(Encode(MakeText()), null, later); }
        catch (Exception e) { return string.Format(Tr("SettingCode.CouldntMake"), e.Message); }
    }

    // 保存したプリセットのコード (読み込まずに、ファイルの中身から作る)
    public static string CopyCode(string name, Action<string> later)
    {
        if (!Exists(name)) return string.Format(Tr("PresetStore.NoPreset"), name);
        try
        {
            var text = File.ReadAllText(PathOf(name));
            if (!Parse(text, out _, out _)) return string.Format(Tr("PresetStore.CouldntRead"), name);
            return TownOfHostL.Modules.SettingShare.Copy(Encode(text), name, later);
        }
        catch (Exception e) { return string.Format(Tr("SettingCode.CouldntMake"), e.Message); }
    }

    // コピーしてあるコードを、今の設定に当てずにプリセットとして保存する。
    // 名前が空なら「Code」「Code_2」… と空いている名前を付ける。同じ名前が既にあれば上書きしない
    public static string SaveCode(string name, Action<string> later)
        => TownOfHostL.Modules.SettingShare.Resolve(TownOfHostL.Modules.SettingShare.Clipboard, code => SaveCodeNow(name, code), later);

    private static string SaveCodeNow(string name, string copied)
    {
        string text = Pasted(copied, out var foreign, out var label);
        if (!Parse(text, out var values, out var vanilla, out var spawns)) return Tr("SettingCode.NotACode");
        if (string.IsNullOrEmpty(name))
        {
            var auto = name = label ?? "Code";
            for (int n = 2; File.Exists(PathOf(name)) && n < 1000; n++) name = $"{auto}_{n}";
        }
        if (!ValidName(name)) return Tr("PresetStore.BadName");
        if (File.Exists(PathOf(name))) return string.Format(Tr("PresetStore.AlreadyExists"), name);
        // 受け取った文をそのまま書かず、読めた行だけで書き直す
        var sb = new StringBuilder();
        sb.Append(Header).Append('\n');
        AppendDescription(sb, DescriptionOf(text));
        sb.Append(TownOfHostL.Modules.PackNeeds.LineOf(text));
        if (foreign != null) sb.Append(ImportKey).Append(Uri.EscapeDataString(NoteOf(text, ImportKey))).Append('\n');
        foreach (var (key, value) in values)
            AppendValue(sb, key, value);
        if (vanilla != null) sb.Append(VanillaKey).Append('=').Append(vanilla).Append('\n');
        AppendSpawns(sb, spawns);
        try
        {
            Directory.CreateDirectory(Dir);
            File.WriteAllText(PathOf(name), sb.ToString());
            return string.Format(Tr("SettingCode.Saved"), name) + (foreign != null ? " " + foreign : "");
        }
        catch (Exception e) { return string.Format(Tr("PresetStore.CouldntSave"), e.Message); }
    }

    // 書くのは短い形 (SettingCode)。書けない物があった時だけ、前の形 (文を縮めた物) にする
    private static string Encode(string text)
    {
        try
        {
            var code = SettingCode.Pack(text, CodeTable, KeyOfHash);
            // 自分で読み直して、設定が 1 つも変わっていない時だけ使う
            if (SameSettings(text, SettingCode.Unpack(code, CodeTable, KeyOfHash, RoleOfHash))) return code;
            Logger.Warn("短いコードにすると変わる設定があるので、長いコードにします", "SettingCode");
        }
        catch (Exception e) { Logger.Warn($"短いコードを作れません: {e.Message}", "SettingCode"); }
        return EncodeLong(text);
    }

    private static bool SameSettings(string a, string b)
        => Parse(a, out var va, out var la, out var sa) && Parse(b, out var vb, out var lb, out var sb)
            && la == lb && va.Count == vb.Count && sa.Count == sb.Count && va.All(v => vb.TryGetValue(v.Key, out int x) && x == v.Value);

    private static uint[] _codeTable;
    private static uint[] CodeTable
    {
        get
        {
            if (_codeTable != null) return _codeTable;
            using var s = TownOfHostL.Modules.EmbeddedText.Open("TownOfHost_L.Resources.CodeKeys.bin");
            using var ms = new MemoryStream();
            s.CopyTo(ms);
            return _codeTable = SettingCode.ReadTable(ms.ToArray());
        }
    }

    private static Dictionary<uint, string> _keyOfHash;
    /// <summary>設定を作り直した時 (パックを足した後など)</summary>
    internal static void ForgetKeys() => _keyOfHash = null;
    private static string KeyOfHash(uint hash)
    {
        if (_keyOfHash == null)
        {
            _keyOfHash = new Dictionary<uint, string>();
            foreach (var o in Stored())
                if (!_keyOfHash.TryAdd(SettingCode.Hash(o.Key), o.Key)) Logger.Warn($"コードの印が重なっています: {o.Key} と {_keyOfHash[SettingCode.Hash(o.Key)]}", "SettingCode");
        }
        return _keyOfHash.GetValueOrDefault(hash);
    }
    private static string RoleOfHash(string key, uint hash) => OptionItem.TryGetByKey(key, out var o) && o is FilterOptionItem f ? f.NameByHash(hash) : null;

    private static string EncodeLong(string text)
    {
        using var ms = new MemoryStream();
        using (var z = new DeflateStream(ms, System.IO.Compression.CompressionLevel.Optimal, true))
        {
            var raw = Encoding.UTF8.GetBytes(text);
            z.Write(raw, 0, raw.Length);
        }
        return CodePrefix + Convert.ToBase64String(ms.ToArray()).TrimEnd('=').Replace('+', '-').Replace('/', '_');
    }

    // コピーしてあるコードを読む (ロビーのホストだけ)
    public static string PasteCode(Action<string> later)
    {
        if (!CanLoad) return Tr("PresetPage.OnlyHost");
        return TownOfHostL.Modules.SettingShare.Resolve(TownOfHostL.Modules.SettingShare.Clipboard, code => TownOfHostL.Modules.PackNeeds.Run(Pasted(code, out _, out _), () => PasteCodeNow(code), later, true), later);
    }

    // パックを入れた後は読める設定が増えるので、コードから読み直す
    private static string PasteCodeNow(string code)
    {
        if (!CanLoad) return Tr("PresetPage.OnlyHost");
        string text = Pasted(code, out var foreign, out _);
        if (!Parse(text, out var values, out var vanilla, out var spawns)) return Tr("SettingCode.NotACode");
        int changed = Apply(values, vanilla, spawns);
        return string.Format(Tr("SettingCode.Loaded"), changed) + (foreign != null ? " " + foreign : "");
    }

    // コピーしてある物を中身の文へ。TOHL のコードでなければ、他の MOD の書き出しの文字列として読む (foreign = 写した結果・label = どの MOD か)
    private static string Pasted(string copied, out string foreign, out string label)
    {
        foreign = label = null;
        try
        {
            return Decode(copied) ?? ForeignImport.FromString(copied, out foreign, out label);
        }
        catch (Exception) { return null; }
    }

    // コードを中身の文へ。コードでなければ null
    private static string Decode(string code)
    {
        if (string.IsNullOrEmpty(code)) return null;
        code = code.Trim();
        if (code.Length <= MaxCodeChars && code.StartsWith(SettingCode.Prefix, StringComparison.Ordinal)) return SettingCode.Unpack(code, CodeTable, KeyOfHash, RoleOfHash);
        if (code.Length > MaxCodeChars || !code.StartsWith(CodePrefix, StringComparison.Ordinal)) return null;
        var b64 = code[CodePrefix.Length..].Replace('-', '+').Replace('_', '/');
        b64 = b64.PadRight(b64.Length + (4 - b64.Length % 4) % 4, '=');
        using var z = new DeflateStream(new MemoryStream(Convert.FromBase64String(b64)), CompressionMode.Decompress);
        using var outMs = new MemoryStream();
        var buf = new byte[4096];
        int n;
        while ((n = z.Read(buf, 0, buf.Length)) > 0)
        {
            outMs.Write(buf, 0, n);
            if (outMs.Length > MaxText) return null;
        }
        return Encoding.UTF8.GetString(outMs.ToArray());
    }

    private static string Tr(string key) => Translator.GetString(key);
}
