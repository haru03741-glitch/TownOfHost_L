using UnityEngine;

namespace TownOfHostL.Core;

public struct RoleNameView
{
    public bool Enabled;
    public bool ShowAddons { get; private set; }
    public string Prefix;

    public Color MainColor { get; private set; }
    public string MainText { get; private set; }
    public bool MainChanged { get; private set; }
    public string Replaced { get; private set; }

    public RoleNameView(bool enabled)
    {
        Enabled = enabled;
        ShowAddons = enabled;
        Prefix = "";
        MainColor = Color.white;
        MainText = null;
        MainChanged = false;
        MainShowAddons = false;
        Replaced = null;
    }

    public void SetMainRole(Color color, string text, bool showAddons = false)
    {
        MainColor = color;
        MainText = text;
        MainChanged = true;
        MainShowAddons = showAddons;
        Replaced = null;
    }
    public bool MainShowAddons { get; private set; }

    public void Replace(string text)
    {
        Replaced = text;
        Prefix = "";
    }
}
