using System;
using System.Collections.Concurrent;
using System.Linq;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using HarmonyLib;
using TownOfHostL.SettingsUI;
using UnityEngine;
using static TownOfHostL.Translator;

namespace TownOfHostL.Modules;

/// <summary>
/// 部屋の設定を 6 桁の番号で渡す。「番号を作る」で設定のコードを鯖に預けて番号をもらい (7 日で消える・同じ設定なら同じ番号)、
/// 友達はその番号を入れて読み込む。鯖の側は tools/ReportRelay の /share
/// </summary>
public static class SettingShare
{
    private const string Tag = "SettingShare";
    private static readonly HttpClient http = new() { Timeout = TimeSpan.FromSeconds(12) };
    private static readonly ConcurrentQueue<Action> mainQueue = new();
    private static bool busy;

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
                GUIUtility.systemCopyBuffer = num;
                Logger.Info($"設定の番号を作りました: {num}", Tag);
                done(string.Format(GetString("SettingShare.Made"), Pretty(num)), num);
            });
        });
    }

    /// <summary>番号の設定を読み込む (ロビーのホストだけ)。前の設定は SettingRewind.Undo で戻せる</summary>
    public static void Load(string text, Action<string> done)
    {
        if (!SettingsPages.CanEdit()) { done(GetString("PresetPage.OnlyHost")); return; }
        if (NumberOf(text) is not { } num) { done(GetString("SettingShare.NeedNumber")); return; }
        if (!BugReport.SendsToDeveloper) { done(GetString("SettingShare.NoServer")); return; }
        if (busy) { done(GetString("SettingShare.Busy")); return; }
        busy = true;
        _ = Task.Run(async () =>
        {
            string code = null, error = "";
            try
            {
                using var res = await http.GetAsync(BugReport.RelayUrl + "/share?n=" + num).ConfigureAwait(false);
                using var doc = JsonDocument.Parse(await res.Content.ReadAsStringAsync().ConfigureAwait(false));
                if (res.IsSuccessStatusCode) code = doc.RootElement.GetProperty("code").GetString();
                else error = doc.RootElement.GetProperty("error").GetString();
            }
            catch (Exception e) { Logger.Warn($"番号の設定を取れません: {e.Message}", Tag); }
            mainQueue.Enqueue(() =>
            {
                busy = false;
                if (code == null) { done(ErrorText(error)); return; }
                // 取っている間に試合が始まった・部屋を出た
                if (!SettingsPages.CanEdit()) { done(GetString("PresetPage.OnlyHost")); return; }
                done(Apply(num, code));
            });
        });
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
        return string.Format(GetString("SettingShare.Loaded"), Pretty(num), changed);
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
        if (word.Length > 0) Load(word, HostNote.Post);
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
