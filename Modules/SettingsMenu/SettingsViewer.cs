using System;
using HarmonyLib;
using TownOfHostL.Core.Modes;
using TownOfHostL.Modules;
using TownOfHostL.Modules.Net;
using UnityEngine;
using static TownOfHostL.Translator;
using RemoteSettings = TownOfHostL.Modules.Net.RemoteSettings;

namespace TownOfHostL.SettingsUI;

/// <summary>部屋の情報の「見る」で、設定画面をそのままの見た目 (L・hamo・K) で開く。変える事はできない</summary>
internal static class SettingsViewer
{
    private static GameSettingMenu menu;
    private static bool opening;
    private static IntPtr hostButton, clientButton;

    public static bool On => opening || (object)menu != null && menu;

    private static bool Hidden => !AmongUsClient.Instance.AmHost && !RemoteSettings.Allowed && Options.HideGameSettings.GetBool();

    private static bool CanView
    {
        get
        {
            var client = AmongUsClient.Instance;
            if (!client || !LobbyBehaviour.Instance || GameStates.InMatch || !PlayerControl.LocalPlayer) return false;
            return client.AmHost || ModClientSync.IsLinked && OptionItem.HasRemoteValues;
        }
    }

    public static bool Open()
    {
        if (!CanView || GameSettingMenu.Instance || !GameStartManager.InstanceExists) return false;
        if (Hidden)
        {
            Logger.SendInGame(GetString("Message.HideGameSettings"));
            return true;
        }
        var gsm = GameStartManager.Instance;
        if (!AmongUsClient.Instance.AmHost) TownOfHostL.Core.VanillaHideAndSeek.AddClientBundle(PatchBundles.Settings);
        PlayerControl.LocalPlayer.NetTransform.Halt();
        opening = true;
        try
        {
            var made = UnityEngine.Object.Instantiate(gsm.PlayerOptionsMenu, Camera.main.transform);
            made.transform.localPosition = gsm.GameOptionsPosition;
            menu = made.GetComponent<GameSettingMenu>();
        }
        finally { opening = false; }
        if (gsm.LobbyInfoPane) gsm.LobbyInfoPane.DeactivatePane();
        return true;
    }

    private static void Hook(PassiveButton button, ref IntPtr hooked)
    {
        if (!button || hooked == button.Pointer) return;
        hooked = button.Pointer;
        var vanilla = button.OnClick;
        button.OnClick = new();
        button.OnClick.AddListener((Action)(() => { if (!Open()) vanilla.Invoke(); }));
    }

    private static void Tick()
    {
        if (On && (!CanView || Hidden)) GameSettingMenuPatch.ForceClose(menu);
        if (!GameStartManager.InstanceExists) return;
        var gsm = GameStartManager.Instance;
        Hook(gsm.HostViewButton, ref hostButton);
        Hook(gsm.ClientViewButton, ref clientButton);
    }

    [HarmonyPatch(typeof(ModManager), nameof(ModManager.LateUpdate)), PatchBundle(PatchBundles.Core)]
    private static class DrivePatch
    {
        public static void Postfix()
        {
            try { Tick(); }
            catch (Exception ex) { Logger.Exception(ex, nameof(SettingsViewer)); }
        }
    }
}
