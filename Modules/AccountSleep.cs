using BepInEx.Unity.IL2CPP.Utils.Collections;
using HarmonyLib;
using TownOfHostL.Core.Modes;
using UnityEngine;

namespace TownOfHostL.Modules;

// Based on https://github.com/haru03741-glitch/More-Roles-Plus (src/Menu/AccountSleep.cs, GPL-3.0)
// その元は https://github.com/waffle-ful/Aeterna-End-K-not (Patches/CalamityMenu/VanillaSuppressor.cs・AccountDialogWake.cs, GPL-3.0)
[HarmonyPatch, PatchBundle(PatchBundles.Core)]
internal static class AccountSleep
{
    private static bool asleep;
    private static bool sleptBeforeLogin;
    private static bool loginFailed;
    private static MainMenuManager menu;
    private static GameObject fill;
    private static bool accountLogin;

    [HarmonyPatch(typeof(MainMenuManager), nameof(MainMenuManager.Start)), HarmonyPostfix]
    private static void SleepOnMenu(MainMenuManager __instance)
    {
        if (asleep && !menu) Wake("previous menu gone");
        if (asleep || accountLogin || !Main.SleepAccountMenu.Value) return;
        var eos = EOSManager.Instance;
        if (!eos || eos.loginFlowFinished) return;
        if (!AccountManager.InstanceExists) return;
        var am = AccountManager.Instance;
        if (!am || !am.gameObject.activeSelf) return;
        var f = am.transform.Find("BackgroundFill");
        if (!f) return;
        fill = f.gameObject;
        fill.SetActive(false);
        if (__instance.rightPanelMask) __instance.rightPanelMask.SetActive(true);
        var online = __instance.PlayOnlineButton;
        if (online)
        {
            online.SetButtonEnableState(true);
            var sprite = online.GetComponentInChildren<PlayOnlineButtonSprite>();
            if (sprite) sprite.SetState(true);
        }
        menu = __instance;
        asleep = true;
        sleptBeforeLogin = true;
        Logger.Info("asleep until the menu finishes starting up", "AccountSleep");
    }

    [HarmonyPatch(typeof(MainMenuManager), nameof(MainMenuManager.LateUpdate)), HarmonyPostfix]
    private static void WatchStartup(MainMenuManager __instance)
    {
        if (asleep && fill && fill.activeSelf) fill.SetActive(false);
        if (!sleptBeforeLogin || !__instance.finishStartup) return;
        sleptBeforeLogin = false;
        if (asleep && __instance == menu) Wake("startup finished");
    }

    internal static void WakeForAccountLogin()
    {
        accountLogin = true;
        Wake("account login");
    }

    private static void Wake(string why)
    {
        if (!asleep) return;
        asleep = false;
        menu = null;
        var f = fill;
        fill = null;
        try
        {
            if (!AccountManager.InstanceExists) return;
            var eos = EOSManager.Instance;
            if (f && why != "startup finished" && eos && !eos.loginFlowFinished && !loginFailed) f.SetActive(true);
            Logger.Info($"woken ({why})", "AccountSleep");
        }
        catch (System.Exception e) { Logger.Warn($"wake failed: {e.Message}", "AccountSleep"); }
    }

    [HarmonyPatch(typeof(EOSManager), nameof(EOSManager.RunLogin)), HarmonyPostfix]
    private static void RunLoginOutsideMenu(EOSManager __instance, ref Il2CppSystem.Collections.IEnumerator __result)
    {
        var state = new LoginRun();
        __instance.StartCoroutine(DriveLogin(__result, state).WrapToIl2Cpp());
        __result = WaitLogin(state).WrapToIl2Cpp();
    }

    private sealed class LoginRun { public bool Done; }

    private static System.Collections.IEnumerator DriveLogin(Il2CppSystem.Collections.IEnumerator original, LoginRun state)
    {
        try
        {
            while (original.MoveNext()) yield return original.Current;
        }
        finally { state.Done = true; }
    }

    private static System.Collections.IEnumerator WaitLogin(LoginRun state)
    {
        while (!state.Done) yield return null;
    }

    [HarmonyPatch(typeof(EOSManager), nameof(EOSManager.BeginFinalPartsOfLoginFlow)), HarmonyPrefix]
    private static bool MenuGoneLoginFinish(EOSManager __instance)
    {
        if (Object.FindObjectOfType<MainMenuManager>()) return true;
        sleptBeforeLogin = false;
        Wake("menu gone");
        Logger.Info("menu gone before login finished, continuing without it", "AccountSleep");
        __instance.StartCoroutine(__instance.WaitForStorageToSave());
        return false;
    }

    [HarmonyPatch(typeof(StoreMenu), nameof(StoreMenu.Initialize)), HarmonyPrefix]
    private static bool StoreGoneGuard(StoreMenu __instance)
    {
        if (__instance && Object.FindObjectOfType<MainMenuManager>()) return true;
        var eos = EOSManager.Instance;
        if (__instance && (!eos || eos.loginFlowFinished)) return true;
        if (__instance) Object.Destroy(__instance.gameObject);
        Logger.Info("store gone before login finished, skipped its setup", "AccountSleep");
        return false;
    }

    [HarmonyPatch(typeof(HttpMatchmakerManager), nameof(HttpMatchmakerManager.CoRefreshTokenInternal)), HarmonyPostfix]
    private static void HoldTokenRefresh(ref Il2CppSystem.Collections.IEnumerator __result)
    {
        if (LoginSettled()) return;
        __result = WaitForLogin(__result).WrapToIl2Cpp();
    }

    private static System.Collections.IEnumerator WaitForLogin(Il2CppSystem.Collections.IEnumerator original)
    {
        float start = Time.realtimeSinceStartup;
        Logger.Info("token refresh held until login finishes", "AccountSleep");
        while (!LoginSettled()) yield return null;
        Logger.Info($"token refresh resumed after {Time.realtimeSinceStartup - start:F1}s", "AccountSleep");
        while (original.MoveNext()) yield return original.Current;
    }

    private static bool LoginSettled()
    {
        if (loginFailed) return true;
        var eos = EOSManager.Instance;
        return !eos || eos.loginFlowFinished;
    }

    [HarmonyPatch(typeof(MainMenuManager), nameof(MainMenuManager.OpenAccountMenu)), HarmonyPrefix]
    private static void OpenAccountMenu() => Wake("my account");

    [HarmonyPatch]
    private static class DialogPatches
    {
        [HarmonyPatch(typeof(AccountManager), nameof(AccountManager.SignInFail))]
        [HarmonyPatch(typeof(AccountManager), nameof(AccountManager.SignInSuccess))]
        [HarmonyPatch(typeof(AccountManager), nameof(AccountManager.PlatformSignInFail))]
        [HarmonyPatch(typeof(AccountManager), nameof(AccountManager.ShowAgeGate))]
        [HarmonyPatch(typeof(AccountManager), nameof(AccountManager.ShowPermissionsRequestForm))]
        [HarmonyPatch(typeof(AccountManager), nameof(AccountManager.ShowGuardianEmailSentConfirm))]
        [HarmonyPatch(typeof(AccountManager), nameof(AccountManager.EditGuardianEmail))]
        [HarmonyPatch(typeof(AccountManager), nameof(AccountManager.UpdateMissingGuardianEmail))]
        [HarmonyPatch(typeof(SignInScreen), nameof(SignInScreen.Open))]
        [HarmonyPatch(typeof(PrivacyPolicyScreen), nameof(PrivacyPolicyScreen.Show))]
        [HarmonyPrefix]
        public static void Prefix()
        {
            if (asleep) Wake("account dialog");
        }
    }

    [HarmonyPatch]
    private static class SignInFailPatches
    {
        [HarmonyPatch(typeof(AccountManager), nameof(AccountManager.SignInFail))]
        [HarmonyPatch(typeof(AccountManager), nameof(AccountManager.PlatformSignInFail))]
        [HarmonyPrefix]
        public static void Prefix()
        {
            loginFailed = true;
            sleptBeforeLogin = false;
        }
    }
}
