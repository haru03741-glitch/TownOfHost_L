using System;
using TMPro;
using UnityEngine;
using Object = UnityEngine.Object;

namespace TownOfHostL.SettingsUI;

internal static class ModeratorsPage
{
    public static readonly Color TabColor = new(0.42f, 0.86f, 0.8f);

    private const float W = 6.3f, ListW = W - 0.3f;
    private static readonly Color SubText = new(0.78f, 0.8f, 0.86f, 1f);

    private static GameObject _root;
    private static UiScreen _screen;
    private static IntPtr _menu;
    private static readonly OptEditor Editor = new(Show, null, SettingsPages.HostCanEdit);

    public static bool Built => _root && _screen != null && _screen.Alive;

    public static void Forget()
    {
        Editor.Clear();
        _screen?.Clear();
        _screen = null;
        if (_root) Object.Destroy(_root);
        _root = null;
        _menu = IntPtr.Zero;
    }

    public static void Build(GameOptionsMenu m)
    {
        if (Built && m && _menu == m.Pointer) { Show(); return; }
        Forget();
        if (!m || !UiAssets.Box) return;
        for (int i = 0; i < m.transform.childCount; i++)
        {
            var c = m.transform.GetChild(i);
            if (c.name != "CloseButton") c.gameObject.SetActive(false);
        }
        _root = Widget.Node("Tohl_moderatorspage", m.transform, m.gameObject.layer);
        PageLook.Place(_root);
        _root.AddComponent<UnityEngine.Rendering.SortingGroup>().sortingOrder = 5;
        SettingsCover.Add(_root);
        _menu = m.Pointer;
        _screen = new UiScreen(_root.transform) { MaxWidth = W, BaseOrder = 1 };
        Show();
    }

    public static void RefreshFromOutside()
    {
        if (Built && OptEditor.Busy == 0) Editor.Refresh();
    }

    public static void Show()
    {
        if (!Built) return;
        Editor.Clear();
        bool edit = SettingsPages.HostCanEdit();
        var opts = SettingsPages.ModeratorGroup().Opts;
        var page = new Stack(false,
            new Label(Tr("ModeratorPage.Title"), 2.1f) { Bold = true, NoWrap = true, MinFontSize = 1.2f, Color = TabColor, Width = ListW, Align = Align.Start },
            new Label(Tr("ModeratorPage.Keep"), 1.3f) { Color = SubText, Width = ListW, MaxLines = 2, MinFontSize = 0.9f, Align = Align.Start }) { Gap = 0.1f, Width = W, Align = Align.Start };
        for (int i = 0; i < opts.Count; i++) page.Add(OptEditor.Plated(Editor.Row(opts[i], edit, 0f, null, ListW - OptEditor.PlatePad * 2f), ListW, i));
        page.Add(new Label(Tr("ModeratorPage.HowTo"), 1.3f) { Color = SubText, Width = ListW, Align = Align.Start });
        Editor.Refresh();
        _screen.Set(new Layers(W, PageLook.H).Add(page, 0.1f, 0f));
    }

    private static string Tr(string key) => Translator.GetString(key);
}
