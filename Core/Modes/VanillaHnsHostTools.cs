using System;
using HarmonyLib;
using InnerNet;
using TownOfHostL.Modules;
using UnityEngine;

namespace TownOfHostL.Core.Modes;

/// <summary>
/// 本編のかくれんぼで TOHL を休ませている間も、ホストの便利な仕組みを動かす。
/// どれも通常モードでは通常モードの束 (Standard) のパッチから呼ばれていて、休んでいる間は外れる。ここで同じ物を呼ぶ:
///   ・ロビーの名前 (0.5 秒ごと) … 準備OK (◯)・モデレーター (★)・開発者の目印と、ホストの名前の部屋の行
///   ・前の試合の人 (JoinGuard) … 試合の始まりと終わりで覚え直す
///   ・ホストのキー … 自分のチャット欄を出す・秒読みの即開始と取り消し・設定の書き出しと読み込み (廃村は VanillaHnsGameEnd)
/// 部屋に入った時・人が入った時・抜けた時の処理と、チャット (コマンド・返事の送信待ち・名前の見た目) は、どのモードでも当たるホストの束が行う。
/// </summary>
[PatchBundle(PatchBundles.VanillaHideAndSeek)]
public static class VanillaHnsHostTools
{
    private const string Tag = nameof(VanillaHnsHostTools);
    private static float nameTimer;

    private static bool AmHost => AmongUsClient.Instance && AmongUsClient.Instance.AmHost;

    // ロビーの名前を合わせる (通常モードの FixedUpdatePatch の 0.5 秒ごとの処理と同じ)
    [HarmonyPatch(typeof(PlayerControl), nameof(PlayerControl.FixedUpdate))]
    private static class LobbyNamePatch
    {
        public static void Postfix(PlayerControl __instance)
        {
            if (!__instance || !__instance.AmOwner || !AmHost) return;
            nameTimer -= Time.fixedDeltaTime;
            if (nameTimer > 0f) return;
            nameTimer = 0.5f;
            try
            {
                ReadyCheck.Update();
                if (!GameStates.IsLobby || AmongUsClient.Instance.IsGameStarted) return;
                Utils.ApplySuffix();
                DevTag.UpdateGuests();
            }
            catch (Exception ex) { Logger.Exception(ex, Tag); }
        }
    }

    // 試合の始まり: ロビーの印を名前から外し、この試合の人を覚える
    [HarmonyPatch(typeof(AmongUsClient), nameof(AmongUsClient.CoStartGame))]
    private static class StartPatch
    {
        public static void Prefix()
        {
            if (!AmHost) return;
            try { DevTag.RemoveAll(); }
            catch (Exception ex) { Logger.Exception(ex, Tag); }
            try { JoinGuard.OnGameStart(); }
            catch (Exception ex) { Logger.Exception(ex, Tag); }
        }
    }

    [HarmonyPatch(typeof(AmongUsClient), nameof(AmongUsClient.OnGameEnd))]
    private static class EndPatch
    {
        public static void Postfix()
        {
            if (!AmHost) return;
            // 勝った陣営は通常モードの試合の物が残っているので見ず、かくれんぼの廃村かで決める
            try { JoinGuard.OnGameEnd(VanillaHnsGameEnd.Aborted); }
            catch (Exception ex) { Logger.Exception(ex, Tag); }
        }
    }

    // ホストのキー (通常モードの ControllerManagerUpdatePatch のうち、本編のかくれんぼでも意味のある物)
    [HarmonyPatch(typeof(ControllerManager), nameof(ControllerManager.Update))]
    private static class KeyPatch
    {
        public static void Postfix()
        {
            if (!Input.anyKeyDown || !AmHost) return;
            if (SettingsSearchBox.IsTyping || SettingsUI.TextField.Typing || RoleDictionary.Typing || ReportWindow.Typing || ModHotkeys.Recording != null) return;
            try
            {
                bool typing = ChatInput.IsTyping;
                if (GameStates.IsLobby && !typing)
                {
                    if (ModHotkeys.SaveOptionsClipboard.Down()) OptionSerializer.SaveToClipboard();
                    if (ModHotkeys.SaveOptionsFile.Down()) OptionSerializer.SaveToFile();
                    if (ModHotkeys.LoadOptionsClipboard.Down()) OptionSerializer.LoadFromClipboard();
                }
                // 試合中でも自分のチャット欄を出す (客の画面は変えない)
                if (ModHotkeys.ShowChat.Down() && HudManager.InstanceExists && HudManager.Instance.Chat && !HudManager.Instance.Chat.IsOpenOrOpening)
                    HudManager.Instance.Chat.SetVisible(true);
                if (GameStates.IsCountDown && !typing)
                {
                    // 即開始・秒読みの取り消し
                    if (Input.GetKeyDown(KeyCode.LeftShift))
                    {
                        Logger.Info("CountDownTimer set to 0", Tag);
                        GameStartManager.Instance.countDownTimer = 0;
                    }
                    if (Input.GetKeyDown(KeyCode.C))
                    {
                        Logger.Info("Reset CountDownTimer", Tag);
                        GameStartManager.Instance.ResetStartState();
                    }
                }
            }
            catch (Exception ex) { Logger.Exception(ex, Tag); }
        }
    }
}
