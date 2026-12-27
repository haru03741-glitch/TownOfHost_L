// Based on https://github.com/haru03741-glitch/More-Roles-Plus src/Options/SettingsCover.cs (GPL-3.0)
using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;

namespace TownOfHostL.SettingsUI;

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

    internal static void Reset()
    {
        Roots.Clear();
        LowerChatNotice();
        Hidden.Clear();
        _covered = false;
    }

    private const int ChatNoticeLift = 3000;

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

    private static readonly Dictionary<int, (Renderer r, int layer, int order)> Lifted = new();
    private static readonly Dictionary<int, (SpriteMask m, int frontLayer, int front, int backLayer, int back)> LiftedMasks = new();

    private static void Raise(GameObject go)
    {
        foreach (var r in go.GetComponentsInChildren<Renderer>(true))
        {
            if (!r || Lifted.ContainsKey(r.GetInstanceID())) continue;
            Lifted[r.GetInstanceID()] = (r, r.sortingLayerID, r.sortingOrder);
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

    private const int LayerSpan = 1000;

    private static int LiftedOrder(int layerId, int order)
    {
        int value = SortingLayer.GetLayerValueFromID(layerId);
        int lifted = ChatNoticeLift + value * LayerSpan + Mathf.Clamp(order, -LayerSpan / 2 + 1, LayerSpan / 2 - 1);
        return Mathf.Clamp(lifted, short.MinValue, short.MaxValue);
    }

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

    [HarmonyPatch(typeof(ChatController), nameof(ChatController.AddChat)), HarmonyPostfix]
    public static void AddChat(ChatController __instance) => SettingsCover.RaiseChatNotice(__instance);
}
