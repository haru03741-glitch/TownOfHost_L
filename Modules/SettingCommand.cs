using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using UnityEngine;
using TownOfHostL.Core.Modes;
using static TownOfHostL.Translator;

namespace TownOfHostL.Modules;

/// <remarks>設定を名前で変えるコマンドは EndlessHostRoles (Patches/ChatCommandPatch.cs ChangeSettingCommand) と TownOfHost-hamo (rar006/TownOfHost-hamo@f7b00a9e Modules/ModeratorSettingCommand.cs) を元にした。</remarks>
public static class SettingCommand
{
    const int MaxCandidates = 8;
    static readonly Regex Tags = new("<[^>]*>", RegexOptions.Compiled);

    public static void Command(ChatCommandContext c) => Run(c.Player, c.Args.Skip(1).ToArray());

    public static void Run(PlayerControl by, string[] args)
    {
        void Reply(string text)
        {
            if (by == null || by.AmOwner) HostNote.Post(text);
            else Utils.SendMessageAutoSplit(text, true, sendTo: by.PlayerId);
        }

        var words = Words(args);
        if (words.Length < 2)
        {
            Reply(GetString("ChangeSetting.Usage"));
            return;
        }
        if (!GameStates.IsLobby)
        {
            Reply(GetString("ChangeSetting.LobbyOnly"));
            return;
        }
        var value = words[^1];
        var found = Search(by, words[..^1]);

        if (found.Vanilla is { } v)
        {
            if (!v.Set(SettingsSearch.Normalize(value)))
            {
                Reply(string.Format(GetString("ChangeSetting.BadValue"), v.Ja, v.Choices));
                return;
            }
            SyncVanilla();
            var whoV = by == null || by.AmOwner ? "" : $" ({by.GetPlainName()})";
            Utils.SendMessageAutoSplit(string.Format(GetString("ChangeSetting.Done"), v.Ja, v.Get()) + whoV, true);
            Logger.Info($"Vanilla {v.En} = {v.Get()}{whoV}", "ChangeSetting");
            return;
        }
        var hits = found.Hits;
        if (hits.Count == 0 && found.VanillaHits.Count > 1)
        {
            Reply(string.Format(GetString("ChangeSetting.Many"), found.VanillaHits.Count) + "\n" + string.Join("\n", found.VanillaHits.Select(x => $"・{x.Ja} = {x.Get()}")));
            return;
        }
        if (hits.Count == 0)
        {
            Reply(GetString("ChangeSetting.NotFound"));
            return;
        }
        if (hits.Count > 1)
        {
            var settable = hits.Where(o => TryParseValue(o, value, out _)).ToList();
            if (settable.Count == 1) hits = settable;
            else
            {
                var list = hits.Take(MaxCandidates).Select(o => $"・{Path(o)} = {Plain(o.GetString())}");
                Reply(string.Format(GetString("ChangeSetting.Many"), hits.Count) + "\n" + string.Join("\n", list)
                    + (hits.Count > MaxCandidates ? "\n…" : ""));
                return;
            }
        }

        var option = hits[0];
        if (!TryParseValue(option, value, out var index))
        {
            Reply(string.Format(GetString("ChangeSetting.BadValue"), Path(option), Choices(option)));
            return;
        }
        option.SetValue(index);
        var who = by == null || by.AmOwner ? "" : $" ({by.GetPlainName()})";
        Utils.SendMessageAutoSplit(string.Format(GetString("ChangeSetting.Done"), Path(option), Plain(option.GetString())) + who, true);
        Logger.Info($"{option.Key} = {option.GetString()}{who}{(found.Fuzzy ? " (表記ゆれで一致)" : "")}", "ChangeSetting");
    }

    public static bool LooksLikeChange(PlayerControl by, string[] args)
    {
        var words = Words(args);
        if (words.Length < 2) return false;
        var found = Search(by, words[..^1]);
        if (found.Vanilla != null) return true;
        return found.Hits.Any(o => TryParseValue(o, words[^1], out _));
    }

    internal static string[] Words(string[] args)
        => args.SelectMany(a => a.Split(new[] { ' ', '　', '\t' }, StringSplitOptions.RemoveEmptyEntries)).ToArray();

    sealed class Found
    {
        public List<OptionItem> Hits = new();
        public List<VanillaSetting> VanillaHits = new();
        public VanillaSetting Vanilla;
        public bool Fuzzy;
        public bool Empty => Hits.Count == 0 && VanillaHits.Count == 0;
    }

    static readonly HashSet<string> LeadWords = new(StringComparer.OrdinalIgnoreCase) { "r", "role", "役職", "s", "set", "setting", "設定" };

    static Found Search(PlayerControl by, string[] nameWords)
    {
        var found = SearchOnce(by, nameWords);
        if (found.Empty && nameWords.Length > 1 && LeadWords.Contains(nameWords[0])) found = SearchOnce(by, nameWords[1..]);
        if (found.Empty || found.Fuzzy)
        {
            var same = nameWords.Select(PlainWords.SameWords).ToArray();
            if (!same.SequenceEqual(nameWords) && SearchOnce(by, same) is { Empty: false, Fuzzy: false } f) found = f;
        }
        return found;
    }

    static Found SearchOnce(PlayerControl by, string[] nameWords)
    {
        var found = new Found();
        var tokens = SettingsSearch.Tokens(string.Join(" ", nameWords));
        if (tokens.Length == 0) return found;
        var joined = SettingsSearch.Normalize(string.Concat(nameWords));
        var exact = new List<OptionItem>();
        var all = new List<(OptionItem opt, string path)>();
        foreach (var opt in OptionItem.AllOptions)
        {
            if (!Settable(opt)) continue;
            if (by != null && !by.AmOwner && HostOnly(opt.Key)) continue;
            var path = Path(opt);
            all.Add((opt, path));
            if (!SettingsSearch.AllIn(tokens, SettingsSearch.Haystack(path + "\n" + PlainWords.OldNames(path)))) continue;
            found.Hits.Add(opt);
            if (SettingsSearch.Normalize(PlainName(opt)) == joined || SettingsSearch.Normalize(path.Replace(" > ", "")) == joined
                || SettingsSearch.Normalize(PlainWords.OldNames(PlainName(opt))) == joined || SettingsSearch.Normalize(PlainWords.OldNames(path).Replace(" > ", "")) == joined) exact.Add(opt);
        }
        if (exact.Count == 1) found.Hits = exact;

        found.VanillaHits = Vanilla.Where(v => SettingsSearch.AllIn(tokens, SettingsSearch.Haystack(v.Ja + " " + v.En))).ToList();
        var vanillaExact = found.VanillaHits.Where(v => SettingsSearch.Normalize(v.Ja) == joined || SettingsSearch.Normalize(v.En.Replace(" ", "")) == joined).ToList();
        if (vanillaExact.Count == 1 && exact.Count == 0 || found.Hits.Count == 0 && found.VanillaHits.Count == 1)
            found.Vanilla = vanillaExact.Count == 1 ? vanillaExact[0] : found.VanillaHits[0];
        if (!found.Empty) return found;

        var loose = tokens.Select(Loose).ToArray();
        foreach (var (opt, path) in all)
            if (SettingsSearch.AllIn(loose, Loose(SettingsSearch.Haystack(path + "\n" + PlainWords.OldNames(path))))) found.Hits.Add(opt);
        if (found.Hits.Count > 0) { found.Fuzzy = true; return found; }

        var query = Bigrams(Loose(joined));
        if (query.Count < 2) return found;
        OptionItem best = null;
        double bestScore = 0, second = 0;
        foreach (var (opt, path) in all)
        {
            var s = Math.Max(Dice(query, Bigrams(Loose(SettingsSearch.Normalize(path.Replace(" > ", ""))))),
                             Dice(query, Bigrams(Loose(SettingsSearch.Normalize(PlainName(opt))))));
            if (s > bestScore) { second = bestScore; bestScore = s; best = opt; }
            else if (s > second) second = s;
        }
        if (best != null && bestScore >= 0.6 && bestScore - second >= 0.1)
        {
            found.Hits.Add(best);
            found.Fuzzy = true;
        }
        return found;
    }

    static readonly (string from, string to)[] Spellings =
    {
        ("時", "とき"), ("事", "こと"), ("出来", "でき"), ("無し", "なし"), ("無い", "ない"), ("無く", "なく"), ("全て", "すべて"),
        ("又は", "または"), ("及び", "および"), ("後", "あと"), ("達", "たち"), ("毎", "ごと"), ("迄", "まで"),
        ("ー", ""), ("-", ""), ("~", ""), ("〜", ""), ("、", ""), ("。", ""), ("(", ""), (")", ""), ("（", ""), ("）", ""),
    };
    static string Loose(string s)
    {
        foreach (var (from, to) in Spellings) s = s.Replace(from, to);
        return s;
    }

    static HashSet<string> Bigrams(string s)
    {
        var set = new HashSet<string>();
        for (int i = 0; i + 1 < s.Length; i++)
            if (s[i] != '\n' && s[i + 1] != '\n') set.Add(s.Substring(i, 2));
        return set;
    }
    static double Dice(HashSet<string> a, HashSet<string> b)
    {
        if (a.Count == 0 || b.Count == 0) return 0;
        int both = 0;
        foreach (var x in a) if (b.Contains(x)) both++;
        return 2.0 * both / (a.Count + b.Count);
    }

    sealed class VanillaSetting
    {
        public string Ja, En, Choices;
        public Func<string> Get;
        public Func<string, bool> Set;
    }

    static float? Num(string raw)
    {
        var t = raw.TrimEnd('%').TrimEnd('s', '秒', '人', 'x', '倍', '回', '個');
        return float.TryParse(t, NumberStyles.Float, CultureInfo.InvariantCulture, out var f) && float.IsFinite(f) ? f : null;
    }
    internal static bool? OnOff(string raw) => raw switch
    {
        "on" or "1" or "true" or "おん" or "有効" or "あり" or "オン" => true,
        "off" or "0" or "false" or "おふ" or "無効" or "なし" or "オフ" => false,
        _ => null,
    };

    static VanillaSetting FloatSetting(string ja, string en, float min, float max, float step, Func<float> get, Action<float> set, string unit = "")
        => new()
        {
            Ja = ja, En = en, Choices = $"{min}〜{max}{unit}",
            Get = () => $"{get():0.##}{unit}",
            Set = raw =>
            {
                if (Num(raw) is not float v || v < min || v > max) return false;
                set(Mathf.Round(v / step) * step);
                return true;
            },
        };
    static VanillaSetting IntSetting(string ja, string en, int min, int max, Func<int> get, Action<int> set, string unit = "")
        => FloatSetting(ja, en, min, max, 1f, () => get(), v => set(Mathf.RoundToInt(v)), unit);
    static VanillaSetting BoolSetting(string ja, string en, Func<bool> get, Action<bool> set)
        => new()
        {
            Ja = ja, En = en, Choices = "on / off",
            Get = () => get() ? "ON" : "OFF",
            Set = raw => { if (OnOff(raw) is not bool b) return false; set(b); return true; },
        };

    static VanillaSetting[] Vanilla => TownOfHostL.Core.Modes.PatchBundleSet.StandardLive ? NormalSettings : HnsSettings;

    static AmongUs.GameOptions.HideNSeekGameOptionsV12 Hns => GameOptionsManager.Instance.currentHideNSeekGameOptions;
    static readonly VanillaSetting[] HnsSettings =
    {
        IntSetting("通常タスク", "Common Tasks", 0, 4, () => Hns.NumCommonTasks, v => Hns.NumCommonTasks = v),
        IntSetting("ロングタスク", "Long Tasks", 0, 15, () => Hns.NumLongTasks, v => Hns.NumLongTasks = v),
        IntSetting("ショートタスク", "Short Tasks", 0, 23, () => Hns.NumShortTasks, v => Hns.NumShortTasks = v),
        FloatSetting("プレイヤー速度", "Player Speed", 0.5f, 3f, 0.25f, () => Hns.PlayerSpeedMod, v => Hns.PlayerSpeedMod = v, "x"),
        FloatSetting("クルービジョン", "Crewmate Vision", 0.25f, 5f, 0.25f, () => Hns.CrewLightMod, v => Hns.CrewLightMod = v, "x"),
        FloatSetting("インポスタービジョン", "Impostor Vision", 0.25f, 5f, 0.25f, () => Hns.ImpostorLightMod, v => Hns.ImpostorLightMod = v, "x"),
    };

    static readonly VanillaSetting[] NormalSettings =
    {
        FloatSetting("キルのクールダウン時間", "Kill Cooldown", 2.5f, 60f, 2.5f, () => Main.NormalOptions.KillCooldown, v => Main.NormalOptions.KillCooldown = v, "秒"),
        IntSetting("インポスター数", "Impostors", 1, 5, () => Main.NormalOptions.NumImpostors, v => Main.NormalOptions.NumImpostors = v, "人"),
        IntSetting("通常タスク", "Common Tasks", 0, 4, () => Main.NormalOptions.NumCommonTasks, v => Main.NormalOptions.NumCommonTasks = v),
        IntSetting("ロングタスク", "Long Tasks", 0, 15, () => Main.NormalOptions.NumLongTasks, v => Main.NormalOptions.NumLongTasks = v),
        IntSetting("ショートタスク", "Short Tasks", 0, 23, () => Main.NormalOptions.NumShortTasks, v => Main.NormalOptions.NumShortTasks = v),
        IntSetting("緊急会議", "Emergency Meetings", 0, 9, () => Main.NormalOptions.NumEmergencyMeetings, v => Main.NormalOptions.NumEmergencyMeetings = v, "回"),
        IntSetting("緊急ボタンクールダウン", "Emergency Cooldown", 0, 60, () => Main.NormalOptions.EmergencyCooldown, v => Main.NormalOptions.EmergencyCooldown = v, "秒"),
        IntSetting("議論タイム", "Discussion Time", 0, 120, () => Main.NormalOptions.DiscussionTime, v => Main.NormalOptions.DiscussionTime = v, "秒"),
        IntSetting("投票時間", "Voting Time", 0, 300, () => Main.NormalOptions.VotingTime, v => Main.NormalOptions.VotingTime = v, "秒"),
        FloatSetting("プレイヤー速度", "Player Speed", 0.5f, 3f, 0.25f, () => Main.NormalOptions.PlayerSpeedMod, v => Main.NormalOptions.PlayerSpeedMod = v, "x"),
        FloatSetting("クルービジョン", "Crewmate Vision", 0.25f, 5f, 0.25f, () => Main.NormalOptions.CrewLightMod, v => Main.NormalOptions.CrewLightMod = v, "x"),
        FloatSetting("インポスタービジョン", "Impostor Vision", 0.25f, 5f, 0.25f, () => Main.NormalOptions.ImpostorLightMod, v => Main.NormalOptions.ImpostorLightMod = v, "x"),
        IntSetting("キル可能距離", "Kill Distance", 0, 2, () => Main.NormalOptions.KillDistance, v => Main.NormalOptions.KillDistance = v),
        BoolSetting("追放数を確認", "Confirm Ejects", () => Main.NormalOptions.ConfirmImpostor, v => Main.NormalOptions.ConfirmImpostor = v),
        BoolSetting("匿名投票", "Anonymous Votes", () => Main.NormalOptions.AnonymousVotes, v => Main.NormalOptions.AnonymousVotes = v),
        BoolSetting("視認タスク", "Visual Tasks", () => Main.NormalOptions.VisualTasks, v => Main.NormalOptions.VisualTasks = v),
    };

    static void SyncVanilla()
    {
        if (PlayerControl.LocalPlayer == null || GameOptionsManager.Instance == null || Main.NormalOptions == null) return;
        if (!TownOfHostL.Core.Modes.PatchBundleSet.StandardLive)
        {
            if (GameManager.Instance) GameManager.Instance.LogicOptions?.SyncOptions();
            return;
        }
        var opt = Main.NormalOptions.Cast<AmongUs.GameOptions.IGameOptions>();
        PlayerControl.LocalPlayer.RpcSyncSettings(GameOptionsManager.Instance.gameOptionsFactory.ToBytes(opt, AprilFoolsMode.IsAprilFoolsModeToggledOn));
    }

    internal static bool KeptOnLoad(string key) => HostOnly(key) || PresetAutoVote.Kept(key);

    internal static bool HostOnly(string key) =>
        key.StartsWith("RestrictGuestCommands", StringComparison.Ordinal) || key.StartsWith("RestrictCommand.", StringComparison.Ordinal)
        || key.StartsWith("RestrictModeratorCommands", StringComparison.Ordinal) || key.StartsWith("RestrictModCommand.", StringComparison.Ordinal)
        || key.StartsWith("MiniModeratorCommands", StringComparison.Ordinal) || key.StartsWith("MiniModCommand.", StringComparison.Ordinal);

    static bool Settable(OptionItem opt)
        => opt is not TextOptionItem and not PresetOptionItem && !opt.IsFixValue && opt.IsShown()
           && (opt.Parent == null || opt.Parent.IsShown());

    internal static string Plain(string s) => Tags.Replace(s ?? "", "").Trim();
    internal static string PlainName(OptionItem opt) => Plain(opt.GetName(disableColor: true));

    internal static string Path(OptionItem opt)
    {
        var names = new List<string>();
        for (var o = opt; o != null; o = o.Parent) names.Add(PlainName(o));
        names.Reverse();
        return string.Join(" > ", names);
    }

    internal static bool TryParseValue(OptionItem opt, string text, out int index)
    {
        index = 0;
        var raw = SettingsSearch.Normalize(text).TrimEnd('%');
        var t = raw.TrimEnd('s', '秒', '人', 'x', '倍');
        if (raw is "∞" or "inf" or "infinity" or "むげん" or "無限")
        {
            if (opt is FloatOptionItem { Rule: SecondsValueRule sr }) { index = sr.InfiniteIndex; return true; }
            if (opt is IntegerOptionItem { Rule: CountValueRule cr }) { index = cr.InfiniteIndex; return true; }
        }
        switch (opt)
        {
            case FloatOptionItem { Rule: SecondsValueRule } when float.TryParse(t, NumberStyles.Float, CultureInfo.InvariantCulture, out var sv):
                if (sv < 0f) return false;
                index = ((FloatOptionItem)opt).Rule.GetNearestIndex(sv);
                return true;
            case FloatOptionItem f when float.TryParse(t, NumberStyles.Float, CultureInfo.InvariantCulture, out var fv):
                if (fv < f.Rule.MinValue || fv > f.Rule.MaxValue) return false;
                index = f.Rule.GetNearestIndex(fv);
                return true;
            case IntegerOptionItem { Rule: CountValueRule } when int.TryParse(t, out var cv):
                if (cv < 0) return false;
                index = ((IntegerOptionItem)opt).Rule.GetNearestIndex(cv);
                return true;
            case IntegerOptionItem i when int.TryParse(t, out var iv):
                if (iv < i.Rule.MinValue || iv > i.Rule.MaxValue) return false;
                index = i.Rule.GetNearestIndex(iv);
                return true;
            case StringOptionItem s:
                for (var k = 0; k < s.Selections.Length; k++)
                {
                    var sel = SettingsSearch.Normalize(Plain(GetString(s.Selections[k]))).TrimEnd('%');
                    if (sel == raw) { index = k; return true; }
                }
                if (s.Selections.Length == 2 && s.Selections[0] == "ColoredOff")
                {
                    if (raw is "on" or "1" or "true" or "おん" or "有効" or "あり") { index = 1; return true; }
                    if (raw is "off" or "0" or "false" or "おふ" or "無効" or "なし") { index = 0; return true; }
                }
                return false;
            case BooleanOptionItem:
                if (raw is "on" or "1" or "true" or "おん" or "有効") { index = 1; return true; }
                if (raw is "off" or "0" or "false" or "おふ" or "無効") { index = 0; return true; }
                return false;
        }
        return false;
    }

    internal static string Choices(OptionItem opt) => opt switch
    {
        FloatOptionItem { Rule: SecondsValueRule s } => $"0〜{SecondsValueRule.Top} ({s.Step} 刻み) / ∞",
        IntegerOptionItem { Rule: CountValueRule } => $"0〜{CountValueRule.Top} / ∞",
        FloatOptionItem f => $"{f.Rule.MinValue}〜{f.Rule.MaxValue}",
        IntegerOptionItem i => $"{i.Rule.MinValue}〜{i.Rule.MaxValue}",
        StringOptionItem s => string.Join(" / ", s.Selections.Take(12).Select(x => Plain(GetString(x)))),
        BooleanOptionItem => "on / off",
        _ => "",
    };
}
