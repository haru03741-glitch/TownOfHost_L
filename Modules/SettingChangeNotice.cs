using System.Collections.Generic;
using System.Linq;
using System.Text;
using HarmonyLib;
using UnityEngine;
using TownOfHostL.Roles.Core;
using static TownOfHostL.Translator;

namespace TownOfHostL.Modules;

/// <summary>
/// ロビーでホストが設定を変えたら、変えた所を少し待ってからまとめてチャットで知らせる (設定「設定の変更をチャットで知らせる」で ON・OFF)。
/// TOHL の設定に加えて、本編の設定 (キルクール・タスクの数など) の変わりも知らせる。
/// </summary>
/// <remarks>TownOfHost-hamo (rar006/TownOfHost-hamo@f7b00a9e Modules/SettingChangeNotice.cs) を元にした。</remarks>
[HarmonyPatch(typeof(HudManager), nameof(HudManager.Update))]
[TownOfHostL.Core.Modes.PatchBundle(TownOfHostL.Core.Modes.PatchBundles.Host)]
public static class SettingChangeNotice
{
    public static OptionItem Enabled;

    const float QuietSeconds = 5f;
    const int MaxLines = 8;
    /// <summary>本編の設定を見比べる間 (秒)</summary>
    const float VanillaCheckSeconds = 1f;
    /// <summary>本編の設定の一覧は人数で「(制限: n)」が変わるので、人数を決めて作る (人の出入りを設定の変わりと見ない)</summary>
    const int FixedPlayerCount = 15;

    sealed class Change
    {
        public string Name;
        public string Before;
        public string After;
    }
    // 変えた順に並べたいので、名前の鍵と並びの両方を持つ
    static readonly Dictionary<string, Change> pending = new();
    static readonly List<string> order = new();
    static float lastChangeAt = -1f;
    static Dictionary<OptionItem, CustomRoles> roleOf;

    // 本編の設定の前回の値 (名前 → 値)。ロビーのホストでない間は捨てる
    static Dictionary<string, string> vanillaBefore;
    // 前回の値を読んだ時の本編のモード。モード (通常・かくれんぼ) を切り替えると本編の設定の器ごと替わるので、見比べ直す
    static AmongUs.GameOptions.GameModes vanillaMode;
    static float nextVanillaCheck;

    public static void SetupCustomOption()
    {
        Enabled = StringOptionItem.Create("SettingChangeNotice", new string[] { "ColoredOff", "ColoredOn" }, 0, TabGroup.ModMainSettings, false)
            .SetGameMode(CustomGameMode.All)
            .SetAnyMode();
    }

    static bool Active => Enabled != null && Enabled.GetBool() && GameStates.IsLobby
        && AmongUsClient.Instance != null && AmongUsClient.Instance.AmHost;

    public static bool Wants(OptionItem option)
        => option != Enabled && Active && option is not (PresetOptionItem or ObjectOptionitem or TextOptionItem);

    public static void OnChanged(OptionItem option, string before, string after)
    {
        try { Add("o:" + option.Index, DisplayName(option), before, after); }
        catch { }
    }

    static void Add(string key, string name, string before, string after)
    {
        if (!pending.TryGetValue(key, out var c))
        {
            pending[key] = c = new Change { Name = name, Before = before };
            order.Add(key);
        }
        c.After = after;
        lastChangeAt = Time.time;
    }

    // ---- 本編の設定 ----
    static Dictionary<string, string> ReadVanilla()
    {
        var map = new Dictionary<string, string>();
        var opts = GameOptionsManager.Instance?.CurrentGameOptions;
        if (opts == null) return map;
        var lines = opts.ToHudString(FixedPlayerCount).Replace("\r", "").Split('\n');
        foreach (var raw in lines)
        {
            var line = raw.RemoveHtmlTags().Trim();
            int colon = line.IndexOf(':');
            if (colon <= 0) continue;
            var name = line[..colon].Trim();
            var value = line[(colon + 1)..].Trim();
            if (name == "" || map.ContainsKey(name)) continue;
            map[name] = value;
        }
        return map;
    }

    static void CheckVanilla()
    {
        if (!Active) { vanillaBefore = null; return; }
        if (Time.time < nextVanillaCheck) return;
        nextVanillaCheck = Time.time + VanillaCheckSeconds;
        var now = ReadVanilla();
        var mode = GameOptionsManager.Instance.currentGameMode;
        if (mode != vanillaMode) vanillaBefore = null;
        vanillaMode = mode;
        if (vanillaBefore != null)
        {
            foreach (var (name, value) in now)
                if (vanillaBefore.TryGetValue(name, out var old) && old != value)
                    Add("v:" + name, name, old, value);
        }
        vanillaBefore = now;
    }

    public static void Postfix()
    {
        try { CheckVanilla(); }
        catch (System.Exception e) { Logger.Warn($"本編の設定の見比べに失敗: {e.Message}", nameof(SettingChangeNotice)); vanillaBefore = null; }

        if (pending.Count == 0 || lastChangeAt < 0f || Time.time - lastChangeAt < QuietSeconds) return;
        try
        {
            if (Active)
            {
                var changes = order.Select(k => pending[k]).Where(c => Clean(c.Before) != Clean(c.After)).ToList();
                if (changes.Count > 0)
                {
                    var sb = new StringBuilder();
                    foreach (var c in changes.Take(MaxLines))
                    {
                        if (sb.Length > 0) sb.Append('\n');
                        sb.Append("・").Append(c.Name).Append(": ")
                          .Append(Clean(c.Before)).Append(" → ").Append(Clean(c.After));
                    }
                    if (changes.Count > MaxLines) sb.Append('\n').Append(string.Format(GetString("SettingChangeNotice.More"), changes.Count - MaxLines));
                    Utils.SendMessage(sb.ToString(), byte.MaxValue,
                        Utils.ColorString(new Color32(127, 216, 255, 255), GetString("SettingChangeNotice.Title")));
                }
            }
        }
        catch (System.Exception e)
        {
            Logger.Warn($"設定の変わりのお知らせに失敗: {e.Message}", nameof(SettingChangeNotice));
        }
        pending.Clear();
        order.Clear();
        lastChangeAt = -1f;
    }

    static string Clean(string s) => (s ?? "").RemoveHtmlTags().Trim();

    static string DisplayName(OptionItem option)
    {
        var name = Clean(option.GetName(disableColor: true));
        roleOf ??= Options.CustomRoleSpawnChances.ToDictionary(kv => (OptionItem)kv.Value, kv => kv.Key);
        for (var o = option; o != null; o = o.Parent)
        {
            if (!roleOf.TryGetValue(o, out var role)) continue;
            if (o == option) return name;
            var roleName = Clean(Utils.GetRoleName(role));
            return string.IsNullOrEmpty(roleName) || name.Contains(roleName) ? name : string.Format(GetString("SettingChangeNotice.RoleOf"), roleName, name);
        }
        return name;
    }
}
