using System;
using Hazel;
using TMPro;
using UnityEngine;
using TownOfHostL.Roles.Core;
using TownOfHostL.Roles.Core.Interfaces;

namespace TownOfHostL.Modules;

public enum UsesButton : byte { Ability, Kill, Pet }

public readonly struct RoleHudState : IEquatable<RoleHudState>
{
    public readonly string KillLabel;
    public readonly string AbilityLabel;
    public readonly string PetLabel;
    public readonly bool HideKill, HideAbility, HideVent, HideSabotage;
    public readonly bool Trigger;
    public readonly int Uses;
    public readonly UsesButton UsesOn;
    public readonly Color32 UsesColor;

    public RoleHudState(string killLabel, string abilityLabel, string petLabel, bool hideKill, bool hideAbility, bool hideVent, bool hideSabotage, int uses, UsesButton usesOn, Color32 usesColor, bool trigger = false)
    {
        KillLabel = killLabel;
        AbilityLabel = abilityLabel;
        PetLabel = petLabel;
        HideKill = hideKill;
        HideAbility = hideAbility;
        HideVent = hideVent;
        HideSabotage = hideSabotage;
        Uses = uses;
        UsesOn = usesOn;
        UsesColor = usesColor;
        Trigger = trigger;
    }

    public static readonly RoleHudState None = new(null, null, null, false, false, false, false, -1, UsesButton.Ability, Color.white);

    public bool Equals(RoleHudState o)
        => KillLabel == o.KillLabel && AbilityLabel == o.AbilityLabel && PetLabel == o.PetLabel
           && HideKill == o.HideKill && HideAbility == o.HideAbility && HideVent == o.HideVent && HideSabotage == o.HideSabotage
           && Uses == o.Uses && UsesOn == o.UsesOn && Trigger == o.Trigger
           && UsesColor.r == o.UsesColor.r && UsesColor.g == o.UsesColor.g && UsesColor.b == o.UsesColor.b;
    public override bool Equals(object obj) => obj is RoleHudState o && Equals(o);
    public override int GetHashCode() => HashCode.Combine(KillLabel, AbilityLabel, PetLabel, Uses, UsesOn, HideKill, HideAbility);

    public void Write(MessageWriter w)
    {
        byte flags = 0;
        if (KillLabel != null) flags |= 1;
        if (AbilityLabel != null) flags |= 2;
        if (HideKill) flags |= 4;
        if (HideAbility) flags |= 8;
        if (HideVent) flags |= 16;
        if (HideSabotage) flags |= 32;
        if (PetLabel != null) flags |= 64;
        if (Trigger) flags |= 128;
        w.Write(flags);
        if (KillLabel != null) w.Write(KillLabel);
        if (AbilityLabel != null) w.Write(AbilityLabel);
        if (PetLabel != null) w.Write(PetLabel);
        w.WritePacked(Uses);
        if (Uses >= 0) { w.Write((byte)UsesOn); w.Write(UsesColor.r); w.Write(UsesColor.g); w.Write(UsesColor.b); }
    }

    public static RoleHudState Read(MessageReader r)
    {
        byte flags = r.ReadByte();
        string kill = (flags & 1) != 0 ? r.ReadString() : null;
        string ability = (flags & 2) != 0 ? r.ReadString() : null;
        string pet = (flags & 64) != 0 ? r.ReadString() : null;
        int uses = r.ReadPackedInt32();
        var usesOn = UsesButton.Ability;
        Color32 color = Color.white;
        if (uses >= 0)
        {
            byte on = r.ReadByte();
            usesOn = on <= (byte)UsesButton.Pet ? (UsesButton)on : UsesButton.Ability;
            color = new Color32(r.ReadByte(), r.ReadByte(), r.ReadByte(), 255);
        }
        return new(kill, ability, pet, (flags & 4) != 0, (flags & 8) != 0, (flags & 16) != 0, (flags & 32) != 0, uses, usesOn, color, (flags & 128) != 0);
    }
}

public static class RoleHud
{
    private const int MaxLabelLength = 40;

    private static readonly System.Collections.Generic.Dictionary<Type, bool> overridesAbilityText = new();

    public static RoleHudState Build(PlayerControl player, bool remote)
    {
        if (player == null || !player.IsAlive()) return RoleHudState.None;
        var roleClass = player.GetRoleClass();
        if (roleClass == null) return RoleHudState.None;

        string killLabel = player.RoleAs<IKiller>()?.OverrideKillButtonText(out string text) == true ? Clip(text) : null;
        string abilityLabel = null;
        bool hideAbility = false;
        var abilityRole = player.AbilityRole();
        if (abilityRole.HasAbility)
        {
            if (!remote || OverridesAbilityText(abilityRole)) abilityLabel = Clip(abilityRole.GetAbilityButtonText());
            hideAbility = !abilityRole.CanUseAbilityButton();
        }
        if (player.GetCustomRole().IsCCCatRoles())
            hideAbility = !CatchCat.CatPlayer.CanUseVent(player);

        bool hideKill = !player.HasKillButtonOnScreen();
        bool hideVent = !player.CanUseImpostorVentButton();
        bool hideSabotage = player.RoleAs<IKiller>() is not null && !player.CanUseSabotageButton();

        string petLabel = null;
        if (player.PetRole() is { UsesPet: true } petUser)
        {
            try { petLabel = Clip(petUser.PetButtonText); }
            catch (Exception ex) { Logger.Exception(ex, "RoleHud.Pet"); }
        }

        int uses = -1;
        var usesOn = UsesButton.Ability;
        Color32 usesColor = Color.white;
        try
        {
            var usesRole = roleClass.UsesRemaining == null && player.Extra() is { } second ? second : roleClass;
            if (usesRole.UsesRemaining is int n)
            {
                uses = Math.Max(0, n);
                usesOn = usesRole.UsesOnPetButton ? UsesButton.Pet : usesRole.UsesOnKillButton ? UsesButton.Kill : UsesButton.Ability;
                usesColor = Utils.GetRoleColor(player.GetCustomRole());
            }
        }
        catch (Exception ex) { Logger.Exception(ex, "RoleHud.Uses"); }

        return new(killLabel, abilityLabel, petLabel, hideKill, hideAbility, hideVent, hideSabotage, uses, usesOn, usesColor, AbilityTrigger.ShowsButton(player));
    }

    private static bool OverridesAbilityText(RoleBase roleClass)
    {
        var type = roleClass.GetType();
        if (!overridesAbilityText.TryGetValue(type, out bool overrides))
        {
            var method = type.GetMethod(nameof(RoleBase.GetAbilityButtonText), Type.EmptyTypes);
            overridesAbilityText[type] = overrides = method != null && method.DeclaringType != typeof(RoleBase);
        }
        return overrides;
    }

    public static void SetButtonText(ActionButton button, string text)
    {
        if (button == null || text == null) return;
        var label = button.buttonLabelText;
        if (label != null && TextWriteCache.IsCurrent(label, text)) return;
        button.OverrideText(text);
        if (label != null) TextWriteCache.Remember(label, text);
    }

    private static string petDefaultText;
    private static bool petOverridden;
    private static ActionButton petButton;

    public static void ApplyPetLabel(HudManager hud, string text)
    {
        var button = hud == null ? null : hud.PetButton;
        if (button == null) return;
        if (petButton != button)
        {
            petButton = button;
            petOverridden = false;
            petDefaultText = null;
        }
        if (text != null)
        {
            if (!petOverridden)
            {
                petDefaultText = button.buttonLabelText != null ? button.buttonLabelText.text : null;
                petOverridden = true;
            }
            SetButtonText(button, text);
        }
        else if (petOverridden)
        {
            petOverridden = false;
            if (petDefaultText != null) SetButtonText(button, petDefaultText);
        }
    }

    public static void ForgetPetLabel()
    {
        petOverridden = false;
        petDefaultText = null;
        petButton = null;
    }

    private static string Clip(string text)
        => text == null ? null : text.Length > MaxLabelLength ? text.Substring(0, MaxLabelLength) : text;

    private static ActionButton usesButton;
    private static int usesShown = -1;

    public static void ApplyUses(HudManager hud, in RoleHudState state)
    {
        if (hud == null) return;
        ActionButton target = state.Uses < 0 ? null : state.UsesOn switch
        {
            UsesButton.Kill => hud.KillButton,
            UsesButton.Pet => hud.PetButton,
            _ => hud.AbilityButton,
        };
        if (usesButton != null && usesButton != target)
        {
            HideUses(usesButton);
            usesButton = null;
            usesShown = -1;
        }
        if (target == null || !EnsureUsesBadge(target, hud)) return;
        if (usesButton == target && usesShown == state.Uses && target.usesRemainingSprite.gameObject.activeSelf) return;
        target.SetUsesRemaining(state.Uses);
        if (target.usesRemainingSprite != null) target.usesRemainingSprite.color = state.UsesColor;
        usesButton = target;
        usesShown = state.Uses;
    }

    public static void ClearUses()
    {
        if (usesButton != null) HideUses(usesButton);
        usesButton = null;
        usesShown = -1;
    }

    private static void HideUses(ActionButton button)
    {
        if (button.usesRemainingSprite != null) button.usesRemainingSprite.gameObject.SetActive(false);
    }

    private static bool EnsureUsesBadge(ActionButton button, HudManager hud)
    {
        if (button.usesRemainingSprite != null && button.usesRemainingText != null) return true;
        var source = hud.AbilityButton;
        if (source == null || source == button || source.usesRemainingSprite == null) return false;
        var copy = UnityEngine.Object.Instantiate(source.usesRemainingSprite, button.transform);
        var pos = source.usesRemainingSprite.transform.localPosition;
        var text = copy.GetComponentInChildren<TextMeshPro>(true);
        if (button.graphic != null)
        {
            pos.z = Mathf.Min(pos.z, button.graphic.transform.localPosition.z - 0.1f);
            int order = button.graphic.sortingOrder + 1;
            copy.sortingOrder = order;
            if (text != null) text.sortingOrder = order + 1;
        }
        copy.transform.localPosition = pos;
        copy.gameObject.SetActive(false);
        button.usesRemainingSprite = copy;
        button.usesRemainingText = text;
        return text != null;
    }
}
