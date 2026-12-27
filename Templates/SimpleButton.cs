using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine.Events;
using UnityEngine;
using Object = UnityEngine.Object;

namespace TownOfHostL.Templates;

public class SimpleButton
{
    public SimpleButton(
        Transform parent,
        string name,
        Vector3 localPosition,
        Color32 normalColor,
        Color32 hoverColor,
        Action action,
        string label,
        bool isActive = true)
    {
        if (baseButton == null)
        {
            throw new InvalidOperationException("baseButtonが未設定");
        }

        Button = Object.Instantiate(baseButton, parent);
        Label = Button.transform.Find("FontPlacer/Text_TMP").GetComponent<TextMeshPro>();
        NormalSprite = Button.inactiveSprites.GetComponent<SpriteRenderer>();
        HoverSprite = Button.activeSprites.GetComponent<SpriteRenderer>();
        buttonCollider = Button.GetComponent<BoxCollider2D>();

        var container = Label.transform.parent;
        Object.Destroy(Label.GetComponent<AspectPosition>());
        container.SetLocalX(0f);
        Label.transform.SetLocalX(0f);
        Label.horizontalAlignment = HorizontalAlignmentOptions.Center;

        Button.name = name;
        Button.transform.localPosition = localPosition;
        NormalSprite.color = normalColor;
        HoverSprite.color = hoverColor;
        Button.OnClick.AddListener(ClickActionFor(name, action));
        Label.text = label;
        Button.gameObject.SetActive(isActive);
    }
    private static readonly Dictionary<string, Action> currentActions = new();
    private static readonly Dictionary<string, UnityAction> clickActions = new();

    private static UnityAction ClickActionFor(string name, Action action)
    {
        currentActions[name] = action;
        if (!clickActions.TryGetValue(name, out var click))
        {
            click = (Action)(() =>
            {
                if (currentActions.TryGetValue(name, out var a)) a?.Invoke();
            });
            clickActions[name] = click;
        }
        return click;
    }

    public PassiveButton Button { get; }
    public TextMeshPro Label { get; }
    public SpriteRenderer NormalSprite { get; }
    public SpriteRenderer HoverSprite { get; }
    private readonly BoxCollider2D buttonCollider;
    private Vector2 _scale;
    public Vector2 Scale
    {
        get => _scale;
        set => _scale = NormalSprite.size = HoverSprite.size = buttonCollider.size = value;
    }
    private float _fontSize;
    public float FontSize
    {
        get => _fontSize;
        set => _fontSize = Label.fontSize = Label.fontSizeMin = Label.fontSizeMax = value;
    }

    private static PassiveButton baseButton;
    public static void SetBase(PassiveButton passiveButton)
    {
        if (baseButton != null || passiveButton == null)
        {
            return;
        }
        baseButton = Object.Instantiate(passiveButton);
        var label = baseButton.transform.Find("FontPlacer/Text_TMP").GetComponent<TextMeshPro>();
        baseButton.gameObject.SetActive(false);
        Object.DontDestroyOnLoad(baseButton);
        baseButton.name = "TOH_SimpleButtonBase";
        Object.Destroy(baseButton.GetComponent<AspectPosition>());
        label.DestroyTranslator();
        label.fontSize = label.fontSizeMax = label.fontSizeMin = 3.5f;
        label.enableWordWrapping = false;
        label.text = "TOH SIMPLE BUTTON BASE";
        var buttonCollider = baseButton.GetComponent<BoxCollider2D>();
        buttonCollider.offset = new(0f, 0f);
        baseButton.OnClick = new();
    }
    public static bool IsNullOrDestroyed(SimpleButton button) => button == null || button.Button == null;
}