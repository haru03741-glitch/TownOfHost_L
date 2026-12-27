using System;
using UnityEngine;
using TownOfHostL.Modules;

namespace TownOfHostL.SettingsUI;

internal static class PageLook
{
    private const float FullH = 4.15f, StyleH = 3.5f;
    private static readonly Color Slate = new(0.12f, 0.15f, 0.17f), Plate = new(0.86f, 0.87f, 0.89f);

    public static bool On => MenuStyle.On;
    public static float H => On ? StyleH : FullH;

    public static Color? Fill(Color c) => On ? Color.Lerp(c, Color.black, 0.52f) : null;
    public static Color Panel => On ? Slate : Color.black;
    public static Color Row(Color tint, Color mark) => !On ? tint : mark == default ? Plate : Color.Lerp(Plate, mark, 0.45f);
    public static Color Ink(Color normal) => On ? new Color(0.1f, 0.1f, 0.12f) : normal;
    public static Color SubInk(Color normal) => On ? new Color(0.28f, 0.3f, 0.35f) : normal;


    public static void Place(GameObject root, bool shrink = false)
    {
        if (!On) { root.transform.localPosition = new Vector3(4.41f, -2.2f, -6f); return; }
        const float y = -2.7f;
        float s = shrink ? StyleH / FullH : 1f;
        root.transform.localPosition = new Vector3(4.42f, y, -6f);
        root.transform.localScale = new Vector3(s, s, 1f);
        var go = Widget.Node("Tohl_pagetop", root.transform.parent, root.layer);
        go.transform.localPosition = new Vector3(4.5f, -0.485f, -6f);
        go.AddComponent<UnityEngine.Rendering.SortingGroup>().sortingOrder = 5;
        SettingsCover.Add(go);
        tops.Add(new UiScreen(go.transform) { MaxWidth = 8f, BaseOrder = 1 });
        RedrawTop();
    }

    private static readonly System.Collections.Generic.List<UiScreen> tops = new();

    public static void RedrawTop()
    {
        tops.RemoveAll(t => !t.Alive);
        if (MenuStyle.Now is not { } style) return;
        foreach (var t in tops) t.Set(style.TopRow());
    }

    public static void Forget()
    {
        foreach (var t in tops)
        {
            t.Clear();
            if (t.Alive) UnityEngine.Object.Destroy(t.Root.gameObject);
        }
        tops.Clear();
    }
}
