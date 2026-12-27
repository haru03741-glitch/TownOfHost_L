using System;
using TMPro;
using UnityEngine;

namespace TownOfHostL.SettingsUI;

internal static class AskBox
{
    private const float W = 5.4f, Pad = 0.22f, BtnH = 0.42f;
    private static UiScreen shade, panel;
    private static Action cancel;

    public static bool IsOpen => panel is { Alive: true };

    public static bool Open(string title, string body, Action onCancel, params (string text, Color color, Action click)[] buttons)
    {
        Close();
        var menu = GameSettingMenu.Instance;
        if (!menu || !UiAssets.Box) return false;
        var parent = menu.transform;
        float z = parent.position.z;
        foreach (var c in parent.GetComponentsInChildren<Collider2D>(false)) if (c) z = Mathf.Min(z, c.transform.position.z);
        return Build(parent, z, title, body, onCancel, buttons);
    }

    public static bool OpenOnHud(string title, string body, Action onCancel, params (string text, Color color, Action click)[] buttons)
    {
        Close();
        if (!HudManager.InstanceExists || !UiAssets.Box) return false;
        var parent = HudManager.Instance.transform;
        return Build(parent, parent.position.z - 200f, title, body, onCancel, buttons);
    }

    private static bool Build(Transform parent, float z, string title, string body, Action onCancel, (string text, Color color, Action click)[] buttons)
    {
        shade = Layer("Tohl_AskShade", parent, z - 2f, 44, 20f);
        panel = Layer("Tohl_AskBox", parent, z - 3f, 45, W + 0.5f);
        cancel = onCancel;

        var back = new Button(new Spacer(20f, 12f), Dismiss) { Size = new Vector2(20f, 12f), Padding = Vector2.zero, Color = Color.clear, Hollow = true };
        back.OnHover = () => { if (back.BackRenderer) back.BackRenderer.color = Color.clear; };
        shade.Set(back);

        float inner = W - Pad * 2f, w = (inner - 0.12f * (buttons.Length - 1)) / buttons.Length;
        var row = new Stack(true) { Gap = 0.12f };
        foreach (var (text, color, click) in buttons)
            row.Add(new Button(new Label(text, 1.45f) { Bold = true, NoWrap = true, Width = w - 0.16f, MinFontSize = 0.8f, TextAlign = TextAlignmentOptions.Center, Color = Color.white }, () => { cancel = null; Close(); click(); })
            { Size = new Vector2(w, BtnH), Padding = new Vector2(0.08f, 0.02f), Color = Color.Lerp(color, Color.white, 0.35f), Fill = color });
        panel.Set(new Box(new Stack(false,
            new Label(title, 2f) { Bold = true, Width = inner, MinFontSize = 1.2f, Color = Color.white },
            new Label(body, 1.45f) { Width = inner, MinFontSize = 0.9f, MaxLines = 14, Color = new Color(0.86f, 0.88f, 0.92f) },
            row) { Gap = 0.18f, Width = inner, Align = Align.Start })
        { Padding = new Vector2(Pad, Pad), Color = new Color(0.45f, 0.48f, 0.54f), Fill = new Color(0.08f, 0.085f, 0.1f, 0.99f) });
        return true;
    }

    private static UiScreen Layer(string name, Transform parent, float z, int order, float width)
    {
        var node = Widget.Node(name, parent, parent.gameObject.layer);
        node.transform.localPosition = Vector3.zero;
        var p = node.transform.position;
        node.transform.position = new Vector3(p.x, p.y, z);
        node.AddComponent<UnityEngine.Rendering.SortingGroup>().sortingOrder = order;
        return new UiScreen(node.transform) { MaxWidth = width, BaseOrder = 1 };
    }

    private static void Dismiss()
    {
        var c = cancel;
        cancel = null;
        Close();
        c?.Invoke();
    }

    public static void Close()
    {
        foreach (var s in new[] { shade, panel })
        {
            if (s == null) continue;
            s.Clear();
            if (s.Alive) UnityEngine.Object.Destroy(s.Root.gameObject);
        }
        shade = panel = null;
    }

    public static void Tick()
    {
        if (panel == null) return;
        if (!panel.Alive || Input.GetKeyDown(KeyCode.Escape)) Dismiss();
    }
}
