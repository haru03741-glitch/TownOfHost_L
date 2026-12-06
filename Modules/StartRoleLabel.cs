using System;
using System.Linq;
using HarmonyLib;
using TMPro;
using UnityEngine;
using TownOfHostL.Roles.Core;
using static TownOfHostL.Translator;

namespace TownOfHostL.Modules;

/// <summary>
/// ロビーの開始ボタンの上に、ホストが GM になるか、/setrole で自分に役職を指定しているかを出す。
/// 始める前に「GM のまま」「指定したまま」に気づけるようにする。ホストの画面だけ。
/// </summary>
public static class StartRoleLabel
{
    static TextMeshPro label;
    static string builtText = "";
    static float nextBuild;

    static string Text()
    {
        var me = PlayerControl.LocalPlayer;
        if (me == null) return "";
        string own = "";
        if (Options.EnableGM != null && Options.EnableGM.GetBool())
            own = Utils.ColorString(Utils.GetRoleColor(CustomRoles.GM), Utils.GetRoleName(CustomRoles.GM));
        else if (SelectRoles.Reserved.TryGetValue(me.PlayerId, out var role))
            own = Utils.ColorString(Utils.GetRoleColor(role), Utils.GetRoleName(role));

        int others = SelectRoles.Reserved.Keys.Count(id => id != me.PlayerId && Utils.GetPlayerById(id) != null);
        if (own == "" && others == 0) return "";
        var text = own == "" ? "" : string.Format(GetString("StartRoleLabel.Own"), own);
        if (others > 0)
            text += (text == "" ? "" : "\n") + $"<size=70%>{string.Format(GetString("StartRoleLabel.Others"), others)}</size>";
        return text;
    }

    static void Update(GameStartManager gsm)
    {
        var button = gsm.StartButton;
        bool show = button != null && button.gameObject.activeInHierarchy
            && AmongUsClient.Instance != null && AmongUsClient.Instance.AmHost && GameStates.IsLobby;
        // 字は役職の指定・GM の設定・人の出入りでしか変わらないので、組み直しは 0.25 秒ごと
        if (show && Time.unscaledTime >= nextBuild)
        {
            nextBuild = Time.unscaledTime + 0.25f;
            builtText = Text();
        }
        if (!show) nextBuild = 0f; // 出し直す時は最初のフレームで組み直す
        var text = show ? builtText : "";
        if (text == "")
        {
            if (label != null) label.gameObject.SetActive(false);
            return;
        }
        if (label == null)
        {
            // 開始ボタンの字は暗い色の材質なので、白い字の GameStartText を元にする
            if (gsm.GameStartText == null) return;
            label = UnityEngine.Object.Instantiate(gsm.GameStartText, button.transform);
            label.DestroyTranslator();
            label.name = "StartRoleLabel";
            label.overrideColorTags = false;
            label.richText = true;
            label.alignment = TextAlignmentOptions.Bottom;
            label.enableWordWrapping = false;
            label.fontSize = label.fontSizeMax = label.fontSizeMin = 2.2f;
            label.enableAutoSizing = false;
            label.color = Color.white;
            label.outlineWidth = 0.25f;
            label.transform.localPosition = new Vector3(0f, 1.25f, -1f);
            label.transform.localScale = Vector3.one;
        }
        TextWriteCache.SetText(label, text);
        label.gameObject.SetActive(true);
    }

    /// <summary>TOHL を休ませる時に消す (束が外れると書き直されないので)</summary>
    public static void Hide()
    {
        if (label != null) label.gameObject.SetActive(false);
    }

    [HarmonyPatch(typeof(GameStartManager), nameof(GameStartManager.Update))]
    [TownOfHostL.Core.Modes.PatchBundle(TownOfHostL.Core.Modes.PatchBundles.Standard)]
    static class UpdatePatch
    {
        public static void Postfix(GameStartManager __instance)
        {
            try { if (__instance != null) Update(__instance); }
            catch (Exception e) { Logger.Exception(e, nameof(StartRoleLabel)); }
        }
    }
}
