using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using HarmonyLib;
using TownOfHostL.Roles;
using TownOfHostL.Roles.Core;
using TownOfHostL.SettingsUI;

namespace TownOfHostL.Modules;

/// <summary>
/// おまかせのプリセット: 役職と人数ごとの構成を、バランスよく自動で組む (サイトの「プリセット作成」の「おまかせ」と同じ考え方。web/app.js の autoPreset)。
/// ・方針: バランス (ふつう)・かんたん (はじめての人が多い部屋。設定の少ない役職・ニュートラル少なめ)・わいわい (ニュートラルと属性多め)
/// ・作る: 役職の出現率を全部 0 にしてから、陣営ごとに決まった数の役職を選んで 100% (最大数 1) にする。
///   「人数ごとの構成」を ON にし、3〜15 人の陣営の人数を方針の表で入れる (インポスターの数もこれで決まる)。ほかの設定はそのまま
/// ・整える: 今の役職はそのまま、人数ごとの構成を方針の表にし、足りない陣営に役職を足し、勝率がとびぬけた役職を外し、最大数を 1 にする
/// ・役職の選び方: 鯖の役職の勝率 (GET /web/rolestats の通常モード) で、陣営の平均に近い役職ほど選ばれやすい。勝率が取れなければ同じ重さ
/// ・毎試合入れ替え: ON にすると、試合が終わってロビーへ戻るたびに、方針はそのまま役職を選び直す
/// ・変える前の設定は覚えておき「戻す」で戻せる。変える前にプリセットのバックアップも作る (PresetBackup)
/// 方針と毎試合入れ替えは TOHL_DATA/autopreset.txt に残す
/// </summary>
public static class AutoPreset
{
    private const string Tag = "AutoPreset";
    public enum Style { Balance, Easy, Party }

    static readonly string ConfigPath = Path.GetFullPath("./TOHL_DATA/autopreset.txt");
    static bool loaded;
    static Style style;
    static bool reroll;

    public static Style CurrentStyle { get { Load(); return style; } set { Load(); style = value; SaveConfig(); } }
    public static bool RerollEachGame { get { Load(); return reroll; } set { Load(); reroll = value; SaveConfig(); } }
    public static string StyleName(Style s) => Translator.GetString($"AutoPreset.Style.{s}");

    static void Load()
    {
        if (loaded) return;
        loaded = true;
        try
        {
            if (!File.Exists(ConfigPath)) return;
            foreach (var line in File.ReadAllLines(ConfigPath))
            {
                var kv = line.Split('=', 2);
                if (kv.Length != 2) continue;
                if (kv[0] == "style" && Enum.TryParse<Style>(kv[1].Trim(), out var s)) style = s;
                if (kv[0] == "reroll") reroll = kv[1].Trim() == "1";
            }
        }
        catch (Exception e) { Logger.Warn($"おまかせの設定を読めません: {e.Message}", Tag); }
    }

    static void SaveConfig()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(ConfigPath));
            File.WriteAllText(ConfigPath, $"style={style}\nreroll={(reroll ? 1 : 0)}\n");
        }
        catch (Exception e) { Logger.Warn($"おまかせの設定を残せません: {e.Message}", Tag); }
    }

    // ---- 方針ごとの数 ----

    /// <summary>人数 n の時の陣営の人数 (インポスター・マッド・ニュートラル)。クルーの役職は残りから</summary>
    public static (int imp, int mad, int neu) Teams(int n, Style s)
    {
        int imp = n <= 6 ? 1 : n <= 10 ? 2 : 3;
        int mad, neu;
        switch (s)
        {
            case Style.Easy:
                mad = n >= 11 ? 1 : 0;
                neu = n >= 10 ? 1 : 0;
                break;
            case Style.Party:
                mad = n >= 12 ? 2 : n >= 7 ? 1 : 0;
                neu = n >= 12 ? 3 : n >= 9 ? 2 : n >= 5 ? 1 : 0;
                break;
            default:
                mad = n >= 13 ? 2 : n >= 8 ? 1 : 0;
                neu = n >= 11 ? 2 : n >= 6 ? 1 : 0;
                break;
        }
        return (imp, mad, neu);
    }

    /// <summary>クルーの役職の最少と最多 (残りの人数 rest から)</summary>
    public static (int min, int max) CrewRange(int rest, Style s) => s switch
    {
        Style.Easy => (rest / 3, Math.Max(rest / 3, rest * 2 / 3)),
        Style.Party => (rest, rest),
        _ => (rest / 2, rest),
    };

    /// <summary>陣営ごとに選ぶ役職の数 (人数より多めに選び、試合ごとに違う役職が出るようにする)</summary>
    static int PoolSize(CustomRoleTypes t, Style s) => (t, s) switch
    {
        (CustomRoleTypes.Impostor, Style.Easy) => 3,
        (CustomRoleTypes.Impostor, Style.Party) => 5,
        (CustomRoleTypes.Impostor, _) => 4,
        (CustomRoleTypes.Madmate, Style.Easy) => 1,
        (CustomRoleTypes.Madmate, Style.Party) => 3,
        (CustomRoleTypes.Madmate, _) => 2,
        (CustomRoleTypes.Neutral, Style.Easy) => 2,
        (CustomRoleTypes.Neutral, Style.Party) => 5,
        (CustomRoleTypes.Neutral, _) => 3,
        (CustomRoleTypes.Crewmate, Style.Easy) => 7,
        (CustomRoleTypes.Crewmate, Style.Party) => 12,
        _ => 10,
    };

    // 属性: (良い属性の数, 悪い属性の数, 出現率の目盛り (10% 刻み))
    static (int buff, int debuff, int chance) AddOns(Style s) => s switch
    {
        Style.Easy => (0, 0, 0),
        Style.Party => (3, 2, 4),
        _ => (1, 1, 2),
    };

    // ---- 役職の候補 ----

    sealed class Cand
    {
        public CustomRoles Role;
        public IntegerOptionItem Chance;
        public OptionItem Count;
        public CustomRoleTypes Team;
        public bool AddOn, Buff;
        public double Weight = 1;
    }

    static TabGroup? TabOf(CustomRoleTypes t) => t switch
    {
        CustomRoleTypes.Impostor => TabGroup.ImpostorRoles,
        CustomRoleTypes.Madmate => TabGroup.MadmateRoles,
        CustomRoleTypes.Crewmate => TabGroup.CrewmateRoles,
        CustomRoleTypes.Neutral => TabGroup.NeutralRoles,
        _ => null,
    };
    static readonly CustomRoleTypes[] MainTeams = { CustomRoleTypes.Impostor, CustomRoleTypes.Madmate, CustomRoleTypes.Crewmate, CustomRoleTypes.Neutral };

    static bool InStandard(OptionItem o) => o != null && !o.IsHidden && (o.GameMode == CustomGameMode.Standard || o.GameMode == CustomGameMode.All);

    /// <summary>おまかせで選べる役職 (通常モードで出る・本編そのままの役職と組の役職は入れない)</summary>
    static List<Cand> Candidates(Style s)
    {
        var list = new List<Cand>();
        foreach (var (role, opt) in Options.CustomRoleSpawnChances)
        {
            if (!InStandard(opt)) continue;
            Options.CustomRoleCounts.TryGetValue(role, out var count);
            if (role.IsAddOn())
            {
                if (opt.Tab != TabGroup.Addons) continue;
                list.Add(new Cand { Role = role, Chance = opt, Count = count, AddOn = true, Buff = role.IsBuffAddOn() });
                continue;
            }
            if (role >= CustomRoles.StartAddon || role.IsNormalVanillaRole() || role.IsFixedCountRole()) continue;
            var team = MainTeams.FirstOrDefault(t => TabOf(t) == opt.Tab, CustomRoleTypes.Unit);
            if (team == CustomRoleTypes.Unit) continue;
            list.Add(new Cand { Role = role, Chance = opt, Count = count, Team = team });
        }
        Weigh(list, s);
        return list;
    }

    // 勝率から重さを付ける。陣営の平均に近いほど重い (かんたんは設定の少ない役職も重くする)
    static void Weigh(List<Cand> list, Style s)
    {
        var st = Stats;
        foreach (var team in MainTeams)
        {
            var inTeam = list.Where(c => !c.AddOn && c.Team == team).ToList();
            var known = inTeam.Where(c => st != null && st.TryGetValue(c.Role.ToString(), out var v) && v.g >= 8).ToList();
            double avg = known.Count >= 3 ? known.Average(c => Rate(st[c.Role.ToString()])) : 0;
            foreach (var c in inTeam)
            {
                double w = 0.7;
                if (known.Count >= 3 && st.TryGetValue(c.Role.ToString(), out var v) && v.g >= 8)
                {
                    double d = (Rate(v) - avg) / 0.15;
                    w = Math.Max(0.12, Math.Exp(-d * d));
                }
                if (s == Style.Easy)
                {
                    int opts = c.Chance.Children?.Count(o => o != c.Count) ?? 0;
                    w /= 1 + Math.Max(0, opts - 2) * 0.5;
                }
                c.Weight = w;
            }
        }
    }

    static double Rate((int g, int w) v) => (v.w + 1.0) / (v.g + 2.0);

    // 重さで、重ならずに k 個選ぶ
    static List<Cand> Pick(IEnumerable<Cand> from, int k, Random rnd)
    {
        var pool = from.ToList();
        var got = new List<Cand>();
        while (got.Count < k && pool.Count > 0)
        {
            double sum = pool.Sum(c => c.Weight), r = rnd.NextDouble() * sum;
            int i = 0;
            for (; i < pool.Count - 1; i++) { r -= pool[i].Weight; if (r <= 0) break; }
            got.Add(pool[i]);
            pool.RemoveAt(i);
        }
        return got;
    }

    // ---- 勝率 (鯖から 1 回だけ取る) ----

    static Dictionary<string, (int g, int w)> stats;
    static bool fetching;
    static readonly HttpClient http = new() { Timeout = TimeSpan.FromSeconds(8) };
    static Dictionary<string, (int g, int w)> Stats { get { FetchStats(); return stats; } }

    /// <summary>勝率をまだ取っていなければ取りに行く (プリセットの頁を開いた時にも呼ぶ)</summary>
    public static void FetchStats()
    {
        if (stats != null || fetching || !BugReport.SendsToDeveloper) return;
        fetching = true;
        _ = System.Threading.Tasks.Task.Run(async () =>
        {
            try
            {
                var json = await http.GetStringAsync(BugReport.RelayUrl + "/web/rolestats").ConfigureAwait(false);
                using var doc = JsonDocument.Parse(json);
                var d = new Dictionary<string, (int, int)>();
                if (doc.RootElement.TryGetProperty("stats", out var s) && s.TryGetProperty("Standard", out var m) && m.TryGetProperty("roles", out var roles))
                    foreach (var p in roles.EnumerateObject())
                        d[p.Name] = (p.Value.TryGetProperty("g", out var g) ? g.GetInt32() : 0, p.Value.TryGetProperty("w", out var w) ? w.GetInt32() : 0);
                stats = d;
                Logger.Info($"役職の勝率を取りました ({d.Count} 役職)", Tag);
            }
            catch (Exception e) { Logger.Warn($"役職の勝率を取れません (同じ重さで選びます): {e.Message}", Tag); }
            finally { fetching = false; }
        });
    }

    // ---- 作る・整える・戻す ----

    static Dictionary<string, int> undo;
    public static bool CanUndo => undo != null;

    static void SetComposition(Dictionary<string, int> v, Style s)
    {
        if (PlayerCountComposition.Enabled != null) v[PlayerCountComposition.Enabled.Key] = 1;
        for (int n = PlayerCountComposition.MinPlayers; n <= PlayerCountComposition.MaxPlayers; n++)
        {
            var (imp, mad, neu) = Teams(n, s);
            int rest = Math.Max(0, n - imp - mad - neu);
            var (cmin, cmax) = CrewRange(rest, s);
            void Put(CustomRoleTypes t, int min, int max)
            {
                var o = PlayerCountComposition.OptionsOf(n, t);
                if (o == null) return;
                v[o.Value.min.Key] = min;
                v[o.Value.max.Key] = max;
            }
            Put(CustomRoleTypes.Impostor, imp, imp);
            Put(CustomRoleTypes.Madmate, mad, mad);
            Put(CustomRoleTypes.Neutral, neu, neu);
            Put(CustomRoleTypes.Crewmate, cmin, cmax);
        }
    }

    static void TurnOn(Dictionary<string, int> v, Cand c, int chance)
    {
        v[c.Chance.Key] = chance;
        if (c.Count != null && !c.Role.IsFixedCountRole()) v[c.Count.Key] = 0;
    }

    static string Names(IEnumerable<Cand> cs) => string.Join("・", cs.Select(c => Translator.GetString(c.Role.ToString()).RemoveHtmlTags()));

    /// <summary>おまかせで作って今の設定に当てる。知らせの文を返す</summary>
    public static string Generate(bool rolesOnly = false)
    {
        if (!SettingsPages.CanEdit()) return Translator.GetString("PresetPage.OnlyHost");
        var s = CurrentStyle;
        var rnd = new Random();
        var cands = Candidates(s);
        var before = PresetStore.CurrentValues();
        var v = new Dictionary<string, int>(before);
        // 役職と属性の出現率を全部 0 にしてから選ぶ (組の役職・本編そのままの役職も止める)
        foreach (var (role, opt) in Options.CustomRoleSpawnChances)
            if (InStandard(opt) && opt.Tab is TabGroup.ImpostorRoles or TabGroup.MadmateRoles or TabGroup.CrewmateRoles or TabGroup.NeutralRoles or TabGroup.UnitRoles or TabGroup.Addons)
                v[opt.Key] = 0;
        var picked = new List<Cand>();
        foreach (var team in MainTeams)
            picked.AddRange(Pick(cands.Where(c => !c.AddOn && c.Team == team), PoolSize(team, s), rnd));
        var (buff, debuff, ach) = AddOns(s);
        var addons = Pick(cands.Where(c => c.AddOn && c.Buff), buff, rnd).Concat(Pick(cands.Where(c => c.AddOn && !c.Buff), debuff, rnd)).ToList();
        foreach (var c in picked) TurnOn(v, c, 10);
        foreach (var c in addons) TurnOn(v, c, ach);
        SetComposition(v, s);
        if (!rolesOnly) PresetBackup.Auto("auto");
        undo = before;
        int changed = PresetStore.ApplyValues(v);
        var sb = new StringBuilder();
        sb.AppendFormat(Translator.GetString("AutoPreset.Made"), StyleName(s), changed);
        foreach (var team in MainTeams)
        {
            var names = picked.Where(c => c.Team == team).ToList();
            if (names.Count > 0) sb.Append('\n').Append(Translator.GetString($"CustomRoleTypes.{team}")).Append(": ").Append(Names(names));
        }
        if (addons.Count > 0) sb.Append('\n').Append(Translator.GetString("AutoPreset.AddOns")).Append(": ").Append(Names(addons));
        Logger.Info(sb.ToString().Replace("\n", " / "), Tag);
        return sb.ToString();
    }

    /// <summary>今の役職を残したまま、方針に合わせて整える。知らせの文を返す</summary>
    public static string Rebalance()
    {
        if (!SettingsPages.CanEdit()) return Translator.GetString("PresetPage.OnlyHost");
        var s = CurrentStyle;
        var rnd = new Random();
        var cands = Candidates(s);
        var before = PresetStore.CurrentValues();
        var v = new Dictionary<string, int>(before);
        int Get(OptionItem o) => v.TryGetValue(o.Key, out var x) ? x : o.CurrentValue;
        var added = new List<Cand>();
        var removed = new List<Cand>();
        int capped = 0;
        var st = Stats;
        foreach (var team in MainTeams)
        {
            var inTeam = cands.Where(c => !c.AddOn && c.Team == team).ToList();
            var on = inTeam.Where(c => Get(c.Chance) > 0).ToList();
            // 勝率がとびぬけた役職 (20 試合以上で、陣営の平均から大きく外れる) を外す。ただし必要な数は残す
            int need = PoolSize(team, s);
            foreach (var c in on.Where(c => c.Weight < 0.2 && st != null && st.TryGetValue(c.Role.ToString(), out var x) && x.g >= 20).OrderBy(c => c.Weight).ToList())
            {
                if (on.Count <= need) break;
                v[c.Chance.Key] = 0;
                on.Remove(c);
                removed.Add(c);
            }
            // 足りない陣営に足す
            if (on.Count < need)
            {
                var more = Pick(inTeam.Where(c => !on.Contains(c)), need - on.Count, rnd);
                foreach (var c in more) TurnOn(v, c, 10);
                added.AddRange(more);
                on.AddRange(more);
            }
            // 同じ役職が何人も出ないように、最大数を 1 にする
            foreach (var c in on)
                if (c.Count != null && !c.Role.IsFixedCountRole() && Get(c.Count) > 0) { v[c.Count.Key] = 0; capped++; }
        }
        SetComposition(v, s);
        PresetBackup.Auto("rebalance");
        undo = before;
        int changed = PresetStore.ApplyValues(v);
        var sb = new StringBuilder();
        sb.AppendFormat(Translator.GetString("AutoPreset.Rebalanced"), StyleName(s), changed);
        if (added.Count > 0) sb.Append('\n').Append(Translator.GetString("AutoPreset.Added")).Append(": ").Append(Names(added));
        if (removed.Count > 0) sb.Append('\n').Append(Translator.GetString("AutoPreset.Removed")).Append(": ").Append(Names(removed));
        if (capped > 0) sb.Append('\n').AppendFormat(Translator.GetString("AutoPreset.Capped"), capped);
        return sb.ToString();
    }

    /// <summary>おまかせ・整えるの前の設定へ戻す</summary>
    public static string Undo()
    {
        if (!SettingsPages.CanEdit()) return Translator.GetString("PresetPage.OnlyHost");
        if (undo == null) return Translator.GetString("AutoPreset.NothingToUndo");
        int changed = PresetStore.ApplyValues(undo);
        undo = null;
        return string.Format(Translator.GetString("AutoPreset.Undone"), changed);
    }

    // ---- 毎試合入れ替え: 試合が終わってロビーへ戻った時 ----

    static bool pending;

    [HarmonyPatch(typeof(AmongUsClient), nameof(AmongUsClient.OnGameEnd))]
    [TownOfHostL.Core.Modes.PatchBundle(TownOfHostL.Core.Modes.PatchBundles.Core)]
    static class GameEndPatch
    {
        public static void Postfix()
        {
            if (AmongUsClient.Instance && AmongUsClient.Instance.AmHost && RerollEachGame && Options.CurrentGameMode == CustomGameMode.Standard) pending = true;
        }
    }

    [HarmonyPatch(typeof(GameStartManager), nameof(GameStartManager.Start))]
    [TownOfHostL.Core.Modes.PatchBundle(TownOfHostL.Core.Modes.PatchBundles.Core)]
    static class LobbyPatch
    {
        public static void Postfix()
        {
            if (!pending) return;
            pending = false;
            _ = new LateTask(() =>
            {
                try
                {
                    if (!RerollEachGame || !SettingsPages.CanEdit()) return;
                    var text = Generate(rolesOnly: true);
                    Utils.SendMessage(text, PlayerControl.LocalPlayer.PlayerId, Translator.GetString("AutoPreset.RerollTitle"));
                }
                catch (Exception e) { Logger.Exception(e, Tag); }
            }, 2.5f, "AutoPreset.Reroll");
        }
    }
}
