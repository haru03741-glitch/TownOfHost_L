using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using AmongUs.GameOptions;

namespace TownOfHostL.SettingsUI;

/// <summary>
/// 本編の設定のうち、書いてある項目だけを変えるための行 (「set:KillCooldown=25;NumLongTasks=2」)。
/// 他の MOD のプリセットは本編の設定を項目ごとに持つので、丸ごと置き換える base64 とは別の形にする。
/// 前のバージョンの TOHL は、この形を読めない行として飛ばす。
/// </summary>
internal static class VanillaPatch
{
    private const string Prefix = "set:";

    // 項目ごとの範囲は、設定画面 (VanillaMenuOpt) で選べる範囲と同じ
    private static readonly Dictionary<string, (double min, double max, Action<IGameOptions, double> set)> Items = new()
    {
        ["KillCooldown"] = (0, 180, (o, v) => o.SetFloat(FloatOptionNames.KillCooldown, (float)v)),
        ["PlayerSpeedMod"] = (0.5, 3, (o, v) => o.SetFloat(FloatOptionNames.PlayerSpeedMod, (float)v)),
        ["ImpostorLightMod"] = (0.25, 5, (o, v) => o.SetFloat(FloatOptionNames.ImpostorLightMod, (float)v)),
        ["CrewLightMod"] = (0.25, 5, (o, v) => o.SetFloat(FloatOptionNames.CrewLightMod, (float)v)),
        ["NumImpostors"] = (1, 15, (o, v) => o.SetInt(Int32OptionNames.NumImpostors, (int)Math.Round(v))),
        ["EmergencyCooldown"] = (0, 60, (o, v) => o.SetInt(Int32OptionNames.EmergencyCooldown, (int)Math.Round(v))),
        ["DiscussionTime"] = (0, 120, (o, v) => o.SetInt(Int32OptionNames.DiscussionTime, (int)Math.Round(v))),
        ["VotingTime"] = (0, 300, (o, v) => o.SetInt(Int32OptionNames.VotingTime, (int)Math.Round(v))),
        ["KillDistance"] = (0, 2, (o, v) => o.SetInt(Int32OptionNames.KillDistance, (int)Math.Round(v))),
        ["NumCommonTasks"] = (0, 99, (o, v) => o.SetInt(Int32OptionNames.NumCommonTasks, (int)Math.Round(v))),
        ["NumLongTasks"] = (0, 99, (o, v) => o.SetInt(Int32OptionNames.NumLongTasks, (int)Math.Round(v))),
        ["NumShortTasks"] = (0, 99, (o, v) => o.SetInt(Int32OptionNames.NumShortTasks, (int)Math.Round(v))),
        ["NumEmergencyMeetings"] = (0, 9, (o, v) => o.SetInt(Int32OptionNames.NumEmergencyMeetings, (int)Math.Round(v))),
        ["AnonymousVotes"] = (0, 1, (o, v) => o.SetBool(BoolOptionNames.AnonymousVotes, v != 0)),
        // 3 番 (反転スケルド) は当てず、今のマップのままにする
        ["MapId"] = (0, 5, (o, v) => { if (v != 3) o.SetByte(ByteOptionNames.MapId, (byte)v); }),
    };

    /// <summary>行にする。項目が無ければ null</summary>
    public static string Write(IReadOnlyDictionary<string, double> values) =>
        values.Count == 0 ? null : Prefix + string.Join(";", values.Where(v => Items.ContainsKey(v.Key)).Select(v => string.Create(CultureInfo.InvariantCulture, $"{v.Key}={v.Value:0.####}")));

    /// <summary>行を読む。この形でなければ null。知らない項目と読めない値は飛ばす</summary>
    public static Dictionary<string, double> Read(string text)
    {
        if (string.IsNullOrEmpty(text) || !text.StartsWith(Prefix, StringComparison.Ordinal)) return null;
        var result = new Dictionary<string, double>();
        foreach (var part in text[Prefix.Length..].Split(';'))
        {
            int eq = part.IndexOf('=');
            if (eq > 0 && Items.TryGetValue(part[..eq], out var item) && double.TryParse(part[(eq + 1)..], NumberStyles.Float, CultureInfo.InvariantCulture, out double v) && !double.IsNaN(v))
                result[part[..eq]] = Math.Clamp(v, item.min, item.max);
        }
        return result;
    }

    /// <summary>項目を当てる。通常のゲームの設定でなければ何もせず false</summary>
    public static bool Apply(IGameOptions opts, Dictionary<string, double> values)
    {
        if (opts.GameMode is GameModes.HideNSeek or GameModes.SeekFools || values.Count == 0) return false;
        foreach (var (name, v) in values) Items[name].set(opts, v);
        return true;
    }
}
