using System.Linq;
using HarmonyLib;
using UnityEngine;
using TownOfHostL.Modules;

namespace TownOfHostL
{
    [TownOfHostL.Core.Modes.PatchBundle(TownOfHostL.Core.Modes.PatchBundles.Core)]
    [HarmonyPatch(typeof(ControllerManager), nameof(ControllerManager.Update))]
    class ControllerLocalKeysPatch
    {
        static readonly (int, int)[] resolutions = { (480, 270), (640, 360), (800, 450), (1024, 576), (1280, 720), (1366, 768), (1600, 900) };
        static int resolutionIndex = 0;
        public static void Postfix()
        {
            LangWatcher.Poll();
            if (!Input.anyKeyDown) return;
            if (SettingsSearchBox.IsTyping || SettingsUI.TextField.Typing || RoleDictionary.Typing || ReportWindow.Typing || ModHotkeys.Recording != null) return;
            RoleDictionary.CheckHotkey();
            if (TownOfHostL.Core.VanillaHideAndSeek.IsClientMode && OptionItem.HasRemoteValues) ControllerManagerUpdatePatch.OptionViewKeys();
            if (Input.GetKeyDown(KeyCode.F11))
            {
                resolutionIndex++;
                if (resolutionIndex >= resolutions.Length) resolutionIndex = 0;
                ResolutionManager.SetResolution(resolutions[resolutionIndex].Item1, resolutions[resolutionIndex].Item2, false);
            }
            if (ControllerManagerUpdatePatch.GetKeysDown(KeyCode.F5, KeyCode.T))
            {
                Logger.Info("Reload Custom Translation File", "KeyCommand");
                LangWatcher.Reload(byKey: true);
            }
            if (ControllerManagerUpdatePatch.GetKeysDown(KeyCode.F5, KeyCode.X))
            {
                Logger.Info("Export Custom Translation File", "KeyCommand");
                Translator.ExportCustomTranslation();
                Logger.SendInGame(Translator.GetString("LangExported"));
            }
            if (ModHotkeys.DumpLog.Down())
            {
                Logger.Info("Dump Logs", "KeyCommand");
                Utils.DumpLog();
            }
            if (ModHotkeys.OpenFolder.Down())
            {
                Utils.OpenDirectory(System.Environment.CurrentDirectory);
            }
            AbilityTrigger.CheckKey();
            if (Modules.Recording.ScreenRecorder.IsSupported)
            {
                if (ModHotkeys.Record.Down()) Modules.Recording.ScreenRecorder.Toggle();
                if (ModHotkeys.SaveReplay.Down()) Modules.Recording.ScreenRecorder.SaveReplay();
            }
        }
    }

    [HarmonyPatch(typeof(ControllerManager), nameof(ControllerManager.Update))]
    [TownOfHostL.Core.Modes.PatchBundle(TownOfHostL.Core.Modes.PatchBundles.Host)]
    class ControllerManagerUpdatePatch
    {
        public static void OptionViewKeys()
        {
            if (GameStates.IsLobby && !ChatInput.IsTyping)
            {
                if (Input.GetKeyDown(KeyCode.Tab))
                {
                    if (Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift)) OptionShower.Hidden = !OptionShower.Hidden;
                    else
                    {
                        OptionShower.Hidden = false;
                        OptionShower.Next();
                    }
                }
                for (var i = 0; i < 9; i++)
                {
                    if (ORGetKeysDown(KeyCode.Alpha1 + i, KeyCode.Keypad1 + i) && OptionShower.pages.Count >= i + 1)
                        OptionShower.currentPage = i;
                }
            }
            if (ModHotkeys.CopySettings.Down() && !GameStates.IsNotJoined)
            {
                Utils.CopyCurrentSettings();
            }
        }

        public static void Postfix(ControllerManager __instance)
        {
            if (!Input.anyKeyDown) return;
            if (SettingsSearchBox.IsTyping || SettingsUI.TextField.Typing || RoleDictionary.Typing || ReportWindow.Typing || ModHotkeys.Recording != null) return;
            bool standard = TownOfHostL.Core.Modes.PatchBundleSet.StandardLive;
            if (standard) OptionViewKeys();
            if (GameStates.IsLobby && !ChatInput.IsTyping)
            {
                if (ModHotkeys.SaveOptionsClipboard.Down())
                {
                    OptionSerializer.SaveToClipboard();
                }
                if (ModHotkeys.SaveOptionsFile.Down())
                {
                    OptionSerializer.SaveToFile();
                }
                if (ModHotkeys.LoadOptionsClipboard.Down())
                {
                    OptionSerializer.LoadFromClipboard();
                }
            }

            if (!AmongUsClient.Instance.AmHost) return;
            if (ModHotkeys.ShowChat.Down() && HudManager.InstanceExists && HudManager.Instance.Chat && !HudManager.Instance.Chat.IsOpenOrOpening)
            {
                HudManager.Instance.Chat.SetVisible(true);
            }
            if (Input.GetKeyDown(KeyCode.LeftShift) && GameStates.IsCountDown && !ChatInput.IsTyping)
            {
                Logger.Info("CountDownTimer set to 0", "KeyCommand");
                GameStartManager.Instance.countDownTimer = 0;
            }
            if (Input.GetKeyDown(KeyCode.C) && GameStates.IsCountDown && !ChatInput.IsTyping)
            {
                Logger.Info("Reset CountDownTimer", "KeyCommand");
                GameStartManager.Instance.ResetStartState();
            }
            if (!standard) return;
            //全員にキルフラッシュ表示する（暗転時修復用）
            if (ModHotkeys.KillFlash.Down())
            {
                if (GameStates.InGame)
                    Main.AllPlayerControls.Do(pc => pc.KillFlash());

            }
            if (ModHotkeys.Abandon.Down() && GameStates.IsInGame && Main.IsSetRoleFinished) 
            {
                Logger.Info("ホストのキー操作で廃村にする", "EndGame");
                CustomWinnerHolder.ResetAndSetWinner(CustomWinner.Draw);
                GameManager.Instance.LogicFlow.CheckEndCriteria();
            }
            if (ModHotkeys.EndMeeting.Down() && GameStates.IsMeeting)
            {
                MeetingHud.Instance.RpcClose();
            }
            if (ModHotkeys.ShowSettingsHelp.Down())
            {
                Main.isChatCommand = true;
                Utils.ShowActiveSettingsHelp();
            }
            if (ModHotkeys.ShowSettings.Down())
            {
                Main.isChatCommand = true;
                Utils.ShowActiveSettings();
            }
            if (ModHotkeys.ResetOptions.Down() && !(HudManager.InstanceExists && HudManager.Instance.Chat && HudManager.Instance.Chat.IsOpenOrOpening))
            {
                OptionSerializer.ResetToDefault();
            }
            if (ModHotkeys.ReportSelf.Down() && GameStates.IsInTask)
            {
                var pc = PlayerControl.LocalPlayer;
                if (pc.IsAlive()) pc.ReportDeadBody(pc.Data);
                else pc.NoCheckStartMeeting(pc.Data);

            }
            if (ModHotkeys.ExileSelf.Down() && GameStates.IsInGame)
            {
                PlayerControl.LocalPlayer.RpcExile();
            }

            if (!DebugModeManager.IsDebugMode) return;

            if (Input.GetKeyDown(KeyCode.V) && GameStates.IsMeeting && !GameStates.IsOnlineGame)
            {
                MeetingHud.Instance.RpcClearVote(PlayerControl.LocalPlayer.PlayerId);
            }
            if (GetKeysDown(KeyCode.F2, KeyCode.LeftControl))
            {
                Logger.isAlsoInGame = !Logger.isAlsoInGame;
                Logger.SendInGame($"ログのゲーム内出力: {Logger.isAlsoInGame}");
            }            
            if (Input.GetKeyDown(KeyCode.X))
            {
                PlayerControl.LocalPlayer.Data.Object.SetKillTimer(0f);
            }
            if (Input.GetKeyDown(KeyCode.O))
            {
                foreach (var task in PlayerControl.LocalPlayer.myTasks)
                    PlayerControl.LocalPlayer.RpcCompleteTask(task.Id);
            }
            if (Input.GetKeyDown(KeyCode.G))
            {
                HudManager.Instance.StartCoroutine(HudManager.Instance.CoFadeFullScreen(Color.clear, Color.black));
                HudManager.Instance.StartCoroutine(DestroyableSingleton<HudManager>.Instance.CoShowIntro());
            }
            if (Input.GetKeyDown(KeyCode.Equals))
            {
                Main.VisibleTasksCount = !Main.VisibleTasksCount;
                DestroyableSingleton<HudManager>.Instance.Notifier.AddDisconnectMessage("VisibleTaskCountが" + Main.VisibleTasksCount.ToString() + "に変更されました。");
            }
            if (Input.GetKeyDown(KeyCode.P))
            {
                ShipStatus.Instance.RpcUpdateSystem(SystemTypes.Doors, 79);
                ShipStatus.Instance.RpcUpdateSystem(SystemTypes.Doors, 80);
                ShipStatus.Instance.RpcUpdateSystem(SystemTypes.Doors, 81);
                ShipStatus.Instance.RpcUpdateSystem(SystemTypes.Doors, 82);
            }
            if (Input.GetKeyDown(KeyCode.I))
            {
                var room = PlayerControl.LocalPlayer.GetPlainShipRoom();
                var roomName = "";

                if (room == null)
                {
                    roomName = Translator.GetString("FailToTrack");
                }
                else
                {
                    roomName = Translator.GetString(room.RoomId.ToString());
                }

                var pos = PlayerControl.LocalPlayer.GetTruePosition().ToString();
                Logger.Info(pos, "GetLocalPlayerPos");
                Logger.SendInGame($"position: {pos}/ [@{roomName}]");
            }
        }
        internal static bool GetKeysDown(params KeyCode[] keys)
        {
            if (keys.Any(k => Input.GetKeyDown(k)) && keys.All(k => Input.GetKey(k)))
            {
                Logger.Info($"KeyDown:{keys.Where(k => Input.GetKeyDown(k)).First()} in [{string.Join(",", keys)}]", "GetKeysDown");
                return true;
            }
            return false;
        }
        static bool ORGetKeysDown(params KeyCode[] keys) => keys.Any(k => Input.GetKeyDown(k));
    }

    [HarmonyPatch(typeof(ConsoleJoystick), nameof(ConsoleJoystick.HandleHUD))]
    [TownOfHostL.Core.Modes.PatchBundle(TownOfHostL.Core.Modes.PatchBundles.Standard)]
    class ConsoleJoystickHandleHUDPatch
    {
        public static void Postfix()
        {
            HandleHUDPatch.Postfix(ConsoleJoystick.player);
        }
    }
    [HarmonyPatch(typeof(KeyboardJoystick), nameof(KeyboardJoystick.HandleHud))]
    [TownOfHostL.Core.Modes.PatchBundle(TownOfHostL.Core.Modes.PatchBundles.Standard)]
    class KeyboardJoystickHandleHUDPatch
    {
        public static void Postfix()
        {
            HandleHUDPatch.Postfix(KeyboardJoystick.player);
        }
    }
    class HandleHUDPatch
    {
        public static void Postfix(Rewired.Player player)
        {
            if (player.GetButtonDown(8) &&
            PlayerControl.LocalPlayer.Data?.Role?.IsImpostor == false &&
            PlayerControl.LocalPlayer.HasKillButtonOnScreen())
            {
                DestroyableSingleton<HudManager>.Instance.KillButton.DoClick();
            }
            if (player.GetButtonDown(50) &&
            PlayerControl.LocalPlayer.Data?.Role?.IsImpostor == false &&
            PlayerControl.LocalPlayer.CanUseImpostorVentButton())
            {
                DestroyableSingleton<HudManager>.Instance.ImpostorVentButton.DoClick();
            }
        }
    }
}