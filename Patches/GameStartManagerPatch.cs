using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using AmongUs.Data;
using AmongUs.GameOptions;
using HarmonyLib;
using InnerNet;
using TMPro;
using UnityEngine;
using Object = UnityEngine.Object;
using TownOfHostL.Modules;
using static TownOfHostL.Translator;
using TownOfHostL.Roles;

namespace TownOfHostL
{
    public class GameStartManagerPatch
    {
        private static float closeAt = 600f;
        internal static void SyncTimer(float seconds) => closeAt = Time.realtimeSinceStartup + Mathf.Max(0f, seconds);
        internal static float LobbyTimer => WarningSeconds() ?? Mathf.Max(0f, closeAt - Time.realtimeSinceStartup);

        private static float? WarningSeconds()
        {
            var ui = HudManager.InstanceExists ? HudManager.Instance.LobbyTimerExtensionUI : null;
            var text = ui ? ui.timerText : null;
            return text && text.isActiveAndEnabled ? Mathf.Max(0, text.GetSecondsRemaining()) : null;
        }
        private static TextMeshPro warningText;
        public static TextMeshPro HideName;
        private static PassiveButton cancelButton;

        public static void ResetLobbyUiForSuspend(GameStartManager instance) => StartRoleLabel.Hide();

        public static void EnsureLobbyUi(GameStartManager instance)
        {
            if (instance == null) return;
            if (HideName != null && instance.GameRoomNameCode != null && HideName.transform.parent == instance.GameRoomNameCode.transform)
            {
                instance.MinPlayers = 1;
                return;
            }
            float keep = closeAt;
            GameStartManagerStartPatch.Postfix(instance);
            closeAt = keep;
        }

        [HarmonyPatch(typeof(GameStartManager), nameof(GameStartManager.Start))]
        [TownOfHostL.Core.Modes.PatchBundle(TownOfHostL.Core.Modes.PatchBundles.Host)]
        public class GameStartManagerStartPatch
        {
            private static UnityEngine.Events.UnityAction cancelAction;
            private static UnityEngine.Events.UnityAction CancelAction => cancelAction ??= (Action)(() => { if (GameStartManager.InstanceExists) GameStartManager.Instance.ResetStartState(); });

            public static void Postfix(GameStartManager __instance)
            {
                if (__instance == null) return;
                __instance.MinPlayers = 1;
                if (__instance.GameRoomNameCode == null) return;
                try
                {

                    __instance.GameRoomNameCode.text = GameCode.IntToGameName(AmongUsClient.Instance.GameId);
                    SyncTimer(600f);

                    HideName = Object.Instantiate(__instance.GameRoomNameCode, __instance.GameRoomNameCode.transform);
                    HideName.gameObject.SetActive(true);
                    HideName.name = "HideName";
                    HideName.color =
                        TownOfHostL.Platform.HtmlColor.TryParse(Main.HideColor.Value, out var color) ? color :
                        TownOfHostL.Platform.HtmlColor.TryParse(Main.ModColor, out var modColor) ? modColor : HideName.color;
                    HideName.text = Main.HideName.Value;

                    warningText = Object.Instantiate(__instance.GameStartText, __instance.transform);
                    warningText.name = "WarningText";
                    warningText.transform.localPosition = new(0f, 0f - __instance.transform.localPosition.y, -1f);
                    warningText.gameObject.SetActive(false);

                    cancelButton = Object.Instantiate(__instance.StartButton, __instance.transform);
                    cancelButton.name = "CancelButton";
                    var cancelLabel = cancelButton.GetComponentInChildren<TextMeshPro>();
                    cancelLabel.DestroyTranslator();
                    cancelLabel.text = GetString("Cancel");
                    cancelButton.transform.localScale = new(0.4f, 0.4f, 1f);
                    cancelButton.activeTextColor = Color.red;
                    cancelButton.inactiveTextColor = Color.red;
                    cancelButton.transform.localPosition = new(0f, -0.2f, 0f);
                    var buttonComponent = cancelButton.GetComponent<PassiveButton>();
                    buttonComponent.OnClick = new();
                    buttonComponent.OnClick.AddListener(CancelAction);
                    cancelButton.gameObject.SetActive(false);
                }
                catch (Exception ex)
                {
                    Logger.Error($"GameStartManagerStartPatch.Postfix で例外: {ex.Message}", "GameStartManagerStartPatch");
                    Logger.Exception(ex, "GameStartManagerStartPatch");
                }
            }
        }

        [HarmonyPatch(typeof(GameStartManager), nameof(GameStartManager.Update))]
        [TownOfHostL.Core.Modes.PatchBundle(TownOfHostL.Core.Modes.PatchBundles.Host)]
        public class GameStartManagerUpdatePatch
        {
            private static readonly string[] kickName =
            {
                "mod",
                "toh",
                "tohy",
                "モッド",
                "もっど",
                "勧誘",
                "招待",
                "宣伝"
            };
            private static string checkedHostName;
            private static bool hostNameBlocked;

            private static bool IsBlockedHostName(string hostName)
            {
                var lower = hostName?.ToLower() ?? "";
                foreach (var line in kickName)
                    if (Regex.IsMatch(lower, line)) return true;
                return false;
            }

            public static void Prefix(GameStartManager __instance)
            {
                try
                {
                    if (__instance == null || __instance.GameRoomNameCode == null) return;

                    if (DataManager.Settings.Gameplay.StreamerMode)
                    {
                        __instance.GameRoomNameCode.color = new(__instance.GameRoomNameCode.color.r, __instance.GameRoomNameCode.color.g, __instance.GameRoomNameCode.color.b, 0);
                        if (HideName != null) HideName.enabled = true;
                    }
                    else
                    {
                        __instance.GameRoomNameCode.color = new(__instance.GameRoomNameCode.color.r, __instance.GameRoomNameCode.color.g, __instance.GameRoomNameCode.color.b, 255);
                        if (HideName != null) HideName.enabled = false;
                    }
                }
                catch (Exception ex)
                {
                    Logger.Error($"GameStartManagerUpdatePatch.Prefix で例外: {ex.Message}", "GameStartManagerUpdatePatch");
                    Logger.Exception(ex, "GameStartManagerUpdatePatch");
                }
            }
            public static void Postfix(GameStartManager __instance)
            {
                try
                {
                    if (__instance == null) return;

                    if (!AmongUsClient.Instance) return;

                    string warningMessage = "";
                    if (AmongUsClient.Instance.AmHost)
                    {
                        var hostName = AmongUsClient.Instance.PlayerPrefab?.GetRealName();
                        if (!string.Equals(hostName, checkedHostName, StringComparison.Ordinal))
                        {
                            checkedHostName = hostName;
                            hostNameBlocked = IsBlockedHostName(hostName);
                        }
                        if (hostNameBlocked)
                        {
                            __instance.StartButton.gameObject.SetActive(false);
                            warningMessage = Utils.ColorString(Color.red, "MOD内でエラーが発生しています。\nTOH_LのDiscordまでご連絡ください。");
                        }
                        if (cancelButton != null) cancelButton.gameObject.SetActive(__instance.startState == GameStartManager.StartingStates.Countdown);
                    }
                    if (warningMessage == "")
                    {
                        if (warningText != null) warningText.gameObject.SetActive(false);
                    }
                    else
                    {
                        if (warningText != null)
                        {
                            warningText.text = warningMessage;
                            warningText.gameObject.SetActive(true);
                        }
                    }

                    if (!AmongUsClient.Instance.AmHost || !GameData.Instance || AmongUsClient.Instance.NetworkMode != NetworkModes.OnlineGame)
                    {
                        return;
                    }

                    float timer = LobbyTimer;
                    int minutes = (int)timer / 60;
                    int seconds = (int)timer % 60;
                    string countDown = timer <= 60f ? $"(<color=#ff5050>{minutes:00}:{seconds:00}</color>)" : $"({minutes:00}:{seconds:00})";

                    if (__instance.StartButton != null && __instance.StartButton.buttonText != null)
                    {
                        var auto = PresetAutoVote.Line() ?? AutoProgress.AutoStartLine();
                        TextWriteCache.SetText(__instance.StartButton.buttonText, GetString("Start") + countDown
                            + (auto != null ? $"\n<size=45%>{auto}</size>" : ""));
                    }
                }
                catch (Exception ex)
                {
                    Logger.Error($"GameStartManagerUpdatePatch.Postfix で例外: {ex.Message}", "GameStartManagerUpdatePatch");
                    Logger.Exception(ex, "GameStartManagerUpdatePatch");
                }
            }
        }

        [HarmonyPatch(typeof(GameStartManager), nameof(GameStartManager.BeginGame))]
        [TownOfHostL.Core.Modes.PatchBundle(TownOfHostL.Core.Modes.PatchBundles.Standard)]
        public static class GameStartManagerBeginGamePatch
        {
            public static bool Prefix(GameStartManager __instance)
            {
                try
                {
                    if (PrepareStart()) __instance.ReallyBegin(false);
                    return false;
                }
                catch (Exception ex)
                {
                    Logger.Error($"GameStartManagerBeginGamePatch.Prefix で例外: {ex.Message}", "GameStartManagerBeginGamePatch");
                    Logger.Exception(ex, "GameStartManagerBeginGamePatch");
                    return true;
                }
            }

            public static bool PrepareStart()
            {
                if (RoleDraft.HoldsStart()) return false;
                TownOfHostL.Modules.SettingRewind.Take();
                if (!TownOfHostL.Modules.Streaming.MapVote.Decided && !MapPoll.Decided) SelectRandomMap();

                var invalidColor = Main.AllPlayerControls.Where(p => p.Data.DefaultOutfit.ColorId < 0 || Palette.PlayerColors.Length <= p.Data.DefaultOutfit.ColorId);
                if (invalidColor.Any())
                {
                    var msg = GetString("Error.InvalidColor");
                    Logger.SendInGame(msg);
                    msg += "\n" + string.Join(",", invalidColor.Select(p => $"{p.name}({p.Data.DefaultOutfit.ColorId})"));
                    Utils.SendMessageAutoSplit(msg, true);
                    return false;
                }

                if (Main.NormalOptions != null && Main.NormalOptions.KillCooldown <= 10f)
                {
                    var killCooldownMsg = Utils.ColorString(Color.red, $"キルクールタイムは10秒より大きく設定してください。(現在: {Main.NormalOptions.KillCooldown:0.0}秒)");
                    Logger.SendInGame(killCooldownMsg);
                    Utils.SendMessageAutoSplit(killCooldownMsg, true);
                    return false;
                }

                try { RoleAssignManager.CheckRoleCount(); }
                catch (Exception ex) { Logger.Exception(ex, "CheckRoleCount"); }

                if (!MapPoll.Decided) TownOfHostL.Modules.Streaming.MapVote.ApplyAtGameStart();
                TownOfHostL.Modules.Streaming.MapVote.EndStart();

                RoomOptions.Enter();
                if (Main.NormalOptions != null)
                {
                    Options.DefaultKillCooldown = Main.NormalOptions.KillCooldown;
                    Main.LastKillCooldown.Value = Main.NormalOptions.KillCooldown;                        
                    var opt = Main.NormalOptions.Cast<IGameOptions>();
                    AURoleOptions.SetOpt(opt);
                    Main.LastShapeshifterCooldown.Value = AURoleOptions.ShapeshifterCooldown;
                    AURoleOptions.ShapeshifterCooldown = 0f;

                    if (PlayerControl.LocalPlayer != null && GameOptionsManager.Instance != null)
                        PlayerControl.LocalPlayer.RpcSyncSettings(GameOptionsManager.Instance.gameOptionsFactory.ToBytes(opt, AprilFoolsMode.IsAprilFoolsModeToggledOn));
                }

                return true;
            }
            private static void SelectRandomMap()
            {
                try
                {
                    if (!Options.RandomMapsMode.GetBool()) return;

                    var rand = IRandom.Instance;
                    List<byte> randomMaps = new();
                    if (Options.AddedTheSkeld.GetBool()) randomMaps.Add(0);
                    if (Options.AddedMiraHQ.GetBool()) randomMaps.Add(1);
                    if (Options.AddedPolus.GetBool()) randomMaps.Add(2);
                    if (Options.AddedDleks.GetBool()) randomMaps.Add(DleksMap.MapId);
                    if (Options.AddedTheAirship.GetBool()) randomMaps.Add(4);
                    if (Options.AddedTheFungle.GetBool()) randomMaps.Add(5);

                    if (randomMaps.Count <= 0) return;
                    var mapsId = randomMaps[rand.Next(randomMaps.Count)];
                    if (Main.NormalOptions != null) DleksMap.SetLobbyMap(Main.NormalOptions.Cast<IGameOptions>(), mapsId);
                }
                catch (Exception ex)
                {
                    Logger.Warn($"SelectRandomMap failed: {ex.Message}", "GameStartManagerBeginGamePatch");
                }
            }
        }

        [HarmonyPatch(typeof(GameStartManager), nameof(GameStartManager.ResetStartState))]
        [TownOfHostL.Core.Modes.PatchBundle(TownOfHostL.Core.Modes.PatchBundles.Standard)]
        class ResetStartStatePatch
        {
            public static void Prefix(bool __runOriginal)
            {
                if (!__runOriginal) return;
                try
                {
                    TownOfHostL.Modules.Streaming.MapVote.EndStart();
                    if (GameStates.IsCountDown)
                    {
                        RoomOptions.Exit("秒読みの取り消し");
                        if (PlayerControl.LocalPlayer != null && GameOptionsManager.Instance != null)
                            PlayerControl.LocalPlayer.RpcSyncSettings(GameOptionsManager.Instance.gameOptionsFactory.ToBytes(GameOptionsManager.Instance.CurrentGameOptions, AprilFoolsMode.IsAprilFoolsModeToggledOn));
                    }
                }
                catch (Exception ex)
                {
                    Logger.Warn($"ResetStartStatePatch.Prefix failed: {ex.Message}", "ResetStartStatePatch");
                }
            }
        }

        [HarmonyPatch(typeof(TextBoxTMP), nameof(TextBoxTMP.SetText))]
        [TownOfHostL.Core.Modes.PatchBundle(TownOfHostL.Core.Modes.PatchBundles.Core)]
        public static class HiddenTextPatch
        {
            private static void Postfix(TextBoxTMP __instance)
            {
                try
                {
                    if (__instance.name == "GameIdText") __instance.outputText.text = new string('*', __instance.text.Length);
                }
                catch (Exception ex)
                {
                    Logger.Warn($"HiddenTextPatch.Postfix failed: {ex.Message}", "HiddenTextPatch");
                }
            }
        }

        [HarmonyPatch(typeof(IGameOptionsExtensions), nameof(IGameOptionsExtensions.GetAdjustedNumImpostors))]
        [TownOfHostL.Core.Modes.PatchBundle(TownOfHostL.Core.Modes.PatchBundles.Standard)]
        class UnrestrictedNumImpostorsPatch
        {
            public static bool Prefix(ref int __result)
            {
                try
                {
                    __result = TownOfHostL.Roles.RoleAssignManager.ImpostorCountOverride ?? Main.NormalOptions.NumImpostors;
                    return false;
                }
                catch
                {
                    return true;
                }
            }
        }
    }
}