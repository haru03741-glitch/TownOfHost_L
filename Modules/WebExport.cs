#if DEBUG
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using TownOfHostL.Roles.Core;
using TownOfHostL.Core.Modes;
using UnityEngine;

namespace TownOfHostL.Modules;

/// <summary>
/// Web サイト (web/) の役職一覧とプリセット作りに使うデータを、今の版の設定と役職から書き出す (開発用)。
/// 値は「何番目の選択肢か」の番号で持つ。ゲームの書き出し (OptionSerializer) と同じキー・同じ番号なので、Web で作った文字列をそのまま読み込める
/// </summary>
public static class WebExport
{
    public static string Run(string dir)
    {
        if (OptionItem.HasRemoteValues) return "他のホストの部屋にいる間は書き出せません";
        // メニューへ進む前 (本編の言語の準備の前) でも、設定を作ってから書き出す
        Translator.ForcedLang = SupportedLangs.Japanese;
        try { return Export(dir); }
        finally { Translator.ForcedLang = null; }
    }

    private static string Export(string dir)
    {
        Directory.CreateDirectory(dir);
        var json = new JsonSerializerOptions { WriteIndented = false, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };
        void Write(string file, string name, object data)
            => File.WriteAllText(Path.Combine(dir, file),
                "// TOHL のゲームから書き出したデータ (Modules/WebExport.cs)。手で直さない\n"
                + $"window.{name} = " + JsonSerializer.Serialize(data, json) + ";\n");
        var meta = new Dictionary<string, object>
        {
            ["version"] = Main.PluginVersion,
            ["exported"] = DateTime.Now.ToString("yyyy-MM-dd"),
        };
        // 役職が初めて入った版 (git のタグから)。未公開の役職は Web が GitHub の最新リリースを見て出す
        Versions = RoleVersions.Load(out var verNote);
        if (Versions != null) meta["released"] = Versions.Released;

        // 役職は起動してすぐ (設定より前) にそろう
        var roles = Roles();
        Write("roles.js", "TOHL_ROLES", new Dictionary<string, object> { ["meta"] = meta, ["roles"] = roles });

        // コマンドの一覧 (ゲームの /h と役職辞典のコマンドの欄と同じ分け方)
        var commands = ChatCommandTable.ForDictionary(forWeb: true).Select(c => new Dictionary<string, object>
        {
            ["n"] = c.Name,
            ["a"] = c.Aliases,
            ["u"] = Plain(c.Usage),
            ["h"] = Plain(c.Help),
            ["w"] = c.Audience,
            ["wn"] = Plain(c.AudienceName),
            ["wc"] = "#" + c.AudienceColor,
            ["c"] = Plain(c.CategoryName),
            ["cc"] = "#" + c.CategoryColor,
        }).ToList();
        Write("commands.js", "TOHL_COMMANDS", new Dictionary<string, object> { ["meta"] = meta, ["commands"] = commands });

        // 設定は本編の言語の準備ができた後 (メニューに着いた時) に作られる。メニューへ進めない写しでは、ここで作る
        if (!TownOfHostL.Options.IsLoaded)
        {
            try { TownOfHostL.Options.Load(); }
            catch (Exception ex) { Logger.Warn($"設定を作れませんでした: {ex}", nameof(WebExport)); }
        }
        if (!TownOfHostL.Options.IsLoaded) return $"roles={roles.Count} (設定を作れなかったので書き出しません) -> {dir} {verNote}";
        // TOHL_WEB_LEGACY=1: リリース済みの版に合わせて書き出す (0〜560・∞ の目盛りの前の目盛り・属性の選ぶ画面の前の並び・
        // 一緒に出る/出ない役職の設定なし)。Web のプリセットの番号を、遊んでいる版と合わせるため
        Legacy = Environment.GetEnvironmentVariable("TOHL_WEB_LEGACY") == "1";
        var undo = Legacy ? ToLegacyScale() : null;
        List<Dictionary<string, object>> opts;
        try { opts = Options(); }
        finally { undo?.Invoke(); Legacy = false; }
        if (undo != null) verNote += " (前の目盛りで書き出しました)";
        meta["tabs"] = Enum.GetNames(typeof(TabGroup)).ToDictionary(t => t, t => Plain(Translator.GetString("MenuCat." + t)));
        Write("options.js", "TOHL_OPTIONS", new Dictionary<string, object> { ["meta"] = meta, ["options"] = opts });
        return $"roles={roles.Count} options={opts.Count} -> {dir} {verNote}"
            + (Translator.WebMissing.Count > 0 ? " 本編の文字が引けなかった: " + string.Join(",", Translator.WebMissing) : "");
    }

    private static List<Dictionary<string, object>> Options()
    {
        var list = new List<Dictionary<string, object>>();
        var all = OptionItem.AllOptions;
        OptionItem.BeginRemoteValues();
        try
        {
            foreach (var o in all)
            {
                if (o is PresetOptionItem) continue;
                if (Legacy && o.Name is "RoleComboWith" or "RoleComboWithout") continue;
                var values = Choices(o);
                var d = new Dictionary<string, object>
                {
                    ["k"] = o.Key,
                    ["n"] = Plain(o.GetName(disableColor: true)),
                    ["t"] = o.Tab.ToString(),
                    ["d"] = o.DefaultValue,
                };
                if (o.Parent != null) d["p"] = o.Parent.Key;
                if (values != null) d["v"] = values;
                var menu = TownOfHostL.SettingsUI.MenuOpt.Of(o);
                if (menu.IsToggle) d["b"] = 1;
                if (o is TextOptionItem || values == null) d["x"] = 1;
                // 枠をまたいで 1 つの値を持つ設定 (プリセットのコードに入らない)
                if (o.IsSingleValue) d["s"] = 1;
                // 今のモード (標準) の設定画面に出ない
                // (前の版では、属性の選ぶ画面で隠している「属性を付与する」の下の設定も、一覧に並んでいた)
                if (!o.IsShown() && !(Legacy && o.Parent?.PickToggles != null)) d["hid"] = 1;
                if (o.IsHeader) d["h"] = 1;
                if (o.IsFixValue) d["fix"] = 1;
                if (o.GameMode != CustomGameMode.Standard) d["m"] = o.GameMode == CustomGameMode.All ? "All" : o.GameMode.ToString();
                if (o.NameColor != Color.white) d["c"] = "#" + ColorUtility.ToHtmlStringRGB(o.NameColor);
                var role = RoleOf(o);
                if (role != null) d["r"] = role;
                if (Translator.HasString(o.Name + "InfoLong")) d["i"] = Plain(Translator.GetString(o.Name + "InfoLong", o.ReplacementDictionary));
                // 役職の設定 (役職の出る確率の設定とその下の設定) は、その役職の版で出し分ける
                string owner = null;
                for (var p = o; p != null && owner == null; p = p.Parent) owner = RoleOf(p);
                list.Add(owner != null ? Gate(d, owner, o.Key) : d);
            }
        }
        finally { OptionItem.EndRemoteValues(); }
        return list;
    }

    // 番号ごとの表示。値を持たない設定は null
    private static bool Legacy;

    /// <summary>数の設定の目盛りを、0〜560・∞ にする前の目盛りへ一時的に戻す。戻す関数を返す</summary>
    private static Action ToLegacyScale()
    {
        var setDefault = typeof(OptionItem).GetProperty(nameof(OptionItem.DefaultValue)).GetSetMethod(true);
        var back = new List<Action>();
        foreach (var o in OptionItem.AllOptions)
        {
            int def = o.DefaultValue;
            if (o is FloatOptionItem f && f.LegacyRule != null)
            {
                var now = f.Rule;
                float v = now.GetValueByIndex(def);
                f.Rule = f.LegacyRule;
                setDefault.Invoke(o, new object[] { f.Rule.GetNearestIndex(v) });
                back.Add(() => { f.Rule = now; setDefault.Invoke(o, new object[] { def }); });
            }
            else if (o is IntegerOptionItem it && it.LegacyRule != null)
            {
                var now = it.Rule;
                int v = now.GetValueByIndex(def);
                it.Rule = it.LegacyRule;
                setDefault.Invoke(o, new object[] { it.Rule.GetNearestIndex(v) });
                back.Add(() => { it.Rule = now; setDefault.Invoke(o, new object[] { def }); });
            }
        }
        return () => { foreach (var b in back) b(); };
    }

    private static List<string> Choices(OptionItem o)
    {
        if (o is TextOptionItem) return null;
        int count = TownOfHostL.SettingsUI.MenuOpt.Of(o).Count;
        if (count <= 0) return null;
        if (o is BooleanOptionItem)
            return new() { Plain(Translator.GetString("ColoredOff")), Plain(Translator.GetString("ColoredOn")) };
        var values = new List<string>(count);
        for (int i = 0; i < count; i++)
        {
            OptionItem.SetRemoteValue(o.Index, i);
            string text;
            try { text = Plain(o.GetString()); }
            catch { text = i.ToString(); }
            values.Add(text);
        }
        OptionItem.SetRemoteValue(o.Index, o.DefaultValue);
        return values;
    }

    private static string RoleOf(OptionItem o)
    {
        foreach (var (role, opt) in TownOfHostL.Options.CustomRoleSpawnChances)
            if (opt == o) return role.ToString();
        return null;
    }

    private static List<Dictionary<string, object>> Roles()
    {
        var list = new List<Dictionary<string, object>>();
        var chances = TownOfHostL.Options.IsLoaded ? TownOfHostL.Options.CustomRoleSpawnChances : null;
        IEnumerable<CustomRoles> all = chances != null ? chances.Keys : Enum.GetValues<CustomRoles>();
        foreach (var role in all)
        {
            try
            {
                if (role is CustomRoles.NotAssigned || role >= CustomRoles.MaxAddon) continue;
                if (role.IsDontShowOptionRole() && !role.IsVanilla()) continue;
                if (IsAlias(role, chances != null)) continue;
                // 他のモード (かくれんぼ・キャッチキャット・タスクバトル) だけの役職
                var id = role.ToString();
                if (chances == null && (id.StartsWith("HAS") || id.StartsWith("CC") || id.StartsWith("TaskPlayer"))) continue;
                if (!Translator.HasString(id)) continue;
                string name;
                try { name = Plain(Utils.GetRoleName(role)); }
                catch { name = Plain(Translator.GetString(id)); }
                if (name.Length == 0) continue;
                // 3 匹で 1 組の役職は、1 匹目の名前ではなく組の名前で載せる
                if (id == "TheFirstLittlePig") name = "三匹の仔豚";
                var team = role.IsAddOn() || role.IsOtherAddOn() || role == CustomRoles.Lovers ? "AddOn"
                    : role.GetCustomRoleTypes() switch
                    {
                        CustomRoleTypes.Impostor => "Impostor",
                        CustomRoleTypes.Madmate => "Madmate",
                        CustomRoleTypes.Neutral => "Neutral",
                        CustomRoleTypes.Unit => "Unit",
                        _ => "Crewmate",
                    };
                var d = new Dictionary<string, object>
                {
                    ["id"] = id,
                    ["n"] = name,
                    ["team"] = team,
                    ["c"] = "#" + ColorUtility.ToHtmlStringRGB(Utils.GetRoleColor(role)),
                };
                if (role.IsVanilla()) d["vanilla"] = 1;
                // 属性の種類 (Web で「バフ属性」「デバフ属性」に分ける)
                if (team == "AddOn") d["g"] = role.IsBuffAddOn() ? "Buff" : role.IsDebuffAddOn() ? "Debuff" : "Other";
                var from = RoleFrom.Get(role);
                if (from != From.None) d["f"] = Plain(RoleFrom.GetText(from)).Replace("From:", "");
                if (chances != null && chances.TryGetValue(role, out var opt))
                {
                    d["k"] = opt.Key;
                    if (opt.GameMode != CustomGameMode.Standard) d["m"] = opt.GameMode == CustomGameMode.All ? "All" : opt.GameMode.ToString();
                }
                if (Translator.HasString(id + "Info")) d["s"] = Plain(Translator.GetString(id + "Info"));
                if (Translator.HasString(id + "InfoLong")) d["l"] = Plain(Translator.GetString(id + "InfoLong"));
                list.Add(Gate(d, id, id));
            }
            catch (Exception ex) { Logger.Warn($"{role} を書き出せませんでした: {ex}", nameof(WebExport)); }
        }
        return list;
    }

    // 一覧で元の役職と同じ名前で 2 つ並ぶ役職 (CustomRolesHelper.AliasOf)。設定がまだ無い時は、設定を見ない所だけで決める
    private static bool IsAlias(CustomRoles role, bool hasOptions)
    {
        if (hasOptions) return role.AliasOf() != CustomRoles.NotAssigned;
        if ((TownOfHostL.Roles.AddOns.AddOnList.Get(role)?.StandsFor ?? CustomRoles.NotAssigned) != CustomRoles.NotAssigned) return true;
        return role.IsVanilla() && Enum.TryParse<CustomRoles>("Normal" + role, out var normal)
            && Translator.GetString(normal.ToString()) == Translator.GetString(role.ToString());
    }

    // ---------- 未公開の役職 ----------
    // Web (release.js) は GitHub の最新リリースの版を見て、それより新しい版の役職を出さない。
    // 書き出した時の最新のタグより新しい役職 (= まだどのタグにも無い役職) は、名前や説明がファイルに素のまま載らないよう
    // {z: 版, h: id のハッシュ, d: 中身を base64} にして、リリースされた時に Web が中身を開く
    private static RoleVersions Versions;

    private static Dictionary<string, object> Gate(Dictionary<string, object> d, string roleId, string hashKey)
    {
        if (Versions == null) return d;
        var v = Versions.Of(roleId);
        if (RoleVersions.Compare(v, Versions.Released) <= 0)
        {
            // 最新のタグの役職は、タグだけ先に打ってリリースがまだの時に隠せるよう版を付ける
            // 設定は "v" が選択肢の一覧なので、版は "ver" に書く (前は "v" に書いて選択肢を消していた)
            if (RoleVersions.Compare(v, Versions.Released) == 0 || d.ContainsKey("id")) d[d.ContainsKey("id") ? "v" : "ver"] = v;
            return d;
        }
        var body = JsonSerializer.Serialize(d, new JsonSerializerOptions { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping });
        return new Dictionary<string, object>
        {
            ["z"] = v,
            ["h"] = Hash(hashKey),
            ["d"] = Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes(body)),
        };
    }

    // FNV-1a (32 bit) を UTF-16 の 1 文字ずつ。release.js の hash() と同じ
    private static string Hash(string s)
    {
        uint h = 2166136261;
        foreach (var c in s) { h ^= c; h *= 16777619; }
        return h.ToString("x8");
    }

    private sealed class RoleVersions
    {
        public string Released;   // 書き出した時の最新のタグ (例 1.0.7)
        public string Next;       // まだどのタグにも無い役職の版 (最新のタグの次: 1.0.8)
        public Dictionary<string, string> First = new();

        public string Of(string id) => First.TryGetValue(id, out var v) ? v : Next;

        public static int Compare(string a, string b)
        {
            var x = Parse(a); var y = Parse(b);
            for (int i = 0; i < 3; i++) if (x[i] != y[i]) return x[i].CompareTo(y[i]);
            return 0;
        }
        private static int[] Parse(string v)
        {
            var m = System.Text.RegularExpressions.Regex.Matches(v ?? "", @"\d+");
            return new[] { 0, 1, 2 }.Select(i => i < m.Count && int.TryParse(m[i].Value, out var n) ? n : 0).ToArray();
        }

        // このファイルの置き場所 (ビルドした時のソースの場所) から、リポジトリを見つける
        private static string Repo([System.Runtime.CompilerServices.CallerFilePath] string self = "")
            => string.IsNullOrEmpty(self) ? null : Path.GetDirectoryName(Path.GetDirectoryName(self));

        private static string Git(string repo, string args, int ms = 15000)
        {
            var psi = new System.Diagnostics.ProcessStartInfo("git", $"-C \"{repo}\" {args}")
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                StandardOutputEncoding = System.Text.Encoding.UTF8,
            };
            psi.Environment["GIT_TERMINAL_PROMPT"] = "0";
            using var p = System.Diagnostics.Process.Start(psi);
            var outTask = p.StandardOutput.ReadToEndAsync();
            p.StandardError.ReadToEndAsync();
            if (!p.WaitForExit(ms)) { try { p.Kill(); } catch { } return null; }
            return p.ExitCode == 0 ? outTask.Result : null;
        }

        private static HashSet<string> EnumNames(string src)
        {
            var set = new HashSet<string>();
            var m = System.Text.RegularExpressions.Regex.Match(src ?? "", @"public enum CustomRoles\s*\{(.*?)\n\}", System.Text.RegularExpressions.RegexOptions.Singleline);
            if (!m.Success) return set;
            var body = System.Text.RegularExpressions.Regex.Replace(m.Groups[1].Value, @"//[^\n]*|/\*.*?\*/", "", System.Text.RegularExpressions.RegexOptions.Singleline);
            body = System.Text.RegularExpressions.Regex.Replace(body, @"=[^,\n]*", "");
            foreach (System.Text.RegularExpressions.Match n in System.Text.RegularExpressions.Regex.Matches(body, @"[A-Za-z_]\w*")) set.Add(n.Value);
            return set;
        }

        public static RoleVersions Load(out string note)
        {
            note = "";
            try
            {
                var repo = Repo();
                // ビルドの PathMap で元の場所が分からない時は、環境変数 TOHL_REPO でリポジトリの場所を渡せる
                if (repo == null || !Directory.Exists(Path.Combine(repo, ".git"))) repo = Environment.GetEnvironmentVariable("TOHL_REPO");
                if (repo == null || !Directory.Exists(Path.Combine(repo, ".git"))) { note = "(git のリポジトリが見つからないので、役職の版を付けません)"; return null; }
                // GitHub でリリースを作った時にできたタグも取ってくる (つながらなければ手元のタグだけ)
                Git(repo, "fetch --tags --quiet", 20000);
                var tags = (Git(repo, "tag --list v*") ?? "").Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                    .Where(t => System.Text.RegularExpressions.Regex.IsMatch(t, @"^v\d+\.\d+\.\d+$"))
                    .OrderBy(t => t, Comparer<string>.Create(Compare)).ToList();
                if (tags.Count == 0) { note = "(v から始まるタグが無いので、役職の版を付けません)"; return null; }
                var rv = new RoleVersions { Released = tags[^1][1..] };
                var x = Parse(rv.Released);
                rv.Next = $"{x[0]}.{x[1]}.{x[2] + 1}";
                foreach (var t in tags)
                    foreach (var n in EnumNames(Git(repo, $"show {t}:Roles/Core/CustomRoleManager.cs")))
                        rv.First.TryAdd(n, t[1..]);
                int soon = Enum.GetNames<CustomRoles>().Count(n => !rv.First.ContainsKey(n));
                note = $"(最新のタグ v{rv.Released}・まだタグに無い役職 {soon} 個は v{rv.Next} 扱いで隠す)";
                return rv;
            }
            catch (Exception ex)
            {
                note = "(役職の版を調べられませんでした: " + ex.Message + ")";
                return null;
            }
        }
    }

    // 色・大きさなどのタグを外し、改行だけ残す
    private static string Plain(string s)
        => string.IsNullOrEmpty(s) ? "" : System.Text.RegularExpressions.Regex.Replace(s, "<[^>]*>", "").Replace("\r", "").Trim();
}
#endif
