using System;
using UnityEngine;
using UnityEngine.UI;

namespace TownOfHostL.Modules;

public static class TriggerButton
{
    private static AbilityButton button;
    private static int uses = -1;
    private static bool red;
    private static bool? usable;

    public static void Apply(HudManager hud, in RoleHudState state)
    {
        var me = PlayerControl.LocalPlayer;
        bool show = state.Trigger && hud && me && me.Data != null && !me.Data.IsDead && AbilityTrigger.Playing
            && (hud.UseButton.gameObject.activeSelf || hud.PetButton.gameObject.activeSelf);
        if (!show) { Hide(); return; }
        if (!button) Create(hud, me);
        if (!button) return;
        if (!button.gameObject.activeSelf) button.gameObject.SetActive(true);
        RoleHud.SetButtonText(button, state.PetLabel ?? Translator.GetString("TriggerButton"));
        if (red != Red(me)) Paint(me);
        int left = state.UsesOn == UsesButton.Pet ? state.Uses : -1;
        if (left != uses)
        {
            uses = left;
            if (left < 0) button.SetInfiniteUses();
            else
            {
                button.SetUsesRemaining(left);
                if (button.usesRemainingSprite) button.usesRemainingSprite.color = state.UsesColor;
            }
        }
        bool can = me.CanMove && left != 0;
        if (can == usable) return;
        usable = can;
        if (can) button.SetEnabled(); else button.SetDisabled();
    }

    public static void Hide()
    {
        if (button && button.gameObject.activeSelf) button.gameObject.SetActive(false);
    }

    private static void Create(HudManager hud, PlayerControl me)
    {
        var source = hud.AbilityButton;
        if (!source || !hud.PetButton) return;
        button = UnityEngine.Object.Instantiate(source, hud.PetButton.transform.parent);
        button.name = "TohlTriggerButton";
        uses = -2;
        usable = null;
        Paint(me);
        var press = button.GetComponent<PassiveButton>();
        press.OnClick = new Button.ButtonClickedEvent();
        press.OnClick.AddListener((Action)(() => AbilityTrigger.Press(AbilityTrigger.Kind.Screen)));
    }

    private static bool Red(PlayerControl me) => me.Data.Role && me.Data.Role.IsImpostor;

    private static void Paint(PlayerControl me)
    {
        red = Red(me);
        var want = red ? AmongUs.GameOptions.RoleTypes.Shapeshifter : AmongUs.GameOptions.RoleTypes.GuardianAngel;
        foreach (var role in RoleManager.Instance.AllRoles)
            if (role && role.Role == want && role.Ability && role.Ability.Image)
            {
                button.SetFromSettings(role.Ability);
                button.SetCoolDown(0f, 1f);
                uses = -2;
                usable = null;
                return;
            }
    }
}
