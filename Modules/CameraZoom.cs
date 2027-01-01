using AmongUs.GameOptions;
using TownOfHostL.Roles.Core;
using UnityEngine;

namespace TownOfHostL.Modules;

public static class CameraZoom
{
    private const float Min = 1f / 6f, Max = 8f, TapSeconds = 0.25f;

    private static OptionItem allow, inLobby, whenAlive, whenDead, asGM;

    private static float strength = 2f, shown = 1f, pressedAt;
    private static bool holding, locked, active;

    private static Camera shadowCamera;
    private static Vector3 shadowScale;
    private static float shadowSize;

    public static void SetupCustomOption()
    {
        allow = Toggle("ZoomAllow", true).SetColor(new Color32(143, 220, 255, 255)).SetAnyMode();
        inLobby = Toggle("ZoomInLobby", true).SetParent(allow);
        whenAlive = Toggle("ZoomWhenAlive", false).SetParent(allow);
        whenDead = Toggle("ZoomWhenDead", true).SetParent(allow);
        asGM = Toggle("ZoomAsGM", true).SetParent(allow);
    }

    private static OptionItem Toggle(string name, bool on)
        => StringOptionItem.Create(name, new string[] { "ColoredOff", "ColoredOn" }, on ? 1 : 0, TabGroup.ModMainSettings, false).SetGameMode(CustomGameMode.All);

    public static bool Allowed
    {
        get
        {
            var me = PlayerControl.LocalPlayer;
            if (!me) return false;
            if (GameStates.IsFreePlay || allow == null) return true;
            if (!allow.GetBool()) return false;
            if (GameStates.IsLobby) return inLobby.GetBool();
            if (me.Is(CustomRoles.GM)) return asGM.GetBool();
            return me.IsAlive() ? whenAlive.GetBool() : whenDead.GetBool();
        }
    }

    private static bool Blocked
        => !Application.isFocused || ChatInput.IsTyping || SettingsUI.TextField.Typing || SettingsSearchBox.IsTyping || RoleDictionary.IsOpen
            || ReportWindow.IsOpen || LookLayout.Editing || HostPanel.IsOpen || ModHotkeys.Recording != null;

    private static bool CanZoom
        => (GameStates.IsShip || GameStates.IsLobby) && Allowed && !MeetingHud.Instance && !ExileController.Instance
            && !Minigame.Instance && !HudManager.Instance.IsIntroDisplayed;

    public static bool Tick()
    {
        var cam = Camera.main;
        if (!cam) return false;
        if (!CanZoom)
        {
            holding = locked = false;
            if (active) End(cam);
            return false;
        }

        if (!Blocked && ModHotkeys.Zoom.Down())
        {
            if (locked) locked = false;
            else
            {
                holding = true;
                pressedAt = Time.unscaledTime;
            }
        }
        if (holding && !ModHotkeys.Zoom.IsHeld())
        {
            holding = false;
            locked = Time.unscaledTime - pressedAt < TapSeconds;
        }

        bool on = holding || locked;
        if (!active)
        {
            if (!on) return false;
            active = true;
            shown = 1f;
        }
        if (on && !Blocked && Input.mouseScrollDelta.y is var wheel && wheel != 0f)
            strength = Mathf.Clamp(strength * Mathf.Pow(1.15f, Mathf.Clamp(wheel, -3f, 3f)), Min, Max);

        float want = on ? strength : 1f;
        shown = Mathf.Lerp(shown, want, 1f - Mathf.Exp(-10f * Time.unscaledDeltaTime));
        if (Mathf.Abs(shown - want) < 0.005f) shown = want;
        if (!on && shown == 1f)
        {
            End(cam);
            return true;
        }
        float half = cam.orthographicSize / shown, wide = half * cam.aspect;
        cam.projectionMatrix = Ortho(wide, half, cam.nearClipPlane, cam.farClipPlane);
        FitShadow(Mathf.Max(1f, 1f / shown));
        return true;
    }

    // Matrix4x4.Ortho は Android の本編に無い
    private static Matrix4x4 Ortho(float wide, float half, float near, float far)
    {
        Matrix4x4 m = default;
        m.m00 = 1f / wide;
        m.m11 = 1f / half;
        m.m22 = -2f / (far - near);
        m.m23 = -(far + near) / (far - near);
        m.m33 = 1f;
        return m;
    }

    private static void FitShadow(float scale)
    {
        var quad = HudManager.Instance.ShadowQuad;
        if (!quad) return;
        if (!shadowCamera)
        {
            var found = Object.FindObjectOfType<ShadowCamera>();
            shadowCamera = found ? found.GetComponent<Camera>() : null;
            if (!shadowCamera) return;
            shadowSize = shadowCamera.orthographicSize;
            shadowScale = quad.transform.localScale;
        }
        shadowCamera.orthographicSize = shadowSize * scale;
        quad.transform.localScale = new Vector3(shadowScale.x * scale, shadowScale.y * scale, shadowScale.z);
    }

    private static void End(Camera cam)
    {
        active = false;
        FitShadow(1f);
        shadowCamera = null;
        cam.ResetProjectionMatrix();
    }
}
