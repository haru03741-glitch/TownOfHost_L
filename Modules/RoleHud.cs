using System;
using Hazel;
using TMPro;
using UnityEngine;
using TownOfHostL.Roles.Core;
using TownOfHostL.Roles.Core.Interfaces;

namespace TownOfHostL.Modules;

/// <summary>残り回数を出すボタン</summary>
public enum UsesButton : byte { Ability, Kill, Pet }

/// <summary>
/// 役職ごとのボタンの見え方 (字・隠すか・隅の残り回数)。
/// ホストは自分の画面にこれを当て、同じ版の TOHL の客には客の分を組んで送る (<see cref="Net.ModClientSync"/>)。
/// 客の画面では隠す・字を替える・数を出すだけで、本編のボタンを使えるようにはしない。
/// </summary>
public readonly struct RoleHudState : IEquatable<RoleHudState>
{
    /// <summary>キルボタンの字。null は本編の字</summary>
    public readonly string KillLabel;
    /// <summary>能力ボタンの字。null は本編の字</summary>
    public readonly string AbilityLabel;
    /// <summary>ペットのボタンの字。null は本編の字</summary>
    public readonly string PetLabel;
    public readonly bool HideKill, HideAbility, HideVent, HideSabotage;
    /// <summary>ボタンの隅の残り回数。負なら出さない</summary>
    public readonly int Uses;
    public readonly UsesButton UsesOn;
    public readonly Color32 UsesColor;

    public RoleHudState(string killLabel, string abilityLabel, string petLabel, bool hideKill, bool hideAbility, bool hideVent, bool hideSabotage, int uses, UsesButton usesOn, Color32 usesColor)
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
    }

    public static readonly RoleHudState None = new(null, null, null, false, false, false, false, -1, UsesButton.Ability, Color.white);

    public bool Equals(RoleHudState o)
        => KillLabel == o.KillLabel && AbilityLabel == o.AbilityLabel && PetLabel == o.PetLabel
           && HideKill == o.HideKill && HideAbility == o.HideAbility && HideVent == o.HideVent && HideSabotage == o.HideSabotage
           && Uses == o.Uses && UsesOn == o.UsesOn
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
        return new(kill, ability, pet, (flags & 4) != 0, (flags & 8) != 0, (flags & 16) != 0, (flags & 32) != 0, uses, usesOn, color);
    }
}

public static class RoleHud
{
    // 1 つの字の上限 (文字数)。役職の字は長くても十数文字
    private const int MaxLabelLength = 40;

    private static readonly System.Collections.Generic.Dictionary<Type, bool> overridesAbilityText = new();

    /// <summary>
    /// <paramref name="player"/> のボタンの見え方を組む。
    /// <paramref name="remote"/> は客の画面に送る分: 能力ボタンの字は役職が書き換える時だけ載せる
    /// (既定の字はホストから見た本編の役職で決まり、客の手元の役職と食い違うことがある)。
    /// </summary>
    public static RoleHudState Build(PlayerControl player, bool remote)
    {
        if (player == null || !player.IsAlive()) return RoleHudState.None;
        var roleClass = player.GetRoleClass();
        if (roleClass == null) return RoleHudState.None;

        string killLabel = (roleClass as IKiller)?.OverrideKillButtonText(out string text) == true ? Clip(text) : null;
        string abilityLabel = null;
        bool hideAbility = false;
        if (roleClass.HasAbility)
        {
            if (!remote || OverridesAbilityText(roleClass)) abilityLabel = Clip(roleClass.GetAbilityButtonText());
            hideAbility = !roleClass.CanUseAbilityButton();
        }
        if (player.GetCustomRole().IsCCCatRoles())
            hideAbility = !CatchCat.CatPlayer.CanUseVent(player);

        bool hideKill = !player.HasKillButtonOnScreen();
        bool hideVent = !player.CanUseImpostorVentButton();
        bool hideSabotage = roleClass is IKiller killer && !killer.CanUseSabotageButton();

        string petLabel = null;
        if (roleClass is IUsePetButton { UsesPet: true } petUser)
        {
            try { petLabel = Clip(petUser.PetButtonText); }
            catch (Exception ex) { Logger.Exception(ex, "RoleHud.Pet"); }
        }

        int uses = -1;
        var usesOn = UsesButton.Ability;
        Color32 usesColor = Color.white;
        try
        {
            if (roleClass.UsesRemaining is int n)
            {
                uses = Math.Max(0, n);
                usesOn = roleClass.UsesOnPetButton ? UsesButton.Pet : roleClass.UsesOnKillButton ? UsesButton.Kill : UsesButton.Ability;
                usesColor = Utils.GetRoleColor(player.GetCustomRole());
            }
        }
        catch (Exception ex) { Logger.Exception(ex, "RoleHud.Uses"); }

        return new(killLabel, abilityLabel, petLabel, hideKill, hideAbility, hideVent, hideSabotage, uses, usesOn, usesColor);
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

    /// <summary>ボタンの字は前と同じなら書かない (毎フレーム文字列をゲーム側へ写さない)。本編が書き換えた時は書き直す</summary>
    public static void SetButtonText(ActionButton button, string text)
    {
        if (button == null || text == null) return;
        var label = button.buttonLabelText;
        if (label != null && TextWriteCache.IsCurrent(label, text)) return;
        button.OverrideText(text);
        if (label != null) TextWriteCache.Remember(label, text);
    }

    // ペットのボタンの、書き換える前の本編の字 (戻す時に使う)
    private static string petDefaultText;
    private static bool petOverridden;
    private static ActionButton petButton;

    /// <summary>ペットのボタンの字を当てる。null なら、書き換えていた時だけ本編の字へ戻す</summary>
    public static void ApplyPetLabel(HudManager hud, string text)
    {
        var button = hud == null ? null : hud.PetButton;
        if (button == null) return;
        // HUD が作り直されたら、前のボタンの記録は使わない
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

    /// <summary>画面が作り直された時など。書き換えの記録を捨てる</summary>
    public static void ForgetPetLabel()
    {
        petOverridden = false;
        petDefaultText = null;
        petButton = null;
    }

    private static string Clip(string text)
        => text == null ? null : text.Length > MaxLabelLength ? text.Substring(0, MaxLabelLength) : text;

    // ── ボタンの隅の数 (ホストと客で共通) ──

    private static ActionButton usesButton;
    private static int usesShown = -1;

    /// <summary>ボタンの隅の残り回数を、変わった時だけ書く。負なら消す</summary>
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
        // 本編が役職の初めに数を消す (SetInfiniteUses) ことがあるので、出ているかも見る
        if (usesButton == target && usesShown == state.Uses && target.usesRemainingSprite.gameObject.activeSelf) return;
        target.SetUsesRemaining(state.Uses);
        if (target.usesRemainingSprite != null) target.usesRemainingSprite.color = state.UsesColor;
        usesButton = target;
        usesShown = state.Uses;
    }

    /// <summary>出している数を消す (試合の終わり・役職が無くなった時)</summary>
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

    /// <summary>
    /// 数を出す部品があるか。キルボタン・ペットのボタンに無い時は、能力ボタンの部品をコピーして付ける
    /// </summary>
    private static bool EnsureUsesBadge(ActionButton button, HudManager hud)
    {
        if (button.usesRemainingSprite != null && button.usesRemainingText != null) return true;
        var source = hud.AbilityButton;
        if (source == null || source == button || source.usesRemainingSprite == null) return false;
        var copy = UnityEngine.Object.Instantiate(source.usesRemainingSprite, button.transform);
        var pos = source.usesRemainingSprite.transform.localPosition;
        var text = copy.GetComponentInChildren<TextMeshPro>(true);
        // ボタンの絵より手前に描く (ペットのボタンは絵の重なり順が能力ボタンと違い、そのままだと数が絵の後ろに隠れる)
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
