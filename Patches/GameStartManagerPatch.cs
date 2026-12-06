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
        private static float timer = 600f;
        internal static void SyncTimer(float seconds) => timer = Mathf.Max(0f, seconds);
        internal static float LobbyTimer => timer;
        private static TextMeshPro warningText;
        public static TextMeshPro HideName;
        private static PassiveButton cancelButton;

        /// <summary>TOHL を休ませている間に作られたロビーなら、Start の後置で足す物を今のロビーに足す。</summary>
        /// <summary>
        /// 通常モードのロビーの表示 (開始ボタンの残り時間・警告) は、この束の Update だけが書き直す。
        /// 本編のかくれんぼへ休む時に、止まった時刻のまま残さないよう本編の形に戻す
        /// </summary>
        public static void ResetLobbyUiForSuspend(GameStartManager instance)
        {
            if (instance && instance.StartButton != null && instance.StartButton.buttonText != null)
                instance.StartButton.buttonText.text = GetString("Start");
            if (warningText != null) warningText.gameObject.SetActive(false);
            StartRoleLabel.Hide();
        }

        public static void EnsureLobbyUi(GameStartManager instance)
        {
            if (instance == null) return;
            if (HideName != null && instance.GameRoomNameCode != null && HideName.transform.parent == instance.GameRoomNameCode.transform)
            {
                instance.MinPlayers = 1;
                return;
            }
            GameStartManagerStartPatch.Postfix(instance);
        }

        [HarmonyPatch(typeof(GameStartManager), nameof(GameStartManager.Start))]
        [TownOfHostL.Core.Modes.PatchBundle(TownOfHostL.Core.Modes.PatchBundles.Standard)]
        public class GameStartManagerStartPatch
        {
            // 取り消しのボタンへ渡す処理は 1 回だけ il2cpp の形へ変える (ロビーに入るたびに変えると、変えた分が残る)。
            // __instance を捕まえると前のロビーの GameStartManager がずっと残るので、押された時の物を引く
            private static UnityEngine.Events.UnityAction cancelAction;
            private static UnityEngine.Events.UnityAction CancelAction => cancelAction ??= (Action)(() => { if (GameStartManager.InstanceExists) GameStartManager.Instance.ResetStartState(); });

            public static void Postfix(GameStartManager __instance)
            {
                if (__instance == null) return;
                __instance.MinPlayers = 1;
                // フリープレイではロビー用の表示が無い
                if (__instance.GameRoomNameCode == null) return;
                try
                {

                    __instance.GameRoomNameCode.text = GameCode.IntToGameName(AmongUsClient.Instance.GameId);
                    // Reset lobby countdown timer
                    timer = 600f;

                    HideName = Object.Instantiate(__instance.GameRoomNameCode, __instance.GameRoomNameCode.transform);
                    HideName.gameObject.SetActive(true);
                    HideName.name = "HideName";
                    HideName.color =
                        ColorUtility.TryParseHtmlString(Main.HideColor.Value, out var color) ? color :
                        ColorUtility.TryParseHtmlString(Main.ModColor, out var modColor) ? modColor : HideName.color;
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
        [TownOfHostL.Core.Modes.PatchBundle(TownOfHostL.Core.Modes.PatchBundles.Standard)]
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
                    // フリープレイではロビー用の表示が無い (毎フレーム例外を出さない)
                    if (__instance == null || __instance.GameRoomNameCode == null) return;

                    // Lobby code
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
                        // 客の TOHL は客の間ホストの処理を外して本編の客のまま動くので、版が違っても開始を止めない
                        // 名前の判定は名前が変わった時だけ (毎フレーム 8 本の正規表現を回さない)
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

                    // Lobby timer
                    if (!AmongUsClient.Instance.AmHost || !GameData.Instance || AmongUsClient.Instance.NetworkMode != NetworkModes.OnlineGame)
                    {
                        return;
                    }

                    timer = Mathf.Max(0f, timer -= Time.deltaTime);
                    int minutes = (int)timer / 60;
                    int seconds = (int)timer % 60;
                    string countDown = timer <= 60f ? $"(<color=#ff5050>{minutes:00}:{seconds:00}</color>)" : $"({minutes:00}:{seconds:00})";

                    // タイマーテキスト
                    if (__instance.StartButton != null && __instance.StartButton.buttonText != null)
                    {
                        // 自動スタートが ON なら、時間の下に自動スタートまでの残りを小さく出す
                        var auto = AutoProgress.AutoStartLine();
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

            /// <summary>
            /// 秒読みを始める前の準備 (止める検査・ランダムマップ・試合の間だけの設定の写し)。開始ボタンのほか、
            /// 秒読みへ直接入る自動スタート (AutoProgress・ReadyCheck) もここを通す。止める検査に当たったら false
            /// </summary>
            public static bool PrepareStart()
            {
                // 配信の視聴者のマップ投票で決めた時 (自動スタートの秒読みの頭で決める) は、ランダムマップで上書きしない
                if (!TownOfHostL.Modules.Streaming.MapVote.Decided) SelectRandomMap();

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

                // 人数の検査は警告を出すだけ。役職の判定が例外を出しても、ここから先の開始の準備 (設定の写しなど) を飛ばさない
                try { RoleAssignManager.CheckRoleCount(); }
                catch (Exception ex) { Logger.Exception(ex, "CheckRoleCount"); }

                // 配信の視聴者のマップ投票はランダムマップより優先する。止める検査を通った後で決める (止まった時に票だけ消えないように)。設定は下でまとめて送る
                TownOfHostL.Modules.Streaming.MapVote.ApplyAtGameStart();
                TownOfHostL.Modules.Streaming.MapVote.EndStart();

                // ここから先の書き換え (変身のクール 0 など) は試合の間だけの写しへ入れ、部屋の設定の器には書かない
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
            public static void Prefix()
            {
                try
                {
                    // 秒読みを取り消したら、自動スタートで決めたマップの投票の印も外す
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
        [TownOfHostL.Core.Modes.PatchBundle(TownOfHostL.Core.Modes.PatchBundles.Standard)]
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
                    // ランダムのアサイン・人数ごとの構成で決めた数があれば、本編の「インポスター数」よりそちらを使う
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