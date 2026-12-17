using System;
using System.Collections.Generic;
using BepInEx.Configuration;
using HarmonyLib;
using TMPro;
using UnityEngine;
using static TownOfHostL.Translator;

namespace TownOfHostL.Modules;

/// <summary>
/// TOHL の開発者へ自動で送られる物 (客の報告に付く自分のログ) を、起動してメニューに着いた時に 1 つずつ知らせる。
/// 既定で ON。小窓の「送らない」で、その場で OFF にできる。後からは TOH_L の設定で切り替えられる。役職の勝ち負けとリプレイはいつも送る (Modules/RoleStatsUpload) ので、ボタンでは止めず、ログの知らせの文に書き添えて知らせる。
/// 知らせる前は送らない (BugReport.SendsHostLog が見ている)
/// </summary>
public static class DataNotice
{
    private const string Tag = "DataNotice";

    private sealed class Item
    {
        public ConfigEntry<bool> Shown;
        public ConfigEntry<bool> Enabled;
        public string TextKey;
    }

    private static readonly List<Item> Items = new();
    private static GenericPopup popup;
    private static Item showing;
    /// <summary>送るかの確認の小窓が出ているか (運営からのお知らせを重ねない)</summary>
    public static bool IsShowing => popup != null && popup.gameObject.activeSelf;

    private static void Build()
    {
        if (Items.Count > 0) return;
        Items.Add(new() { Shown = Main.HostLogNoticeShown, Enabled = Main.GuestReportHostLog, TextKey = "Report.HostLogNotice" });
    }

    private static Item Next()
    {
        foreach (var item in Items) if (!item.Shown.Value) return item;
        return null;
    }

    private static Transform offButton, keepButton;

    private static void Show(Item item)
    {
        if (popup == null)
        {
            popup = UnityEngine.Object.Instantiate(Twitch.TwitchManager.Instance.TwitchPopup);
            popup.name = "TOHL_DataNotice";
            // 本編の小窓 (3×2) は長い文に足りないので、枠を広げて字を折り返す
            var background = popup.transform.FindChild("Background")?.GetComponent<SpriteRenderer>();
            if (background != null) background.size = new Vector2(5.4f, 4.4f);
            var tmp = popup.TextAreaTMP;
            tmp.enableWordWrapping = true;
            tmp.enableAutoSizing = false;
            tmp.fontSize = 1.5f;
            tmp.GetComponent<RectTransform>().sizeDelta = new(4.9f, 3.2f);
            tmp.transform.localPosition = new Vector3(0f, 0.45f, tmp.transform.localPosition.z);
            // 本編の小窓の「ゲームを終了」のボタンを、「送る」と「送らない」の 2 つにして使う
            offButton = popup.transform.FindChild("ExitGame");
            if (offButton != null)
            {
                keepButton = UnityEngine.Object.Instantiate(offButton.gameObject, offButton.parent).transform;
                keepButton.name = "Keep";
                var z = offButton.localPosition.z;
                keepButton.localPosition = new Vector3(-1.0f, -1.75f, z);
                offButton.localPosition = new Vector3(1.0f, -1.75f, z);
            }
        }
        popup.Show($"{GetString(item.TextKey)}\n\n{GetString("DataNotice.Hint")}");
        SetButton(offButton, GetString("DataNotice.Off"), () =>
        {
            item.Enabled.Value = false;
            Logger.Info($"{item.TextKey}: 送らないにしました", Tag);
        });
        SetButton(keepButton, GetString("DataNotice.Keep"), () => item.Enabled.Value = true);
        // 押す前に落ちても、次の起動でもう一度知らせられるよう、印は小窓が閉じた時に付ける
        showing = item;
    }

    private static void SetButton(Transform button, string text, Action onClick)
    {
        if (button == null) return;
        button.gameObject.SetActive(true);
        var translator = button.GetComponentInChildren<TextTranslatorTMP>();
        if (translator != null) translator.enabled = false;
        var label = button.GetComponentInChildren<TextMeshPro>();
        if (label != null) label.text = text;
        var passive = button.GetComponent<PassiveButton>();
        passive.OnClick = new();
        passive.OnClick.AddListener((Action)(() =>
        {
            onClick();
            popup.Close();
        }));
    }

    [TownOfHostL.Core.Modes.PatchBundle(TownOfHostL.Core.Modes.PatchBundles.Core)]
    [HarmonyPatch(typeof(MainMenuManager), nameof(MainMenuManager.LateUpdate))]
    static class MenuPatch
    {
        public static void Postfix()
        {
            try
            {
                if (!BugReport.SendsToDeveloper) return;
                Build();
                if (showing != null)
                {
                    if (popup != null && popup.gameObject.activeSelf) return;
                    showing.Shown.Value = true;
                    showing = null;
                }
                var next = Next();
                if (next == null) return;
                // 更新の知らせなど、ほかの小窓が出ている間は待つ
                if (!ModUpdater.CanShowNotice) return;
                Show(next);
            }
            catch (Exception e) { Logger.Exception(e, Tag); }
        }
    }
}
