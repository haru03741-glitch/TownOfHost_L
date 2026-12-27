// Based on https://github.com/haru03741-glitch/More-Roles-Plus src/Options/RolePage.cs (GPL-3.0),
// which is based on https://github.com/Dolly1016/Nebula-Public NebulaPluginNova/Configuration/NebulaSettingMenu.cs (GPL-3.0)
using UnityEngine;

namespace TownOfHostL.SettingsUI;

internal static class RolePage
{
    private static readonly Vector3 Center = new(4.41f, -2.2f, -6f);
    private const float W = 6.3f, H = 4.15f;
    private const float ChipsHeight = 0.42f;

    private static readonly RoleBrowser Browser = new(W, H, "rolepage");

    private static GameObject _root;
    private static System.IntPtr _menu;
    private static bool _built;
    private static TabGroup _team = TabGroup.ImpostorRoles;
    private static bool _active;
    private static string _query = "";
    private static bool _dirty;

    public static bool Built => _built && _root;

    public static int HitCount => Browser.HitCount;
    public static bool Searching => _query.Length > 0;

    public static float ChipsWorldHeight => Built && !Searching ? ChipsHeight * _root.transform.lossyScale.y : 0f;

    public static void Build(GameOptionsMenu m)
    {
        if (Built && m && _menu == m.Pointer) return;
        Teardown();
        if (!m || !UiAssets.Box) return;
        for (int i = 0; i < m.transform.childCount; i++)
        {
            var c = m.transform.GetChild(i);
            if (c.name != "CloseButton") c.gameObject.SetActive(false);
        }
        _root = Widget.Node("Tohl_rolepage", m.transform, m.gameObject.layer);
        _root.transform.localPosition = Center;
        _root.AddComponent<UnityEngine.Rendering.SortingGroup>().sortingOrder = 5;
        SettingsCover.Add(_root);
        _menu = m.Pointer;
        _built = true;
        _dirty = false;
        Browser.ChipScreen = ChipScreen(m);
        Browser.Attach(new UiScreen(_root.transform) { MaxWidth = W, BaseOrder = 1 }, _team, _active, _query);
    }

    private static UiScreen ChipScreen(GameOptionsMenu m)
    {
        if (!GameSettingMenuPatch.CatFoot(out var topLeft, out float width)) return null;
        var t = m.transform;
        var go = Widget.Node("Tohl_rolechips", t, m.gameObject.layer);
        var local = t.InverseTransformPoint(topLeft);
        go.transform.localPosition = new Vector3(local.x, local.y, Center.z);
        go.AddComponent<UnityEngine.Rendering.SortingGroup>().sortingOrder = 5;
        SettingsCover.Add(go);
        float w = t.InverseTransformVector(new Vector3(width, 0f, 0f)).x;
        return new UiScreen(go.transform) { Anchor = Align.Start, MaxWidth = w, BaseOrder = 1 };
    }

    public static void Unbuild() => Teardown();

    private static void Teardown()
    {
        Browser.Detach();
        if (_root) Object.Destroy(_root);
        _root = null;
        _menu = System.IntPtr.Zero;
        _built = false;
    }

    public static void Forget()
    {
        Teardown();
        _team = TabGroup.ImpostorRoles;
        _active = false;
        _query = "";
        _dirty = false;
        RoleCatalog.Clear();
        SettingsSearch.ClearCache();
    }

    public static void Prepare(TabGroup? team, string query, bool active = false)
    {
        query ??= "";
        if (team.HasValue && team.Value != _team)
        {
            _team = team.Value;
            _dirty = true;
        }
        if (active != _active && query.Length == 0)
        {
            _active = active;
            _dirty = true;
        }
        if (query != _query)
        {
            _query = query;
            _dirty = true;
        }
    }

    public static void Apply()
    {
        if (!_dirty) return;
        _dirty = false;
        if (Built) Browser.Show(_team, _active, _query);
    }

    public static void SetQuery(string q)
    {
        Prepare(null, q, _active);
        Apply();
    }

    public static void RefreshFromOutside()
    {
        if (!Built) return;
        if (OptEditor.Busy > 0) return;
        Browser.RefreshFromOutside();
    }

    public static void RebuildCards()
    {
        if (Built) Browser.Rebuild();
    }

    public static void Tick()
    {
        if (!Built) return;
        Browser.Tick();
    }
}
