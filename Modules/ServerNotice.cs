using System;
using System.IO;
using System.Net.Http;
using System.Text.Json;
using HarmonyLib;
using UnityEngine;
using static TownOfHostL.Translator;

namespace TownOfHostL.Modules;

/// <summary>
/// 運営からのお知らせ。運営が Discord の bot との DM で /notice send を打つと、報告の鯖 (GET /notice) に載り、
/// TOHL を入れている人 (ホストでなくても) が数分のうちに引いて、自分の画面に出す。
/// ・メニューの画面では小窓、部屋の中ではチャット欄 (自分にだけ見える) に出す
/// ・同じお知らせは 1 回だけ (見た印は TOHL_DATA/notice_seen.txt に覚えるので、起動し直しても二度は出ない)
/// ・期限の過ぎたお知らせは出さない
/// </summary>
public static class ServerNotice
{
    private const string Tag = "ServerNotice";
    private const float PollSeconds = 180f;

    static readonly HttpClient http = new() { Timeout = TimeSpan.FromSeconds(8) };
    static string SeenPath => Path.Combine(Environment.CurrentDirectory, "TOHL_DATA", "notice_seen.txt");

    static float nextPoll = 5f;
    static bool fetching;
    /// <summary>引いたが、まだ出していないお知らせ (別のスレッドから入れる)</summary>
    static volatile string pendingId, pendingText;
    static string seenId;

    static string SeenId
    {
        get
        {
            if (seenId != null) return seenId;
            try { seenId = File.Exists(SeenPath) ? File.ReadAllText(SeenPath).Trim() : ""; }
            catch { seenId = ""; }
            return seenId;
        }
        set
        {
            seenId = value;
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(SeenPath));
                File.WriteAllText(SeenPath, value);
            }
            catch (Exception e) { Logger.Warn($"お知らせの見た印を書けない: {e.Message}", Tag); }
        }
    }

    static async void Fetch()
    {
        if (fetching || !BugReport.SendsToDeveloper) return;
        fetching = true;
        Addons.Refresh();
        PackShop.Refresh();
        try
        {
            using var res = await http.GetAsync(BugReport.RelayUrl + "/notice").ConfigureAwait(false);
            if (!res.IsSuccessStatusCode) return;
            using var doc = JsonDocument.Parse(await res.Content.ReadAsStringAsync().ConfigureAwait(false));
            var root = doc.RootElement;
            string id = root.TryGetProperty("id", out var i) ? i.GetString() ?? "" : "";
            string text = root.TryGetProperty("text", out var t) ? t.GetString() ?? "" : "";
            string textEn = root.TryGetProperty("textEn", out var te) ? te.GetString() ?? "" : "";
            if (textEn.Trim().Length > 0 && !Translator.IsJapanese()) text = textEn;
            if (id.Length == 0 || text.Trim().Length == 0) return;
            pendingText = text.Replace("\\n", "\n").Trim();
            pendingId = id;
        }
        catch (Exception e) { Logger.Warn($"お知らせを引けない: {e.Message}", Tag); }
        finally { fetching = false; }
    }

    /// <summary>毎フレーム (メニューでも部屋の中でも) 呼ぶ</summary>
    static void Tick(bool inMenu)
    {
        Addons.Poll();
        PackShop.Poll();
        AddonStats.Poll();
        if (Time.realtimeSinceStartup >= nextPoll)
        {
            nextPoll = Time.realtimeSinceStartup + PollSeconds;
            Fetch();
        }
        var id = pendingId;
        if (id == null) return;
        if (id == SeenId) { pendingId = null; return; }
        var body = $"<b>{GetString("Notice.Header")}</b>\n{pendingText}";
        if (inMenu)
        {
            if (!ModUpdater.CanShowNotice || DataNotice.IsShowing) return;
            ModUpdater.ShowNotice(body);
        }
        else
        {
            // 部屋の中: 自分のチャット欄にだけ足す。欄が隠れている間 (試合中など) は出せるまで待つ
            // (HostNote に溜めると、出す前に部屋を出た時に捨てられ、見た印だけが残る)
            if (PlayerControl.LocalPlayer == null || !HudManager.InstanceExists || HudManager.Instance.Chat == null
                || !HudManager.Instance.Chat.gameObject.activeInHierarchy) return;
            HostNote.Post(body);
        }
        Logger.Info($"運営からのお知らせを出しました: {id}", Tag);
        SeenId = id;
        pendingId = null;
    }

    [TownOfHostL.Core.Modes.PatchBundle(TownOfHostL.Core.Modes.PatchBundles.Core)]
    [HarmonyPatch(typeof(MainMenuManager), nameof(MainMenuManager.LateUpdate))]
    static class MenuPatch
    {
        public static void Postfix()
        {
            try { Tick(inMenu: true); }
            catch (Exception e) { Logger.Exception(e, Tag); }
        }
    }

    [TownOfHostL.Core.Modes.PatchBundle(TownOfHostL.Core.Modes.PatchBundles.Core)]
    [HarmonyPatch(typeof(HudManager), nameof(HudManager.Update))]
    static class HudPatch
    {
        public static void Postfix()
        {
            try { Tick(inMenu: false); }
            catch (Exception e) { Logger.Exception(e, Tag); }
        }
    }
}
