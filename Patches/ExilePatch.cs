using AmongUs.Data;
using BepInEx.Unity.IL2CPP.Utils.Collections;
using HarmonyLib;
using System.Collections;
using System.Linq;
using TownOfHostL.Roles.AddOns.Common;
using TownOfHostL.Roles.Core;
using TownOfHostL.Roles.Crewmate;
using TownOfHostL.Roles.Neutral;
using AmongUs.GameOptions;
namespace TownOfHostL
{
    class ExileControllerWrapUpPatch
    {
        public static NetworkedPlayerInfo AntiBlackout_LastExiled;
        [HarmonyPatch(typeof(ExileController), nameof(ExileController.WrapUp))]
        [TownOfHostL.Core.Modes.PatchBundle(TownOfHostL.Core.Modes.PatchBundles.Standard)]
        class BaseExileControllerPatch
        {
            public static void Postfix(ExileController __instance)
            {
                try
                {
                    WrapUpPostfix(__instance.initData.networkedPlayer);
                }
                finally
                {
                    WrapUpFinalizer(__instance.initData.networkedPlayer);
                }
            }
        }

        [HarmonyPatch(typeof(AirshipExileController), nameof(AirshipExileController.Animate))]
        [TownOfHostL.Core.Modes.PatchBundle(TownOfHostL.Core.Modes.PatchBundles.Standard)]
        class AirshipExileControllerPatch
        {
            public static void Postfix(AirshipExileController __instance, ref Il2CppSystem.Collections.IEnumerator __result)
            {
                __result = WrapAnimateCoroutine(__instance, __result).WrapToIl2Cpp();
            }
            static System.Collections.IEnumerator WrapAnimateCoroutine(AirshipExileController instance, Il2CppSystem.Collections.IEnumerator original)
            {
                while (original.MoveNext())
                {
                    yield return original.Current;
                }
                // 追放の演出の終わりの印 (ExiledAnimate) を下ろす。本編が WrapUpAndSpawn を呼ばないので、ここで呼ぶ。
                // 下ろさないと、会議明けの通報とボタンが「追放の演出の間」として預かられたまま通らなくなる
                try { AirshipExileWrapUpStatePatch.Run(); }
                catch (System.Exception ex) { Logger.Exception(ex, "AirshipExileWrapUpState"); }
                try
                {
                    WrapUpPostfix(instance.initData.networkedPlayer);
                }
                finally
                {
                    WrapUpFinalizer(instance.initData.networkedPlayer);
                }
            }
        }
        /// <summary>暗転対策の身代わりを戻すまでの待ち (秒)。3 秒に、ホストの Ping (往復) の分を最大 2 秒まで足す</summary>
        static float RevertDelay()
        {
            float ping = AmongUsClient.Instance != null ? AmongUsClient.Instance.Ping / 1000f : 0f;
            return 3f + UnityEngine.Mathf.Clamp(ping, 0f, 2f);
        }
        static void WrapUpPostfix(NetworkedPlayerInfo exiled)
        {
            if (AntiBlackout.OverrideExiledPlayer)
            {
                exiled = AntiBlackout_LastExiled;
            }

            bool DecidedWinner = false;
            if (AmongUsClient.Instance.AmHost)
            {
                AntiBlackout.RestoreIsDead(doSend: false);
                // 各クライアントの追放の演出の締め (試合が終わるはずかの判定) を待ってから戻す。
                // Ping の高い客 (報告のログで 1.5〜5 秒) は会議の終わりを遅れて受け取り、演出の締めもその分遅れる。
                // 締めより先に戻すとその客の画面で試合が終わったとみなされて暗転するので、ホストの Ping の分も足して待つ
                _ = new LateTask(AntiBlackout.RevertFilledCrew, RevertDelay(), "AntiBlackout.RevertFilledCrew");
                if (exiled != null)
                {
                    var role = exiled.GetCustomRole();
                    var info = role.GetRoleInfo();
                    //霊界用暗転バグ対処
                    if (!AntiBlackout.OverrideExiledPlayer && info?.IsDesyncImpostor == true)
                        exiled.Object?.ResetPlayerCam(1f);

                    // 暗転対策で生きたクルーに見せている追放者は、客の締めの判定が済むまで死を送らない
                    if (!AntiBlackout.DeferDeathIfFilled(exiled.PlayerId)) exiled.IsDead = true;
                    if (role != CustomRoles.AntiComplete || PlayerState.GetByPlayerId(exiled.PlayerId).DeathReason == CustomDeathReason.etc)
                        PlayerState.GetByPlayerId(exiled.PlayerId).DeathReason = CustomDeathReason.Vote;

                    // 途中で役職が替わっても回せるように写しで回し、1 人の役職の例外で後ろの追放の締めを止めない
                    foreach (var roleClass in CustomRoleManager.AllActiveRoles.Values.ToArray())
                    {
                        try { roleClass.OnExileWrapUp(exiled, ref DecidedWinner); }
                        catch (System.Exception ex) { Logger.Exception(ex, "OnExileWrapUp"); }
                    }
                    try { Sending.OnExileWrapUp(exiled.Object); }
                    catch (System.Exception ex) { Logger.Exception(ex, "Sending.OnExileWrapUp"); }

                    if (CustomWinnerHolder.WinnerTeam != CustomWinner.Terrorist) CustomRoleManager.SetDeadByExile(exiled.PlayerId);
                }
                AntiBlackout.SendGameData();
                Modules.Net.OutfitSync.FlushPending();
            }
            AfterMeetingTasks();
            Modules.Net.MeetingEscape.AfterExile(exiled);
        }
        static void AfterMeetingTasks()
        {
            if (AmongUsClient.Instance.AmHost)
            {
                if (CustomWinnerHolder.WinnerTeam is not CustomWinner.Default) return;
                // ランダムスポーン
                switch (GameMap.Base)
                {
                    case MapNames.Skeld:
                        if (Options.RandomSpawn_Skeld.GetBool())
                        {
                            Main.AllPlayerControls.Do(new RandomSpawn.SkeldSpawnMap().RandomTeleport);
                        }
                        break;
                    case MapNames.MiraHQ:
                        if (Options.RandomSpawn_MiraHQ.GetBool())
                        {
                            Main.AllPlayerControls.Do(new RandomSpawn.MiraHQSpawnMap().RandomTeleport);
                        }
                        break;
                    case MapNames.Polus:
                        if (Options.RandomSpawn_Polus.GetBool())
                        {
                            Main.AllPlayerControls.Do(new RandomSpawn.PolusSpawnMap().RandomTeleport);
                        }
                        break;
                    case MapNames.Fungle:
                        if (Options.RandomSpawn_Fungle.GetBool())
                        {
                            Main.AllPlayerControls.Do(new RandomSpawn.FungleSpawnMap().RandomTeleport);
                        }
                        break;
                }
            }
            if (AmongUsClient.Instance.AmHost) Modules.ChatPushOut.AfterExile();
            FallFromLadder.Reset();
            Utils.CountAlivePlayers(true);
            Utils.AfterMeetingTasks();
            HamoExperimental.AfterExile();
            FirstTurnMeeting.OnExileFinished();
            // 会議と追放の間に客の画面で名前の色が役職の色 (インポスターの赤) に塗り直されることがある。
            // 会議中と同じ名前だと送り済みと見なされて色が残るので、覚え書きを見ずに全員分を送り直す
            Utils.NotifyRoles(NoCache: true);
            Utils.SyncAllSettings();
        }

        /// <summary>
        /// 暗転対策で伏せた追放者は、本人の画面の追放の演出に名前が出ないので、本編の追放の死 (Exiled) が本人の手元で走らない。
        /// 死なせる前に本人へ Exiled を送り、本編の追放と同じ流れで幽霊にする。
        /// 幽霊の役職だけを先に送ると、本人の画面で当たり判定が残ったり、動けなくなったりする
        /// </summary>
        static void ExileOwnScreen(PlayerControl pc)
        {
            if (pc.AmOwner || pc.Data == null || pc.Data.Disconnected || pc.Data.IsDead || GameEndChecker.BlocksRoleSend) return;
            int clientId = pc.GetClientId();
            if (clientId < 0) return;
            var w = AmongUsClient.Instance.StartRpcImmediately(pc.NetId, (byte)RpcCalls.Exiled, Hazel.SendOption.Reliable, clientId);
            AmongUsClient.Instance.FinishRpcImmediately(w);
        }

        static void WrapUpFinalizer(NetworkedPlayerInfo exiled)
        {
            if (AmongUsClient.Instance.AmHost)
            {
                _ = new LateTask(() =>
                {
                    exiled = AntiBlackout_LastExiled;
                    if (AntiBlackout.OverrideExiledPlayer &&
                        exiled != null &&
                        exiled.Object != null)
                    {
                        // 暗転対策で生きたクルーに見せている追放者は、客の締めの判定の後 (RevertFilledCrew) まで死なせない
                        var obj = exiled.Object;
                        if (AntiBlackout.IsDeathDeferred(exiled.PlayerId))
                            // 戻し (RevertDelay) の少し後に死なせる
                            AntiBlackout.RunAfterRevert(() => _ = new LateTask(() =>
                            {
                                if (obj == null) return;
                                ExileOwnScreen(obj);
                                obj.RpcExileV3(CustomDeathReason.Vote, keepExisting: true);
                                Modules.TaskTurnChat.OpenForLateDead(obj);
                            }, 0.5f, "Restore IsDead Task (deferred)"));
                        else
                            obj.RpcExileV3(CustomDeathReason.Vote, keepExisting: true);
                    }
                }, 0.5f, "Restore IsDead Task");

                // 客の追放の演出の締めより前に死を送ると、客の画面で生存クルーが減って試合が終わったとみなし暗転しうるので、
                // 暗転対策の身代わりを戻すまでの間は、その後まで待たせる
                _ = new LateTask(() => AntiBlackout.RunAfterRevert(() =>
                {
                    // 1 人分の例外で残りの人を死なせ損ね、記録が次の会議まで残って二度目の死を送らないように、1 人ずつ囲う
                    foreach (var (playerId, reason) in Main.AfterMeetingDeathPlayers.ToArray())
                    {
                        try
                        {
                            var player = Utils.GetPlayerById(playerId);
                            var requireResetCam = player?.GetCustomRole().GetRoleInfo()?.IsDesyncImpostor == true;
                            var state = PlayerState.GetByPlayerId(playerId);
                            Logger.Info($"{player.GetNameWithRole()}を{reason}で死亡させました", "AfterMeetingDeath");
                            if (reason == CustomDeathReason.Suicide)
                                player?.SetRealKiller(player, true);
                            player?.RpcExileV3(reason);
                            state?.SetDead(reason);
                            if (requireResetCam)
                                player?.ResetPlayerCam(1f);
                            // エクスキューショナー・弁護士・ジャッカルは SetDead の「誰かが死んだ」の知らせで動く
                            player?.GetRoleClass()?.OnAfterMeetingDeath(reason);
                        }
                        catch (System.Exception ex) { Logger.Exception(ex, "AfterMeetingDeath"); }
                    }
                    Main.AfterMeetingDeathPlayers.Clear();
                }), 0.6f, "AfterMeetingDeathPlayers Task");
                               

                _ = new LateTask(() =>
                {
                    if (CustomWinnerHolder.WinnerTeam is not CustomWinner.Default) return;
                    foreach (var pc in Main.AllPlayerControls)
                    {
                        var state = PlayerState.GetByPlayerId(pc.PlayerId);
                        state.IsBlackOut = false;              
                    }
                    Utils.SyncAllSettings();
                }, 1.0f, "AfterMeeting_SetKillCooldown");
            }

            GameStates.AlreadyDied |= !Utils.IsAllAlive;
            RemoveDisableDevicesPatch.UpdateDisableDevices();
            SoundManager.Instance.ChangeAmbienceVolume(DataManager.Settings.Audio.AmbienceVolume);

            Logger.Info("タスクフェイズ開始", "Phase");
        }
    }


    [HarmonyPatch(typeof(PbExileController), nameof(PbExileController.PlayerSpin))]
    [TownOfHostL.Core.Modes.PatchBundle(TownOfHostL.Core.Modes.PatchBundles.Standard)]
    class PolusExileHatFixPatch
    {
        public static void Prefix(PbExileController __instance)
        {
            __instance.Player.cosmetics.hat.transform.localPosition = new(-0.2f, 0.6f, 1.1f);
        }
    }
}