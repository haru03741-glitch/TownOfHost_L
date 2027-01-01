using HarmonyLib;
using TownOfHostL.Core.Modes;
using TownOfHostL.Roles.Core;

namespace TownOfHostL.Modules.Net;

[HarmonyPatch, PatchBundle(PatchBundles.Core)]
public static class ModClientView
{
    [HarmonyPatch(typeof(HudManager), nameof(HudManager.Update)), HarmonyPostfix]
    public static void HudUpdatePostfix(HudManager __instance)
    {
        if (!TownOfHostL.Core.VanillaHideAndSeek.IsClientMode) return;
        ModClientSync.Tick();
        ApplyHud(__instance);
        if (!ModClientSync.IsLinked) return;
        HudManagerPatch.EnsureOptionShower(__instance);
        HudManagerPatch.UpdateOptionShower();
    }

    private static RoleHudState applied = RoleHudState.None;

    public static void ForgetHud()
    {
        applied = RoleHudState.None;
        RoleHud.ClearUses();
        if (HudManager.InstanceExists) RoleHud.ApplyPetLabel(HudManager.Instance, null);
        RoleHud.ForgetPetLabel();
        TriggerButton.Hide();
    }

    [HarmonyPatch(typeof(Vent), nameof(Vent.CanUse)), HarmonyPostfix]
    public static void VentCanUsePostfix([HarmonyArgument(0)] NetworkedPlayerInfo pc, ref bool canUse, ref bool couldUse, ref float __result)
    {
        if (!TownOfHostL.Core.VanillaHideAndSeek.IsClientMode || !ModClientSync.ViewReady) return;
        var me = PlayerControl.LocalPlayer;
        if (me == null || pc == null || pc.PlayerId != me.PlayerId || me.inVent) return;
        if (pc.Role == null || !pc.Role.IsImpostor || !ModClientSync.RemoteHud.HideVent) return;
        canUse = couldUse = false;
        __result = float.MaxValue;
    }

    private static void ApplyHud(HudManager hud)
    {
        var client = AmongUsClient.Instance;
        bool started = client && client.IsGameStarted;
        var state = started && ModClientSync.ViewReady ? ModClientSync.RemoteHud : RoleHudState.None;
        var prev = applied;
        if (state.Equals(RoleHudState.None) && prev.Equals(RoleHudState.None)) return;
        var pc = PlayerControl.LocalPlayer;
        if (pc == null || pc.Data == null || hud.KillButton == null || hud.AbilityButton == null) return;
        applied = state;

        bool shown = (prev.HideKill && !state.HideKill) || (prev.HideAbility && !state.HideAbility)
                     || (prev.HideVent && !state.HideVent) || (prev.HideSabotage && !state.HideSabotage);
        bool inTask = started && !MeetingHud.Instance && !ExileController.Instance && !IntroCutscene.Instance;
        if (shown && inTask && !pc.Data.IsDead && pc.Data.Role != null) hud.SetHudActive(pc, pc.Data.Role, true);

        if (state.KillLabel != null) RoleHud.SetButtonText(hud.KillButton, state.KillLabel);
        else if (prev.KillLabel != null) RoleHud.SetButtonText(hud.KillButton, Translator.GetString(StringNames.KillLabel));
        if (state.AbilityLabel != null) RoleHud.SetButtonText(hud.AbilityButton, state.AbilityLabel);
        else if (prev.AbilityLabel != null && pc.Data.Role != null
                 && RoleBase.DefaultAbilityButtonText(pc.Data.Role.Role) is string label)
            RoleHud.SetButtonText(hud.AbilityButton, label);

        if (state.HideKill) hud.KillButton.ToggleVisible(false);
        if (state.HideAbility) hud.AbilityButton.ToggleVisible(false);
        if (state.HideVent && !pc.inVent && hud.ImpostorVentButton != null) hud.ImpostorVentButton.ToggleVisible(false);
        if (state.HideSabotage && hud.SabotageButton != null) hud.SabotageButton.ToggleVisible(false);

        if (state.PetLabel != null || prev.PetLabel != null) RoleHud.ApplyPetLabel(hud, state.PetLabel);

        RoleHud.ApplyUses(hud, state);
        TriggerButton.Apply(hud, state);
    }

    [HarmonyPatch(typeof(IntroCutscene), nameof(IntroCutscene.CoBegin)), HarmonyPostfix]
    public static void CoBeginPostfix(IntroCutscene __instance, ref Il2CppSystem.Collections.IEnumerator __result)
    {
        if (!ModClientSync.ViewReady) return;
        var intro = __instance;
        var patcher = new CoroutinPatcher(__result);
        patcher.AddPrefix(typeof(IntroCutscene), nameof(IntroCutscene.ShowRole), () => SetUpRoleTextPatch.Apply(intro));
        __result = patcher.EnumerateWithPatch();
    }

    [HarmonyPatch(typeof(IntroCutscene), nameof(IntroCutscene.BeginCrewmate)), HarmonyPrefix]
    public static void BeginCrewmatePrefix(IntroCutscene __instance, ref Il2CppSystem.Collections.Generic.List<PlayerControl> teamToDisplay)
    {
        if (ModClientSync.ViewReady) BeginCrewmatePatch.Prefix(__instance, ref teamToDisplay);
    }

    [HarmonyPatch(typeof(IntroCutscene), nameof(IntroCutscene.BeginCrewmate)), HarmonyPostfix]
    public static void BeginCrewmatePostfix(IntroCutscene __instance, ref Il2CppSystem.Collections.Generic.List<PlayerControl> teamToDisplay)
    {
        if (ModClientSync.ViewReady) BeginCrewmatePatch.Postfix(__instance, ref teamToDisplay);
    }

    [HarmonyPatch(typeof(IntroCutscene), nameof(IntroCutscene.BeginImpostor)), HarmonyPrefix]
    public static bool BeginImpostorPrefix(IntroCutscene __instance, ref Il2CppSystem.Collections.Generic.List<PlayerControl> yourTeam)
    {
        return !ModClientSync.ViewReady || BeginImpostorPatch.Prefix(__instance, ref yourTeam);
    }

    [HarmonyPatch(typeof(IntroCutscene), nameof(IntroCutscene.BeginImpostor)), HarmonyPostfix]
    public static void BeginImpostorPostfix(IntroCutscene __instance, ref Il2CppSystem.Collections.Generic.List<PlayerControl> yourTeam)
    {
        if (ModClientSync.ViewReady) BeginImpostorPatch.Postfix(__instance, ref yourTeam);
    }

    [HarmonyPatch(typeof(TaskPanelBehaviour), nameof(TaskPanelBehaviour.SetTaskText)), HarmonyPostfix]
    public static void SetTaskTextPostfix(TaskPanelBehaviour __instance)
    {
        if (!ModClientSync.ViewReady || GameStates.IsLobby) return;
        TaskPanelBehaviourPatch.PrependRoleInfo(__instance);
    }

    [HarmonyPatch(typeof(GameManager), nameof(GameManager.RpcEndGame)), HarmonyPrefix]
    public static void RpcEndGamePrefix([HarmonyArgument(0)] GameOverReason endReason)
    {
        try
        {
            VanillaHnsMatch.OnEnding(endReason);
            ModClientSync.SendEnd();
        }
        catch (System.Exception ex) { Logger.Exception(ex, "ModClientSync.SendEnd"); }
    }

    [HarmonyPatch(typeof(EndGameManager), nameof(EndGameManager.SetEverythingUp)), HarmonyPostfix]
    public static void SetEverythingUpPostfix(EndGameManager __instance)
    {
        if (!ModClientSync.EndReady) return;
        SetEverythingUpPatch.Postfix(__instance);
        ModClientSync.OnEndShown();
    }
}
