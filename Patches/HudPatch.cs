using System;
using System.Linq;
using BepInEx.Unity.IL2CPP.Utils.Collections;
using HarmonyLib;
using UnityEngine;

using TownOfHostL.Roles.Core;
using TownOfHostL.Roles.Core.Interfaces;
using static TownOfHostL.Translator;
using TMPro;
using TownOfHostL.Templates;
using TownOfHostL.Modules;

using TownOfHostL.Core.Modes;

namespace TownOfHostL;

[HarmonyPatch(typeof(HudManager))]
[PatchBundle(PatchBundles.Standard)]
class HudManagerPatch
{
    static TextMeshPro optionShowerText;
    static string lastOptionText;
    static void SetButtonText(ActionButton button, string text) => RoleHud.SetButtonText(button, text);

    public static int NowCallNotifyRolesCount = 0;
    public static int LastSetNameDesyncCount = 0;
    public static TextMeshPro LowerInfoText;

    [HarmonyPatch(nameof(HudManager.Start)), HarmonyPostfix]
    public static void StartPostfix(HudManager __instance)
    {
        CreateOptionShower(__instance);
        optionShowerText.transform.position = new Vector3(OptionShowerLeft(Vector3.zero), 2.85f, 1f);
    }

    public static void EnsureOptionShower(HudManager hud)
    {
        if (optionShowerText != null) return;
        CreateOptionShower(hud);
        var hudPos = hud.transform.position;
        optionShowerText.transform.position = new Vector3(OptionShowerLeft(hudPos), hudPos.y + 2.85f, 1f);
    }

    static float OptionShowerLeft(Vector3 hudPos)
    {
        var cam = Camera.main;
        float halfWidth = cam != null && cam.orthographic ? cam.orthographicSize * cam.aspect : 3f * 16f / 9f;
        return hudPos.x - halfWidth + 0.15f;
    }

    private static void CreateOptionShower(HudManager __instance)
    {
        optionShowerText = TMPTemplate.Create(
            "OptionShowerText",
            "",
            fontSize: 0.5f,
            alignment: TextAlignmentOptions.TopLeft,
            setActive: false,
            parent: __instance.transform);
        var rect = optionShowerText.rectTransform;
        rect.pivot = new Vector2(0f, rect.pivot.y);
        lastOptionText = null;
    }
    static float nextAliveCountAt;
    [HarmonyPatch(nameof(HudManager.Update)), HarmonyPostfix]
    public static void UpdatePostfix(HudManager __instance)
    {
        if (!GameStates.IsModHost) return;
        LobbyPreJit.Tick();
        var player = PlayerControl.LocalPlayer;
        if (player == null) return;
        var TaskTextPrefix = "";
        LobbyTick(player);
        if (!AmongUsClient.Instance.IsGameStarted)
        {
            RoleHud.ApplyPetLabel(__instance, null);
            TriggerButton.Hide();
            return;
        }
        Modules.Net.ModClientSync.TickHud();
        UpdateInGame(__instance, player, TaskTextPrefix);
    }

    internal static void LobbyTick(PlayerControl player)
    {
        if (Input.GetKeyDown(KeyCode.LeftControl))
        {
            if ((!AmongUsClient.Instance.IsGameStarted || !GameStates.IsOnlineGame)
                && player.CanMove)
            {
                player.Collider.offset = new Vector2(0f, 127f);
            }
        }
        if (player.Collider.offset.y == 127f)
        {
            if (!Input.GetKey(KeyCode.LeftControl) || (AmongUsClient.Instance.IsGameStarted && GameStates.IsOnlineGame))
            {
                player.Collider.offset = new Vector2(0f, -0.3636f);
            }
        }
        UpdateOptionShower();
    }

    public static void UpdateOptionShower()
    {
        if (optionShowerText == null) return;
        if (GameStates.IsLobby && !GameStates.IsFreePlay && !GameSettingMenu.Instance && !OptionShower.Hidden)
        {
            optionShowerText.gameObject.SetActive(true);

            string optionText = OptionShower.GetText();
            if (AmongUsClient.Instance.AmHost && GameOptionsManager.Instance?.CurrentGameOptions is { } room)
            {
                bool crewZero = room.TryGetFloat(AmongUs.GameOptions.FloatOptionNames.CrewLightMod, out var crewVision) && crewVision <= 0f;
                bool impZero = room.TryGetFloat(AmongUs.GameOptions.FloatOptionNames.ImpostorLightMod, out var impVision) && impVision <= 0f;
                if (crewZero || impZero)
                {
                    var warnParts = new System.Collections.Generic.List<string>();
                    if (crewZero) warnParts.Add("クルービジョン");
                    if (impZero) warnParts.Add("インポスタービジョン");
                    string warn = Utils.ColorString(Color.red, $" {string.Join(" / ", warnParts)} が 0 に設定されています");
                    optionText = warn + "\n" + optionText;
                }
            }
            if (!ReferenceEquals(optionText, lastOptionText) && !string.Equals(optionText, lastOptionText, StringComparison.Ordinal))
            {
                lastOptionText = optionText;
                optionShowerText.text = optionText;
                optionShowerText.fontSizeMin =
                optionShowerText.fontSizeMax = (TranslationController.Instance.currentLanguage.languageID == SupportedLangs.Japanese || Main.ForceJapanese.Value) ? 1.05f : 1.2f;
            }
        }
        else
        { optionShowerText.gameObject.SetActive(false); }
    }

    public static void HideOptionShower()
    {
        if (optionShowerText != null) optionShowerText.gameObject.SetActive(false);
        lastOptionText = null;
    }

    private static void UpdateInGame(HudManager __instance, PlayerControl player, string TaskTextPrefix)
    {
        if (Time.time >= nextAliveCountAt)
        {
            nextAliveCountAt = Time.time + 0.25f;
            Utils.CountAlivePlayers();
        }

        if (SetHudActivePatch.IsActive)
        {
            if (player.IsAlive())
            {
                var roleClass = player.GetRoleClass();
                var hud = RoleHud.Build(player, remote: false);
                if (roleClass != null)
                {
                    SetButtonText(__instance.KillButton, hud.KillLabel ?? GetString(StringNames.KillLabel));
                    if (player.AbilityRole().HasAbility)
                    {
                        SetButtonText(__instance.AbilityButton, hud.AbilityLabel);
                        __instance.AbilityButton.ToggleVisible(!hud.HideAbility && GameStates.IsInTask);
                    }
                }
                if (player.GetCustomRole().IsCCCatRoles())
                {
                    __instance.AbilityButton.ToggleVisible(!hud.HideAbility && GameStates.IsInTask);
                }
                RoleHud.ApplyUses(__instance, hud);
                RoleHud.ApplyPetLabel(__instance, hud.PetLabel);
                TriggerButton.Apply(__instance, hud);

                if (LowerInfoText == null)
                {
                    LowerInfoText = UnityEngine.Object.Instantiate(__instance.KillButton.buttonLabelText);
                    LowerInfoText.transform.parent = __instance.transform;
                    LowerInfoText.transform.localPosition = new Vector3(0, -2f, 0);
                    LowerInfoText.alignment = TMPro.TextAlignmentOptions.Center;
                    LowerInfoText.overflowMode = TMPro.TextOverflowModes.Overflow;
                    LowerInfoText.enableWordWrapping = false;
                    LowerInfoText.color = Palette.EnabledColor;
                    LowerInfoText.fontSizeMin = 2.0f;
                    LowerInfoText.fontSizeMax = 2.0f;
                }

                string lowerText = VentEnterTask.GetLowerText(player, isForMeeting: GameStates.IsMeeting, isForHud: true) ?? "";
                if (lowerText == "") lowerText = Modules.IntroRolePage.HudWaitText;
                if (lowerText != "") lowerText += "\n";
                lowerText += roleClass?.GetLowerText(player, isForMeeting: GameStates.IsMeeting, isForHud: true) ?? "";
                if (player.Extra()?.GetLowerText(player, isForMeeting: GameStates.IsMeeting, isForHud: true) is { Length: > 0 } secondText) lowerText += (lowerText.Length > 0 && !lowerText.EndsWith('\n') ? "\n" : "") + secondText;
                lowerText = Modules.GavelAbility.Swap(player, lowerText, GameStates.IsMeeting);
                TextWriteCache.SetText(LowerInfoText, lowerText);
                LowerInfoText.enabled = lowerText != "";

                if (!AmongUsClient.Instance.IsGameStarted && AmongUsClient.Instance.NetworkMode != NetworkModes.FreePlay)
                {
                    LowerInfoText.enabled = false;
                }

                if (player.HasKillButtonOnScreen())
                {
                    __instance.KillButton.ToggleVisible(player.IsAlive() && GameStates.IsInTask);
                    player.Data.Role.CanUseKillButton = true;
                }
                else
                {
                    __instance.KillButton.SetDisabled();
                    __instance.KillButton.ToggleVisible(false);
                }
                if (player.GetCustomRole().HasRoleFlag(RoleFlags.FakeTasksLabel) && (!player.Is(CustomRoles.Jester) || TownOfHostL.Roles.Neutral.Jester.TasksAreFake))
                    TaskTextPrefix += GetString(StringNames.FakeTasks);

                bool CanUseVent = player.CanUseImpostorVentButton();
                __instance.ImpostorVentButton.ToggleVisible(CanUseVent);
                player.Data.Role.CanVent = CanUseVent;
            }
            else
            {
                TriggerButton.Hide();
                RoleHud.ClearUses();
                RoleHud.ApplyPetLabel(__instance, null);
                __instance.ReportButton.Hide();
                __instance.ImpostorVentButton.Hide();
                __instance.KillButton.Hide();
                __instance.AbilityButton.Show();
                SetButtonText(__instance.AbilityButton, GetString(StringNames.HauntAbilityName));
            }
        }

        if (Input.GetKeyDown(KeyCode.Y) && AmongUsClient.Instance.NetworkMode == NetworkModes.FreePlay)
        {
            __instance.ToggleMapVisible(new MapOptions()
            {
                Mode = MapOptions.Modes.Sabotage,
                AllowMovementWhileMapOpen = true
            });
            if (player.AmOwner)
            {
                player.MyPhysics.inputHandler.enabled = true;
                ConsoleJoystick.SetMode_Task();
            }
        }

        if (AmongUsClient.Instance.NetworkMode == NetworkModes.OnlineGame) RepairSender.enabled = false;
        if (Input.GetKeyDown(KeyCode.RightShift) && AmongUsClient.Instance.NetworkMode != NetworkModes.OnlineGame)
        {
            RepairSender.enabled = !RepairSender.enabled;
            RepairSender.Reset();
        }
        if (RepairSender.enabled && AmongUsClient.Instance.NetworkMode != NetworkModes.OnlineGame)
        {
            if (Input.GetKeyDown(KeyCode.Alpha0)) RepairSender.Input(0);
            if (Input.GetKeyDown(KeyCode.Alpha1)) RepairSender.Input(1);
            if (Input.GetKeyDown(KeyCode.Alpha2)) RepairSender.Input(2);
            if (Input.GetKeyDown(KeyCode.Alpha3)) RepairSender.Input(3);
            if (Input.GetKeyDown(KeyCode.Alpha4)) RepairSender.Input(4);
            if (Input.GetKeyDown(KeyCode.Alpha5)) RepairSender.Input(5);
            if (Input.GetKeyDown(KeyCode.Alpha6)) RepairSender.Input(6);
            if (Input.GetKeyDown(KeyCode.Alpha7)) RepairSender.Input(7);
            if (Input.GetKeyDown(KeyCode.Alpha8)) RepairSender.Input(8);
            if (Input.GetKeyDown(KeyCode.Alpha9)) RepairSender.Input(9);
            if (Input.GetKeyDown(KeyCode.Return)) RepairSender.InputEnter();
        }
    }

    [HarmonyPatch(typeof(PlayerControl), nameof(PlayerControl.ToggleHighlight))]
    [PatchBundle(PatchBundles.Standard)]
    class ToggleHighlightPatch
    {
        public static void Postfix(PlayerControl __instance, [HarmonyArgument(0)] bool active, [HarmonyArgument(1)] RoleTeamTypes team)
        {
            var player = PlayerControl.LocalPlayer;
            if (!GameStates.IsInTask) return;

            if (player.HasKillButtonOnScreen())
            {
                ((Renderer)__instance.cosmetics.currentBodySprite.BodySprite).material.SetColor("_OutlineColor", Utils.GetRoleColor(player.GetCustomRole()));
            }
        }
    }
}
[HarmonyPatch(typeof(Vent), nameof(Vent.SetOutline))]
[PatchBundle(PatchBundles.Standard)]
class SetVentOutlinePatch
{
    public static void Postfix(Vent __instance, [HarmonyArgument(1)] ref bool mainTarget)
    {
        var player = PlayerControl.LocalPlayer;
        Color color = PlayerControl.LocalPlayer.GetRoleColor(true);
        ((Renderer)__instance.myRend).material.SetColor("_OutlineColor", color);
        ((Renderer)__instance.myRend).material.SetColor("_AddColor", mainTarget ? color : Color.clear);
    }
}
[HarmonyPatch(typeof(HudManager), nameof(HudManager.SetHudActive), new Type[] { typeof(PlayerControl), typeof(RoleBehaviour), typeof(bool) })]
[PatchBundle(PatchBundles.Standard)]
class SetHudActivePatch
{
    public static bool IsActive = false;
    public static void Postfix(HudManager __instance, [HarmonyArgument(2)] bool isActive)
    {
        __instance.ReportButton.ToggleVisible(!GameStates.IsLobbyRoom && isActive);
        if (!GameStates.IsModHost) return;
        IsActive = isActive;
        if (GameStates.IsLobby) return;
        if (!isActive) return;

        var player = PlayerControl.LocalPlayer;
        __instance.KillButton.ToggleVisible(player.HasKillButtonOnScreen());
        __instance.ImpostorVentButton.ToggleVisible(player.CanUseImpostorVentButton());
        __instance.SabotageButton.ToggleVisible(player.CanUseSabotageButton());
    }
}
[HarmonyPatch(typeof(MapBehaviour), nameof(MapBehaviour.Show))]
[PatchBundle(PatchBundles.Standard)]
class MapBehaviourShowPatch
{
    public static void Prefix(MapBehaviour __instance, ref MapOptions opts)
    {
        if (GameStates.IsMeeting) return;

        if (opts.Mode is MapOptions.Modes.Normal or MapOptions.Modes.Sabotage)
        {
            var player = PlayerControl.LocalPlayer;
            if (player.RoleAs<IKiller>() is IKiller killer && killer.CanUseSabotageButton())
                opts.Mode = MapOptions.Modes.Sabotage;
            else
                opts.Mode = MapOptions.Modes.Normal;
        }
    }
}
[HarmonyPatch(typeof(TaskPanelBehaviour), nameof(TaskPanelBehaviour.SetTaskText))]
[PatchBundle(PatchBundles.Standard)]
class TaskPanelBehaviourPatch
{
    public static void Postfix(TaskPanelBehaviour __instance)
    {
        if (GameStates.IsLobbyRoom) return;
        if (!GameStates.IsModHost) return;
        PrependRoleInfo(__instance);

        if (RepairSender.enabled && AmongUsClient.Instance.NetworkMode != NetworkModes.OnlineGame)
        {
            __instance.taskText.text = RepairSender.GetText();
        }
    }

    public static void PrependRoleInfo(TaskPanelBehaviour __instance)
    {
        PlayerControl player = PlayerControl.LocalPlayer;
        if (player == null || PlayerState.GetByPlayerId(player.PlayerId) == null) return;

        if (!player.GetCustomRole().IsVanilla())
        {
            var RoleWithInfo = $"{RoleText.GetRoleNameText(player.PlayerId, showSubRole: false)}:\r\n";
            RoleWithInfo += player.GetRoleInfo();
            __instance.taskText.text = Utils.ColorString(player.GetRoleColor(true), RoleWithInfo) + "\n" + WithoutFakeHeader(player, __instance.taskText.text);
        }
    }

    private static string WithoutFakeHeader(PlayerControl player, string text)
    {
        if (player.GetCustomRole().GetRoleInfo()?.IsDesyncImpostor != true || !Utils.HasTasks(player.Data, false)) return text;
        string kill = GetString(StringNames.ImpostorTask), fake = GetString(StringNames.FakeTasks);
        return string.Join("\n", text.Split('\n').Where(line => !line.Contains(kill) && !line.Contains(fake)));
    }
}
[HarmonyPatch(typeof(HudManager), nameof(HudManager.CoShowIntro))]
[PatchBundle(PatchBundles.Standard)]
class HudManagerCoShowIntroPatch
{
    public static bool Cancel = true;
    public static bool Prefix(HudManager __instance, ref Il2CppSystem.Collections.IEnumerator __result)
    {
        if (AmongUsClient.Instance.AmHost
            && ModeCatalog.Current.UsesStandardRoles
            && Cancel)
        {
            Logger.Warn("イントロの表示をキャンセルしました", "CoShowIntro");
            __result = Empty().WrapToIl2Cpp();
            return false;
        }

        Cancel = true;
        return true;
    }
    private static System.Collections.IEnumerator Empty()
    {
        yield break;
    }
}
class RepairSender
{
    public static bool enabled = false;
    public static bool TypingAmount = false;

    public static int SystemType;
    public static byte amount;

    public static void Input(byte num)
    {
        if (!TypingAmount)
        {
            SystemType *= 10;
            SystemType += num;
        }
        else
        {
            amount *= 10;
            amount += num;
        }
    }
    public static void InputEnter()
    {
        if (!TypingAmount)
        {
            TypingAmount = true;
        }
        else
        {
            Send();
        }
    }
    public static void Send()
    {
        ShipStatus.Instance.RpcUpdateSystem((SystemTypes)SystemType, amount);
        Reset();
    }
    public static void Reset()
    {
        TypingAmount = false;
        SystemType = 0;
        amount = 0;
    }
    public static string GetText()
    {
        return SystemType.ToString() + "(" + ((SystemTypes)SystemType).ToString() + ")\r\n" + amount;
    }
}