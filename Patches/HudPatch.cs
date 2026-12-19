using System;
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

    public static bool ShowDebugText = false;
    public static int LastCallNotifyRolesPerSecond = 0;
    public static int NowCallNotifyRolesCount = 0;
    public static int LastSetNameDesyncCount = 0;
    public static int LastFPS = 0;
    public static int NowFrameCount = 0;
    public static float FrameRateTimer = 0.0f;
    public static TextMeshPro LowerInfoText;

    [HarmonyPatch(nameof(HudManager.Start)), HarmonyPostfix]
    public static void StartPostfix(HudManager __instance)
    {
        CreateOptionShower(__instance);
        optionShowerText.transform.position = new Vector3(OptionShowerLeft(Vector3.zero), 2.85f, 1f);
    }

    /// <summary>TOHL が休んでいる間に HudManager が作られた時に、戻ってから作る。</summary>
    public static void EnsureOptionShower(HudManager hud)
    {
        if (optionShowerText != null) return;
        CreateOptionShower(hud);
        // HUD はカメラと一緒に動き、この時のカメラは原点にいない。Start の時と同じ見た目の位置になるよう HUD からの相対で置く
        var hudPos = hud.transform.position;
        optionShowerText.transform.position = new Vector3(OptionShowerLeft(hudPos), hudPos.y + 2.85f, 1f);
    }

    // 設定の一覧の左端。文の枠の左端を置き場所に合わせ (CreateOptionShower で pivot の x を 0 に)、画面の左の端から少し内へ置く。
    // 決まった座標に置くと、枠の幅と画面の縦横比によっては先頭の字が画面の外へ切れる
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
        //壁抜け
        if (Input.GetKeyDown(KeyCode.LeftControl))
        {
            if ((!AmongUsClient.Instance.IsGameStarted || !GameStates.IsOnlineGame)
                && player.CanMove)
            {
                player.Collider.offset = new Vector2(0f, 127f);
            }
        }
        //壁抜け解除
        if (player.Collider.offset.y == 127f)
        {
            if (!Input.GetKey(KeyCode.LeftControl) || (AmongUsClient.Instance.IsGameStarted && GameStates.IsOnlineGame))
            {
                player.Collider.offset = new Vector2(0f, -0.3636f);
            }
        }
        UpdateOptionShower();
        //ゲーム中でなければ以下は実行されない
        if (!AmongUsClient.Instance.IsGameStarted)
        {
            // 試合で書き換えたペットのボタンの字を、ロビーでは本編の字へ戻す
            RoleHud.ApplyPetLabel(__instance, null);
            return;
        }
        Modules.Net.ModClientSync.TickHud();
        UpdateInGame(__instance, player, TaskTextPrefix);
    }

    /// <summary>ロビーの左上の設定の一覧 (ホストと、同じ版の TOHL のホストの部屋にいる客)</summary>
    public static void UpdateOptionShower()
    {
        if (optionShowerText == null) return;
        if (GameStates.IsLobby && !GameStates.IsFreePlay && !GameSettingMenu.Instance && !OptionShower.Hidden)
        {
            optionShowerText.gameObject.SetActive(true);

            string optionText = OptionShower.GetText();
            if (AmongUsClient.Instance.AmHost && Main.NormalOptions != null)
            {
                bool crewZero = Main.NormalOptions.CrewLightMod <= 0f;
                bool impZero = Main.NormalOptions.ImpostorLightMod <= 0f;
                if (crewZero || impZero)
                {
                    var warnParts = new System.Collections.Generic.List<string>();
                    if (crewZero) warnParts.Add("クルービジョン");
                    if (impZero) warnParts.Add("インポスタービジョン");
                    string warn = Utils.ColorString(Color.red, $" {string.Join(" / ", warnParts)} が 0 に設定されています");
                    optionText = warn + "\n" + optionText;
                }
            }
            // 中身が変わった時だけ書き込む (毎フレーム同じ長文をゲーム側へ写していた)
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
        // 死亡・追放・開始の時は呼ぶ側が数え直すので、ここは取りこぼし (役職の入れ替わりなど) を拾うだけ。毎フレームは要らない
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
                // 同じ版の TOHL の客へ送る物と同じ組み立て (RoleHud) を使う
                var hud = RoleHud.Build(player, remote: false);
                if (roleClass != null)
                {
                    SetButtonText(__instance.KillButton, hud.KillLabel ?? GetString(StringNames.KillLabel));
                    if (roleClass.HasAbility)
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

                //バウンティハンターのターゲットテキスト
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

                // 組み立ててから 1 回だけ書く (以前は書いては読み戻すのを毎フレーム 3 回していた)
                string lowerText = VentEnterTask.GetLowerText(player, isForMeeting: GameStates.IsMeeting, isForHud: true) ?? "";
                if (lowerText != "") lowerText += "\n";
                lowerText += roleClass?.GetLowerText(player, isForMeeting: GameStates.IsMeeting, isForHud: true) ?? "";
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
        // プラクティスのボタンは本編のまま (TOHL の役職を付けずに、本編の役職だけを選んで試すこともある)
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
            if (player.GetRoleClass() is IKiller killer && killer.CanUseSabotageButton())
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
    // タスク表示の文章が更新・適用された後に実行される
    public static void Postfix(TaskPanelBehaviour __instance)
    {
        if (GameStates.IsLobbyRoom) return;
        if (!GameStates.IsModHost) return;
        PrependRoleInfo(__instance);

        // RepairSenderの表示
        if (RepairSender.enabled && AmongUsClient.Instance.NetworkMode != NetworkModes.OnlineGame)
        {
            __instance.taskText.text = RepairSender.GetText();
        }
    }

    /// <summary>タスクの欄の頭に、自分の役職の名前と説明を足す</summary>
    public static void PrependRoleInfo(TaskPanelBehaviour __instance)
    {
        PlayerControl player = PlayerControl.LocalPlayer;
        if (player == null || PlayerState.GetByPlayerId(player.PlayerId) == null) return;

        // 役職説明表示
        if (!player.GetCustomRole().IsVanilla())
        {
            var RoleWithInfo = $"{RoleText.GetRoleNameText(player.PlayerId, showSubRole: false)}:\r\n";
            RoleWithInfo += player.GetRoleInfo();
            __instance.taskText.text = Utils.ColorString(player.GetRoleColor(true), RoleWithInfo) + "\n" + __instance.taskText.text;
        }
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
            // 本編の CoSetRole は戻り値をそのまま StartCoroutine に渡すので、null だと例外でその先が止まる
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
            //SystemType入力中
            SystemType *= 10;
            SystemType += num;
        }
        else
        {
            //Amount入力中
            amount *= 10;
            amount += num;
        }
    }
    public static void InputEnter()
    {
        if (!TypingAmount)
        {
            //SystemType入力中
            TypingAmount = true;
        }
        else
        {
            //Amount入力中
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