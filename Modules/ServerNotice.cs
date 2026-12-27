using System;
using System.IO;
using System.Net.Http;
using System.Text.Json;
using HarmonyLib;
using UnityEngine;
using static TownOfHostL.Translator;

namespace TownOfHostL.Modules;

public static class ServerNotice
{
    private const string Tag = "ServerNotice";
    private const float PollSeconds = 180f;

    static readonly HttpClient http = new() { Timeout = TimeSpan.FromSeconds(8) };
    static string SeenPath => Path.Combine(Environment.CurrentDirectory, "TOHL_DATA", "notice_seen.txt");

    static float nextPoll = 5f;
    static bool fetching;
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
