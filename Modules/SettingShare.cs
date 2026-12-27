using System;
using System.Collections.Concurrent;
using System.Linq;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using HarmonyLib;
using TownOfHostL.SettingsUI;
using UnityEngine;
using static TownOfHostL.Translator;

namespace TownOfHostL.Modules;

/// <summary>
/// 部屋の設定を短くして渡す。
/// ・コードをコピー: 長いコードを鯖に預けて、短いコード (TOHL-XXXX-XXXX) をもらう。最後に使ってから 1 年残る。鯖につながらなければ長いコードのまま
/// ・番号: 「番号を作る」で設定のコードを鯖に預けて番号をもらい (7 日で消える・同じ設定なら同じ番号)、
/// 友達はその番号を入れて読み込む。鯖の側は tools/ReportRelay の /share
/// </summary>
public static class SettingShare
{
    private const string Tag = "SettingShare";
    private static readonly HttpClient http = new() { Timeout = TimeSpan.FromSeconds(12) };
    private static readonly ConcurrentQueue<Action> mainQueue = new();
    private static bool busy;
#if DEBUG
    /// <summary>試験用: 本物のクリップボードの代わりに使う (DevBridge の clip)</summary>
    internal static string DebugClipboard;
    internal static string Clipboard { get => DebugClipboard ?? GUIUtility.systemCopyBuffer; set { if (DebugClipboard != null) DebugClipboard = value; else GUIUtility.systemCopyBuffer = value; } }
#else
    internal static string Clipboard { get => GUIUtility.systemCopyBuffer; set => GUIUtility.systemCopyBuffer = value; }
#endif

    /// <summary>打たれた文字が番号なら 6 桁の数字にする (全角・空白・- は直す)。番号でなければ null</summary>
    public static string NumberOf(string s)
    {
        if (string.IsNullOrWhiteSpace(s) || s.Length > 20) return null;
        var sb = new StringBuilder();
        foreach (var ch in s.Trim())
        {
            if (ch is >= '0' and <= '9') sb.Append(ch);
            else if (ch is >= '０' and <= '９') sb.Append((char)(ch - '０' + '0'));
            else if (ch is not (' ' or '　' or '-' or 'ー' or '－')) return null;
        }
        return sb.Length == 6 ? sb.ToString() : null;
    }

    // Discord などの文の中に混ざっていても見つける
    private static readonly Regex ShortCode = new(@"TOHL-([2-9A-HJ-NP-Z]{4})-?([2-9A-HJ-NP-Z]{4})(?![A-Z0-9])", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    private static readonly Regex LongCode = new(@"TOHL[12]\.[\w\-]{8,}", RegexOptions.CultureInvariant);

    // 鯖に聞く時の形 (c=短いコード・n=番号)。どちらでもなければ null
    private static string QueryOf(string s)
    {
        if (string.IsNullOrEmpty(s) || s.Length > 4000) return null;
        if (!LongCode.IsMatch(s) && ShortCode.Match(s) is { Success: true } m) return "c=" + (m.Groups[1].Value + m.Groups[2].Value).ToUpperInvariant();
        return NumberOf(s) is { } num ? "n=" + num : null;
    }

    private static readonly System.Collections.Generic.Dictionary<string, string> made = new();

    /// <summary>コードをコピーする。まず長いコードを入れておき、鯖から短いコードが来たら入れ替える。今出す文を返す</summary>
    /// <param name="preset">保存してあるプリセットのコードなら、その名前</param>
    public static string Copy(string code, string preset, Action<string> later)
    {
        Clipboard = code;
        string Long() => (preset == null ? string.Format(GetString("SettingCode.Copied"), code.Length) : string.Format(GetString("SettingCode.CopiedPreset"), preset, code.Length)) + (code.Length > 1900 ? " " + GetString("SettingShare.TooLong") : "");
        string Short(string s)
        {
            // 待っている間に、ほかの物をコピーしていたら触らない
            if (Clipboard == code) Clipboard = s;
            return string.Format(GetString(s.Length > 7 ? "SettingShare.Copied" : "SettingShare.CopiedNumber"), s);
        }
        if (made.TryGetValue(code, out var had)) return Short(had);
        if (!BugReport.SendsToDeveloper || busy) return Long();
        busy = true;
        var body = JsonSerializer.Serialize(new { code, keep = true });
        _ = Task.Run(async () =>
        {
            string got = null;
            try
            {
                using var content = new StringContent(body, Encoding.UTF8, "application/json");
                using var res = await http.PostAsync(BugReport.RelayUrl + "/share", content).ConfigureAwait(false);
                using var doc = JsonDocument.Parse(await res.Content.ReadAsStringAsync().ConfigureAwait(false));
                // 前の版の鯖は、短いコードの代わりに 7 日で消える番号を返す
                if (res.IsSuccessStatusCode)
                    got = doc.RootElement.TryGetProperty("id", out var id) && ShortCode.IsMatch("TOHL-" + id.GetString()) ? $"TOHL-{id.GetString()[..4]}-{id.GetString()[4..]}" : NumberOf(doc.RootElement.GetProperty("num").GetString());
            }
            catch (Exception e) { Logger.Warn($"短いコードを作れません: {e.Message}", Tag); }
            mainQueue.Enqueue(() =>
            {
                busy = false;
                if (got == null) { later(GetString("SettingShare.LongInstead") + " " + Long()); return; }
                if (got.Length > 7) made[code] = got;
                later(Short(got));
            });
        });
        return GetString("SettingShare.Shortening");
    }

    /// <summary>コピーしてある文から設定のコードを取り出して then に渡す。短いコードと番号は鯖に聞くので、その時の文は later へ来る</summary>
    public static string Resolve(string copied, Func<string, string> then, Action<string> later)
    {
        copied = copied?.Trim() ?? "";
        if (QueryOf(copied) is not { } query) return then(copied.Length < 100000 && LongCode.Match(copied) is { Success: true } m ? m.Value : copied);
        return Fetch(query, code => later(then(code)), later) ?? GetString("SettingShare.Loading");
    }

    // 鯖からコードを取る。始められなければその訳を返す
    private static string Fetch(string query, Action<string> got, Action<string> fail)
    {
        if (!BugReport.SendsToDeveloper) return GetString("SettingShare.NoServer");
        if (busy) return GetString("SettingShare.Busy");
        busy = true;
        _ = Task.Run(async () =>
        {
            string code = null, error = "";
            try
            {
                using var res = await http.GetAsync(BugReport.RelayUrl + "/share?" + query).ConfigureAwait(false);
                using var doc = JsonDocument.Parse(await res.Content.ReadAsStringAsync().ConfigureAwait(false));
                if (res.IsSuccessStatusCode) code = doc.RootElement.GetProperty("code").GetString();
                else error = doc.RootElement.GetProperty("error").GetString();
            }
            catch (Exception e) { Logger.Warn($"設定を取れません: {e.Message}", Tag); }
            mainQueue.Enqueue(() =>
            {
                busy = false;
                if (code == null) fail(ErrorText(error));
                else got(code);
            });
        });
        return null;
    }

    private static string Pretty(string num) => num[..3] + " " + num[3..];

    /// <summary>今の設定の番号を作る。done には知らせの文と番号 (作れなければ null)</summary>
    public static void Make(Action<string, string> done)
    {
        if (!BugReport.SendsToDeveloper) { done(GetString("SettingShare.NoServer"), null); return; }
        if (busy) { done(GetString("SettingShare.Busy"), null); return; }
        string body;
        try { body = JsonSerializer.Serialize(new { code = PresetStore.MakeCode() }); }
        catch (Exception e) { done(string.Format(GetString("SettingCode.CouldntMake"), e.Message), null); return; }
        busy = true;
        _ = Task.Run(async () =>
        {
            string num = null, error = "";
            try
            {
                using var content = new StringContent(body, Encoding.UTF8, "application/json");
                using var res = await http.PostAsync(BugReport.RelayUrl + "/share", content).ConfigureAwait(false);
                using var doc = JsonDocument.Parse(await res.Content.ReadAsStringAsync().ConfigureAwait(false));
                if (res.IsSuccessStatusCode) num = NumberOf(doc.RootElement.GetProperty("num").GetString());
                else error = doc.RootElement.GetProperty("error").GetString();
            }
            catch (Exception e) { Logger.Warn($"番号を作れません: {e.Message}", Tag); }
            mainQueue.Enqueue(() =>
            {
                busy = false;
                if (num == null) { done(ErrorText(error), null); return; }
                Clipboard = num;
                Logger.Info($"設定の番号を作りました: {num}", Tag);
                done(string.Format(GetString("SettingShare.Made"), Pretty(num)), num);
            });
        });
    }

    /// <summary>番号か短いコードの設定を読み込む (ロビーのホストだけ)。前の設定は SettingRewind.Undo で戻せる</summary>
    /// <param name="popup">足りないパックを入れるかを、小窓で聞く (そうでなければチャットで答えてもらう)</param>
    public static void Load(string text, Action<string> done, bool popup)
    {
        if (!SettingsPages.HostCanEdit()) { done(GetString("PresetPage.OnlyHost")); return; }
        if (QueryOf(text) is not { } query) { done(GetString("SettingShare.NeedNumber")); return; }
        var name = query[0] == 'n' ? Pretty(query[2..]) : $"TOHL-{query[2..6]}-{query[6..]}";
        if (Fetch(query, code => done(PackNeeds.Run(PresetStore.TextOfCode(code), () => Apply(name, code), done, popup)), done) is { } error) done(error);
    }

    private static string Apply(string num, string code)
    {
        var text = PresetStore.TextOfCode(code);
        if (text == null || !PresetStore.IsPresetText(text)) return GetString("SettingCode.NotACode");
        PresetBackup.Auto("share");
        SettingRewind.KeepBefore();
        int changed = PresetStore.ApplyText(text);
        SettingsPages.RefreshAllSafe();
        Logger.Info($"番号 {num} の設定を読み込みました ({changed} 項目)", Tag);
        return string.Format(GetString("SettingShare.Loaded"), num, changed);
    }

    private static string ErrorText(string error) => GetString(error switch
    {
        "not_found" => "SettingShare.NotFound",
        "too_fast" or "too_many" => "SettingShare.TooFast",
        "maintenance" => "SettingShare.Maintenance",
        _ => "SettingShare.ServerError",
    });

    /// <summary>/share: 今の設定の番号を作る。/share 123456: その番号の設定を読み込む。/share undo: 読み込む前に戻す</summary>
    public static void Command(ChatCommandContext c)
    {
        var word = string.Concat(c.Args.Skip(1));
        if (word.ToLowerInvariant() is "undo" or "u") { HostNote.Post(SettingRewind.Undo()); return; }
        if (PackNeeds.Waiting && word.ToLowerInvariant() is "add" or "skip") { HostNote.Post(word.ToLowerInvariant() == "add" ? PackNeeds.Accept() : PackNeeds.Skip()); return; }
        if (word.Length > 0) Load(word, HostNote.Post, false);
        else Make((msg, _) => HostNote.Post(msg));
    }

    // 通信の続きはワーカーのスレッドなので、ゲームの物に触る所はここで動かす
    [HarmonyPatch(typeof(HudManager), nameof(HudManager.Update))]
    [TownOfHostL.Core.Modes.PatchBundle(TownOfHostL.Core.Modes.PatchBundles.Core)]
    static class UpdatePatch
    {
        public static void Postfix()
        {
            while (mainQueue.TryDequeue(out var a))
            {
                try { a(); } catch (Exception e) { Logger.Exception(e, Tag); }
            }
        }
    }
}
