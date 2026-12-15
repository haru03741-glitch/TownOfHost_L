// Based on https://github.com/haru03741-glitch/More-Roles-Plus src/Options/SettingsCover.cs (GPL-3.0)
using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;

namespace TownOfHostL.SettingsUI;

// 設定画面に足した頁 (SortingGroup の順番 5) は描く順番を上げて本編の画面の手前に描くが、
// 本編の ESC の窓とチャットは順番 0 のままなので、それらの手前にも出てしまう。どちらかが開いている間は隠し、閉じたら隠した物だけ戻す。
// 開く・閉じるの後置で即座に見て、後置が呼ばれない道の分は 0.1 秒ごとにも見る (頁が 1 つも無い間は何もしない)
internal static class SettingsCover
{
    private const float Every = 0.1f;

    private static readonly List<GameObject> Roots = new();
    private static readonly List<GameObject> Hidden = new();
    private static bool _covered;
    private static float _next;

    internal static void Add(GameObject root)
    {
        if (!root) return;
        Roots.Add(root);
        if (_covered && root.activeSelf)
        {
            root.SetActive(false);
            Hidden.Add(root);
        }
    }

    // 設定画面が開いている間、毎フレーム
    internal static void Tick()
    {
        if (Roots.Count == 0 || Time.unscaledTime < _next) return;
        _next = Time.unscaledTime + Every;
        Refresh();
    }

    internal static void Refresh()
    {
        if (Roots.Count == 0) return;
        for (int i = Roots.Count - 1; i >= 0; i--)
            if (!Roots[i]) Roots.RemoveAt(i);
        bool covered = Roots.Count > 0 && Covered();
        if (covered == _covered) return;
        _covered = covered;
        if (covered)
        {
            foreach (var r in Roots)
            {
                if (!r.activeSelf) continue;
                r.SetActive(false);
                Hidden.Add(r);
            }
        }
        else
        {
            foreach (var h in Hidden)
                if (h) h.SetActive(true);
            Hidden.Clear();
        }
    }

    // 設定画面を閉じた時 (頁は破棄される)
    internal static void Reset()
    {
        Roots.Clear();
        LowerChatNotice();
        Hidden.Clear();
        _covered = false;
    }

    // 設定画面の頁 (順番 5) や項目へ移動の窓 (30) より手前に出すため、届いたチャットの知らせの描く順番に足す数
    // (既定より前の層にあった物も頁の手前に来るよう、層の幅 (LayerSpan) の数倍にする)
    private const int ChatNoticeLift = 3000;

    /// <summary>
    /// チャットが届いた時、左上に出る本編の知らせ (と未読の点) を設定画面の頁の手前に描く。
    /// 本編の知らせは順番 0 のままなので、設定画面を開いていると頁の後ろに隠れて、届いたのが分からない。
    /// 知らせに SortingGroup を付けると、外にある切り抜き (マスク) が中に効かなくなり、黒い帯が消えて吹き出しが大きく崩れる
    /// (設定画面を開いたままだと、吹き出しが検索欄などに重なって崩れて見えた)。
    /// なので SortingGroup は使わず、知らせの中の絵と字の描く順番 (と中の切り抜きの範囲) を同じ数だけ上げ、閉じたら元へ戻す
    /// </summary>
    internal static void RaiseChatNotice(ChatController chat)
    {
        if (!chat || Roots.Count == 0) return;
        try
        {
            if (chat.chatNotification) Raise(chat.chatNotification.gameObject);
            if (chat.chatNotifyDot) Raise(chat.chatNotifyDot.gameObject);
        }
        catch (System.Exception ex) { Logger.Warn($"チャットの知らせを手前に出せません: {ex.Message}", "SettingsCover"); }
    }

    // 上げた物と元の値 (Il2Cpp の部品は取り出すたびに包みが替わるので、番号で引く)
    private static readonly Dictionary<int, (Renderer r, int layer, int order)> Lifted = new();
    private static readonly Dictionary<int, (SpriteMask m, int frontLayer, int front, int backLayer, int back)> LiftedMasks = new();

    private static void Raise(GameObject go)
    {
        foreach (var r in go.GetComponentsInChildren<Renderer>(true))
        {
            if (!r || Lifted.ContainsKey(r.GetInstanceID())) continue;
            Lifted[r.GetInstanceID()] = (r, r.sortingLayerID, r.sortingOrder);
            // 設定画面の頁と同じ描く層 (既定) に揃えてから、順番を上げる。
            // 知らせの中は層が分かれている (名前の字は白い枠より上の層にあり、順番の数は枠より小さい) ので、
            // 層をそのまま捨てて順番だけ足すと、名前が白い枠の後ろに回って見えなくなった (2026-12-14 の画面)。
            // 元の層の前後を順番の大きさに置き換えて、中の前後を保つ
            var order = LiftedOrder(r.sortingLayerID, r.sortingOrder);
            r.sortingLayerID = 0;
            r.sortingOrder = order;
        }
        foreach (var m in go.GetComponentsInChildren<SpriteMask>(true))
        {
            if (!m || !m.isCustomRangeActive || LiftedMasks.ContainsKey(m.GetInstanceID())) continue;
            LiftedMasks[m.GetInstanceID()] = (m, m.frontSortingLayerID, m.frontSortingOrder, m.backSortingLayerID, m.backSortingOrder);
            var front = LiftedOrder(m.frontSortingLayerID, m.frontSortingOrder);
            var back = LiftedOrder(m.backSortingLayerID, m.backSortingOrder);
            m.frontSortingLayerID = 0;
            m.backSortingLayerID = 0;
            m.frontSortingOrder = front;
            m.backSortingOrder = back;
        }
    }

    // 層 1 つ分の順番の幅 (知らせの中の順番はこれより十分小さい)
    private const int LayerSpan = 1000;

    /// <summary>元の層と順番から、既定の層での順番を作る (層の前後 → 順番の前後の順に並ぶ。どれも設定画面の頁より手前)</summary>
    private static int LiftedOrder(int layerId, int order)
    {
        int value = SortingLayer.GetLayerValueFromID(layerId);
        int lifted = ChatNoticeLift + value * LayerSpan + Mathf.Clamp(order, -LayerSpan / 2 + 1, LayerSpan / 2 - 1);
        return Mathf.Clamp(lifted, short.MinValue, short.MaxValue);
    }

    // 上げた順番を戻して、本編の知らせの描き方に戻す
    internal static void LowerChatNotice()
    {
        foreach (var (r, layer, order) in Lifted.Values)
        {
            if (!r) continue;
            r.sortingLayerID = layer;
            r.sortingOrder = order;
        }
        Lifted.Clear();
        foreach (var (m, frontLayer, front, backLayer, back) in LiftedMasks.Values)
        {
            if (!m) continue;
            m.frontSortingLayerID = frontLayer;
            m.frontSortingOrder = front;
            m.backSortingLayerID = backLayer;
            m.backSortingOrder = back;
        }
        LiftedMasks.Clear();
    }

    private static bool Covered()
    {
        var hud = HudManager.InstanceExists ? HudManager.Instance : null;
        if (!hud) return false;
        return hud.GameMenu && hud.GameMenu.IsOpen || hud.Chat && hud.Chat.IsOpenOrOpening;
    }
}

[HarmonyPatch]
[TownOfHostL.Core.Modes.PatchBundle(TownOfHostL.Core.Modes.PatchBundles.Settings)]
internal static class SettingsCoverPatches
{
    [HarmonyPatch(typeof(OptionsMenuBehaviour), nameof(OptionsMenuBehaviour.Open)), HarmonyPostfix]
    public static void Open() => SettingsCover.Refresh();

    [HarmonyPatch(typeof(OptionsMenuBehaviour), nameof(OptionsMenuBehaviour.Close)), HarmonyPostfix]
    public static void Close() => SettingsCover.Refresh();

    [HarmonyPatch(typeof(ChatController), nameof(ChatController.Toggle)), HarmonyPostfix]
    public static void Toggle() => SettingsCover.Refresh();

    // チャットが届いたら、その知らせを設定画面の手前に出す
    [HarmonyPatch(typeof(ChatController), nameof(ChatController.AddChat)), HarmonyPostfix]
    public static void AddChat(ChatController __instance) => SettingsCover.RaiseChatNotice(__instance);
}
