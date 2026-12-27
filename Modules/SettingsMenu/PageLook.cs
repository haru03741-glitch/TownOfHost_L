using System;
using UnityEngine;
using TownOfHostL.Modules;

namespace TownOfHostL.SettingsUI;

/// <summary>
/// L の頁 (文の書き換え・プリセット・アドオン・あそび方・かんたん設定) の置き場所と色。
/// 画面パックの見た目で開いている時は、上の札の列を残したままその下に収め、ボタンと行をパックの色で塗る
/// </summary>
internal static class PageLook
{
    private const float FullH = 4.15f, StyleH = 3.5f;
    private static readonly Color Slate = new(0.12f, 0.15f, 0.17f), Plate = new(0.86f, 0.87f, 0.89f);

    public static bool On => MenuStyle.On;
    /// <summary>頁に使える高さ</summary>
    public static float H => On ? StyleH : FullH;

    /// <summary>ボタンの中の色。L の見た目では null (縁だけ)</summary>
    public static Color? Fill(Color c) => On ? Color.Lerp(c, Color.black, 0.52f) : null;
    /// <summary>枠の中の色</summary>
    public static Color Panel => On ? Slate : Color.black;
    /// <summary>行の地。tint = L の見た目での色</summary>
    public static Color Row(Color tint, Color mark) => !On ? tint : mark == default ? Plate : Color.Lerp(Plate, mark, 0.45f);
    public static Color Ink(Color normal) => On ? new Color(0.1f, 0.1f, 0.12f) : normal;
    public static Color SubInk(Color normal) => On ? new Color(0.28f, 0.3f, 0.35f) : normal;


    /// <summary>頁の根を置く。shrink = 中身の高さが決まっている頁を、縮めて収める</summary>
    public static void Place(GameObject root, bool shrink = false)
    {
        if (!On) { root.transform.localPosition = new Vector3(4.41f, -2.2f, -6f); return; }
        const float y = -2.7f;
        float s = shrink ? StyleH / FullH : 1f;
        root.transform.localPosition = new Vector3(4.42f, y, -6f);
        root.transform.localScale = new Vector3(s, s, 1f);
        // 札の列は縮めないので、頁の根の隣に置く
        var go = Widget.Node("Tohl_pagetop", root.transform.parent, root.layer);
        go.transform.localPosition = new Vector3(4.5f, -0.485f, -6f);
        go.AddComponent<UnityEngine.Rendering.SortingGroup>().sortingOrder = 5;
        SettingsCover.Add(go);
        tops.Add(new UiScreen(go.transform) { MaxWidth = 8f, BaseOrder = 1 });
        RedrawTop();
    }

    // 頁ごとに 1 つずつある (隠れている頁の物も、出した時に正しいように全部書き直す)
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
